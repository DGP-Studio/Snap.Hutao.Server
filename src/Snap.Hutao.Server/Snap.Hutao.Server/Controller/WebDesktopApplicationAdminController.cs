// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Cors;
using Snap.Hutao.Server.Controller.Filter;
using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.DesktopAuth;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Service.DesktopAuth;
using Snap.Hutao.Server.Service.WebPortal;
using Swashbuckle.AspNetCore.Annotations;

namespace Snap.Hutao.Server.Controller;

[ApiController]
[ApiExplorerSettings(IgnoreApi = true)]
[DisableCors]
[Authorize(Policy = WebPortalAuthentication.MaintainerPolicy)]
[TypeFilter(typeof(ClientUserAgentAntiforgeryFilter))]
[Route("api/web/maintenance/desktop-applications")]
public sealed class WebDesktopApplicationAdminController : ControllerBase
{
    private readonly AppDbContext database;

    public WebDesktopApplicationAdminController(AppDbContext database)
    {
        this.database = database;
    }

    [HttpGet]
    [SwaggerOperation(Summary = "查询已登记的桌面应用", Description = "使用维护者网页会话，查看已登记应用及停用状态。")]
    public async Task<IActionResult> ListAsync(CancellationToken cancellationToken)
    {
        var apps = await database.DesktopApplications.AsNoTracking()
            .OrderByDescending(app => app.CreatedAt)
            .Select(app => new { app.Id, app.Name, app.Publisher, app.ProjectUrl, app.RedirectUri, app.Scopes, app.CreatedAt, app.DisabledAt })
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        return Ok(apps.Select(app => new
        {
            clientId = app.Id,
            name = app.Name,
            publisher = app.Publisher,
            projectUrl = app.ProjectUrl,
            redirectUri = app.RedirectUri,
            scope = DesktopProtocol.FormatScope(app.Scopes),
            createdAt = app.CreatedAt,
            disabledAt = app.DisabledAt,
        }));
    }

    [HttpPost]
    [RequestSizeLimit(8192)]
    [SwaggerOperation(Summary = "登记已获审核的桌面应用", Description = "提交 Name、Publisher、ProjectUrl、无端口的环回 RedirectUri 和 Scope。需要维护者会话和网页表单令牌。成功返回 clientId。")]
    public async Task<IActionResult> RegisterAsync([FromBody] RegisterDesktopApplication request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || string.IsNullOrWhiteSpace(request.Publisher)
            || !Uri.TryCreate(request.ProjectUrl.Trim(), UriKind.Absolute, out Uri? project)
            || project.Scheme != Uri.UriSchemeHttps || project.UserInfo.Length != 0 || string.IsNullOrEmpty(project.Host)
            || !DesktopProtocol.TryGetRegisteredRedirect(request.RedirectUri, portRequired: false, out string redirect)
            || !DesktopProtocol.TryParseScope(request.Scope, out DesktopScope scopes))
        {
            return BadRequest(new { error = "invalidRequest" });
        }

        DesktopApplication application = new()
        {
            Id = Guid.NewGuid(),
            Name = request.Name.Trim(),
            Publisher = request.Publisher.Trim(),
            ProjectUrl = request.ProjectUrl.Trim(),
            RedirectUri = redirect,
            Scopes = scopes,
            SubjectKey = DesktopProtocol.NewSecret(),
            CreatedAt = DateTime.UtcNow,
        };
        database.DesktopApplications.Add(application);
        await database.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return StatusCode(StatusCodes.Status201Created, new { clientId = application.Id });
    }

    [HttpPost("{clientId:guid}/disable")]
    [SwaggerOperation(Summary = "停用桌面应用", Description = "指定应用 clientId，使用维护者会话和网页表单令牌确认停用。应用的下一次换码、续期或访问请求将被拒绝。")]
    public async Task<IActionResult> DisableAsync(Guid clientId, CancellationToken cancellationToken)
    {
        DateTime now = DateTime.UtcNow;
        await database.DesktopApplications
            .Where(app => app.Id == clientId && app.DisabledAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(app => app.DisabledAt, now), cancellationToken).ConfigureAwait(false);

        return NoContent();
    }
}
