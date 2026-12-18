// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Cors;
using Snap.Hutao.Server.Controller.Filter;
using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.DesktopAuth;
using Snap.Hutao.Server.Model.WebPortal;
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
    private readonly DesktopApplicationService applications;

    public WebDesktopApplicationAdminController(AppDbContext database, DesktopApplicationService applications)
    {
        this.database = database;
        this.applications = applications;
    }

    [HttpGet]
    [SwaggerOperation(Summary = "查询已登记的桌面应用", Description = "使用维护者网页会话，查看已登记应用、所有者和停用状态。可关联应用的 ownerRevision 用于确认归属。")]
    public async Task<IActionResult> ListAsync(CancellationToken cancellationToken)
    {
        var apps = await database.DesktopApplications.AsNoTracking()
            .OrderByDescending(app => app.CreatedAt)
            .Select(app => new
            {
                app.Id, app.Name, app.Publisher, app.ProjectUrl, app.RedirectUri, app.Scopes, app.CreatedAt, app.DisabledAt, app.OwnerRevision,
                Owner = database.DesktopApplicationRequests.Where(request => request.ApplicationId == app.Id)
                    .Select(request => new { request.UserId, request.User.UserName }).FirstOrDefault(),
            })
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
            ownerRevision = app.Owner is null && !app.DisabledAt.HasValue ? (Guid?)app.OwnerRevision : null,
            ownerId = app.Owner?.UserId,
            owner = app.Owner?.UserName,
        }));
    }

    [HttpGet("requests")]
    [SwaggerOperation(Summary = "查询桌面应用审核记录", Description = """
        使用维护者网页会话。默认查询待审核申请，Processed 为 true 时查询已处理的申请。
        Page 从 1 开始，每页最多 25 条。HasNext 为 true 时可请求下一页。
        """)]
    public async Task<IActionResult> ListRequestsAsync(
        [FromQuery] bool processed,
        CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue / DesktopApplicationService.ReviewPageSize)] int page = 1)
    {
        return Ok(await applications.ListReviewRequestsAsync(processed, page, cancellationToken).ConfigureAwait(false));
    }

    [HttpPost("requests/{id:guid}/review")]
    [RequestSizeLimit(4096)]
    [SwaggerOperation(Summary = "审核桌面应用", Description = "提供申请 ID、Approve 和网页表单令牌。批准时通过 DisplayedScope 提交页面展示的全部申请权限。含 profile 的申请不接受旧版 ReviewedScope 代替。拒绝需填写 Reason。收到 409 时刷新列表。")]
    public async Task<IActionResult> ReviewAsync(Guid id, ReviewDecision request, CancellationToken cancellationToken)
    {
        int result = await applications.ReviewAsync(id, WebPortalAuthentication.CurrentUser(HttpContext).Id, request, cancellationToken).ConfigureAwait(false);
        return result == StatusCodes.Status409Conflict ? Conflict(new { error = "reviewConflict" }) : StatusCode(result);
    }

    [HttpPost]
    [RequestSizeLimit(8192)]
    [SwaggerOperation(Summary = "登记已获审核的桌面应用", Description = "提交 Name、Publisher、ProjectUrl、RedirectUri 和 Scope。回调支持 HTTP 环回或应用自定义协议。HTTP 环回登记会省略端口。需要维护者会话和网页表单令牌。成功返回 clientId。")]
    public async Task<IActionResult> RegisterAsync([FromBody] RegisterDesktopApplication request, CancellationToken cancellationToken)
    {
        var (clientId, error) = await applications.RegisterAsync(request, cancellationToken).ConfigureAwait(false);
        return clientId.HasValue
            ? StatusCode(StatusCodes.Status201Created, new { clientId })
            : BadRequest(new { error });
    }

    [HttpPut("{clientId:guid}/owner")]
    [RequestSizeLimit(4096)]
    [SwaggerOperation(Summary = "关联桌面应用所有者", Description = """
        使用维护者网页会话和 X-Hutao-CSRF。核实项目归属后，提交持证开发者的 UserId、确认时显示的 UserName 和打开确认框时的 OwnerRevision。
        仅可关联启用且没有所有者的应用。关联后开发者可申请新增权限、查看接入指南及停用应用。
        同一账号重复关联返回 204。收到 409 时刷新列表，重新核实项目归属和账号后再确认。
        """)]
    public async Task<IActionResult> AssignOwnerAsync(Guid clientId, AssignDesktopApplicationOwner request, CancellationToken cancellationToken)
    {
        int status = await applications.AssignOwnerAsync(clientId, WebPortalAuthentication.CurrentUser(HttpContext).Id, request, cancellationToken).ConfigureAwait(false);
        return status == StatusCodes.Status409Conflict ? Conflict(new { error = "desktopOwnerConflict" }) : StatusCode(status);
    }

    [HttpPost("{clientId:guid}/disable")]
    [SwaggerOperation(Summary = "停用桌面应用", Description = "指定应用 clientId，使用维护者会话和网页表单令牌确认停用。应用的下一次换码、续期或访问请求将被拒绝。")]
    public async Task<IActionResult> DisableAsync(Guid clientId, CancellationToken cancellationToken)
    {
        await applications.DisableAsync(clientId, WebPortalAuthentication.CurrentUser(HttpContext).Id, cancellationToken).ConfigureAwait(false);
        return NoContent();
    }
}
