// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.WebUtilities;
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
[Authorize(AuthenticationSchemes = WebPortalAuthentication.Scheme)]
[TypeFilter(typeof(ClientUserAgentAntiforgeryFilter))]
[Route("api/web/desktop-authorization")]
public sealed class WebDesktopConsentController : ControllerBase
{
    private readonly AppDbContext database;
    private readonly DesktopFlowStore flow;
    private readonly DesktopTokenService tokens;

    public WebDesktopConsentController(AppDbContext database, DesktopFlowStore flow, DesktopTokenService tokens)
    {
        this.database = database;
        this.flow = flow;
        this.tokens = tokens;
    }

    [HttpGet("{requestId}")]
    [SwaggerOperation(Summary = "读取本次授权请求", Description = "使用发起授权的浏览器和网页会话读取当前账号、应用和申请的权限。")]
    public async Task<IActionResult> GetAsync(string requestId, CancellationToken cancellationToken)
    {
        DesktopChallenge? challenge = await ReadAsync(requestId, consume: false).ConfigureAwait(false);
        if (challenge is null || await GetApplicationAsync(challenge, cancellationToken).ConfigureAwait(false) is not { } application)
        {
            return NotFound(new { error = "desktopRequestExpired" });
        }

        HutaoUser user = WebPortalAuthentication.CurrentUser(HttpContext);
        return Ok(new
        {
            name = application.Name,
            publisher = application.Publisher,
            scope = DesktopProtocol.FormatScope(challenge.Scopes),
            userId = user.Id,
            userName = user.UserName,
        });
    }

    [HttpPost("{requestId}")]
    [RequestSizeLimit(2048)]
    [SwaggerOperation(Summary = "确认或取消桌面应用授权", Description = "携带网页表单令牌，提交当前确认页上的 UserId 和 Approve。批准含 profile 的请求时，DisplayedScope 须包含页面展示的全部权限。HTTP 环回由浏览器直接访问 callback。使用应用自定义协议时 openApp 为 true，由用户点击链接返回应用。")]
    public async Task<IActionResult> DecideAsync(string requestId, [FromBody] DesktopConsent request, CancellationToken cancellationToken)
    {
        HutaoUser user = WebPortalAuthentication.CurrentUser(HttpContext);
        if (user.Id != request.UserId)
        {
            return Conflict(new { error = "desktopAccountChanged" });
        }

        DesktopChallenge? challenge = await ReadAsync(requestId, consume: true).ConfigureAwait(false);
        if (challenge is null || await GetApplicationAsync(challenge, cancellationToken).ConfigureAwait(false) is null)
        {
            return NotFound(new { error = "desktopRequestExpired" });
        }

        Response.Cookies.Delete(DesktopFlowStore.CookieName(requestId), DesktopFlowStore.BrowserCookie);
        string callback = QueryHelpers.AddQueryString(challenge.RedirectUri, "state", challenge.State);
        if (request.Approve)
        {
            if ((challenge.Scopes.HasFlag(DesktopScope.Profile) || request.DisplayedScope is not null)
                && (!DesktopProtocol.TryParseScope(request.DisplayedScope, out DesktopScope displayed) || displayed != challenge.Scopes))
            {
                return Conflict(new { error = "desktopRequestExpired" });
            }

            string code = await tokens.CreateCodeAsync(challenge, user, cancellationToken).ConfigureAwait(false);
            callback = QueryHelpers.AddQueryString(callback, "code", code);
        }
        else
        {
            callback = QueryHelpers.AddQueryString(callback, "error", "access_denied");
        }

        return Ok(new
        {
            callback,
            openApp = !challenge.RedirectUri.StartsWith("http://", StringComparison.Ordinal),
        });
    }

    private Task<DesktopChallenge?> ReadAsync(string requestId, bool consume)
    {
        if (!DesktopProtocol.IsConsentRequestId(requestId)
            || !Request.Cookies.TryGetValue(DesktopFlowStore.CookieName(requestId), out string? browserSecret)
            || !DesktopProtocol.IsHandle(browserSecret))
        {
            return Task.FromResult<DesktopChallenge?>(null);
        }

        return flow.ReadAsync(requestId, browserSecret!, consume);
    }

    private async Task<DesktopApplication?> GetApplicationAsync(DesktopChallenge challenge, CancellationToken cancellationToken)
    {
        DesktopApplication? application = await database.DesktopApplications.AsNoTracking()
            .SingleOrDefaultAsync(app => app.Id == challenge.ClientId && app.DisabledAt == null, cancellationToken).ConfigureAwait(false);

        return application?.Scopes.HasFlag(challenge.Scopes) == true
            && DesktopProtocol.TryGetRegisteredRedirect(challenge.RedirectUri, requireLoopbackPort: true, out string registered)
            && string.Equals(application.RedirectUri, registered, StringComparison.Ordinal)
            ? application : null;
    }
}
