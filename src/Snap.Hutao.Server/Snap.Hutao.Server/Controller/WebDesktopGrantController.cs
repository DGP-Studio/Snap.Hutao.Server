// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Cors;
using Snap.Hutao.Server.Controller.Filter;
using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.DesktopAuth;
using Snap.Hutao.Server.Service.DesktopAuth;
using Snap.Hutao.Server.Service.WebPortal;
using Swashbuckle.AspNetCore.Annotations;

namespace Snap.Hutao.Server.Controller;

[ApiController]
[ApiExplorerSettings(IgnoreApi = true)]
[DisableCors]
[Authorize(AuthenticationSchemes = WebPortalAuthentication.Scheme)]
[TypeFilter(typeof(ClientUserAgentAntiforgeryFilter))]
[Route("api/web/account/desktop-applications")]
public sealed class WebDesktopGrantController : ControllerBase
{
    private readonly AppDbContext database;
    private readonly DesktopTokenService tokens;

    public WebDesktopGrantController(AppDbContext database, DesktopTokenService tokens)
    {
        this.database = database;
        this.tokens = tokens;
    }

    [HttpGet]
    [SwaggerOperation(Summary = "查看当前账号授权的桌面应用", Description = "使用网页会话获取仍有效的应用授权和已同意的权限。")]
    public async Task<IActionResult> ListAsync(CancellationToken cancellationToken)
    {
        int userId = WebPortalAuthentication.CurrentUser(HttpContext).Id;
        DateTime now = DateTime.UtcNow;
        var grants = await tokens.ActiveGrants(now).AsNoTracking()
            .Where(grant => grant.UserId == userId && ((grant.CodeHash != null && grant.CodeExpiresAt > now)
                || database.DesktopTokens.Any(token => token.GrantId == grant.Id && token.ConsumedAt == null && token.ExpiresAt > now)))
            .Select(grant => new { clientId = grant.ApplicationId, grant.Application.Name, grant.Application.Publisher, grant.Scopes })
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        return Ok(grants.GroupBy(grant => new { grant.clientId, grant.Name, grant.Publisher })
            .OrderBy(group => group.Key.Name, StringComparer.OrdinalIgnoreCase)
            .Select(group => new
            {
                group.Key.clientId,
                name = group.Key.Name,
                publisher = group.Key.Publisher,
                scope = DesktopProtocol.FormatScope(group.Aggregate((DesktopScope)0, (scopes, grant) => scopes | grant.Scopes)),
            }));
    }

    [HttpDelete("{clientId:guid}")]
    [SwaggerOperation(Summary = "撤销当前账号对桌面应用的授权", Description = "提供当前网页会话和网页表单令牌。指定应用在当前账号下的令牌和待兑换授权码立即失效。")]
    public async Task<IActionResult> RevokeAsync(Guid clientId, CancellationToken cancellationToken)
    {
        int userId = WebPortalAuthentication.CurrentUser(HttpContext).Id;
        DateTime now = DateTime.UtcNow;
        await database.DesktopGrants
            .Where(grant => grant.UserId == userId && grant.ApplicationId == clientId && grant.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(grant => grant.RevokedAt, now), cancellationToken).ConfigureAwait(false);

        return NoContent();
    }
}
