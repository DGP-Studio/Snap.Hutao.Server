// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.WebUtilities;
using Snap.Hutao.Server.Core;
using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.DesktopAuth;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Option;
using Snap.Hutao.Server.Service.DesktopAuth;
using Swashbuckle.AspNetCore.Annotations;

namespace Snap.Hutao.Server.Controller;

[ApiController]
[ApiExplorerSettings(GroupName = "DesktopAuthorization")]
[DisableCors]
[Route(DesktopProtocol.ApiPath)]
public sealed class DesktopAuthorizationController : ControllerBase
{
    private readonly AppDbContext database;
    private readonly DesktopFlowStore flow;
    private readonly DesktopTokenService tokens;
    private readonly AppOptions options;

    public DesktopAuthorizationController(AppDbContext database, DesktopFlowStore flow, DesktopTokenService tokens, AppOptions options)
    {
        this.database = database;
        this.flow = flow;
        this.tokens = tokens;
        this.options = options;
    }

    [HttpGet("authorize")]
    [SwaggerOperation(Summary = "发起桌面应用授权", Description = "用系统浏览器打开。提供 response_type=code、client_id、已登记的自定义协议 redirect_uri，或添加当次端口的已登记环回地址、scope、state 和 S256 PKCE 参数。")]
    public async Task<IActionResult> AuthorizeAsync([FromQuery] DesktopAuthorizationRequest request, CancellationToken cancellationToken)
    {
        if (await IsRateLimitedAsync("authorize").ConfigureAwait(false))
        {
            return RateLimited();
        }

        if (Request.Query.Any(parameter => parameter.Value.Count != 1)
            || request.ResponseType != "code" || request.CodeChallengeMethod != "S256"
            || !DesktopProtocol.IsHandle(request.CodeChallenge) || !DesktopProtocol.IsState(request.State)
            || !DesktopProtocol.TryParseScope(request.Scope, out DesktopScope scopes)
            || !DesktopProtocol.TryGetRegisteredRedirect(request.RedirectUri, requireLoopbackPort: true, out string registered))
        {
            return BadRequest(new { error = "invalid_request" });
        }

        DesktopApplication? application = await database.DesktopApplications.AsNoTracking()
            .SingleOrDefaultAsync(app => app.Id == request.ClientId && app.DisabledAt == null, cancellationToken).ConfigureAwait(false);

        if (application is null || !string.Equals(application.RedirectUri, registered, StringComparison.Ordinal))
        {
            return BadRequest(new { error = "invalid_client" });
        }

        if (!application.Scopes.HasFlag(scopes))
        {
            return BadRequest(new { error = "invalid_scope" });
        }

        // Older pages and servers must reject requests for permissions they cannot display.
        string prefix = scopes.HasFlag(DesktopScope.Profile) ? "v3_" : scopes.HasFlag(DesktopScope.GachaDelete) ? "v2_" : string.Empty;
        string requestId = prefix + DesktopProtocol.NewSecret();
        string browserSecret = DesktopProtocol.NewSecret();
        await flow.StoreAsync(requestId, browserSecret, new()
        {
            ClientId = request.ClientId,
            Scopes = scopes,
            RedirectUri = request.RedirectUri!,
            State = request.State!,
            CodeChallenge = request.CodeChallenge!,
        }).ConfigureAwait(false);

        Response.Cookies.Append(DesktopFlowStore.CookieName(requestId), browserSecret, DesktopFlowStore.BrowserCookie);
        return LocalRedirect(QueryHelpers.AddQueryString(DesktopProtocol.PagePath, "request", requestId));
    }

    [HttpPost("token")]
    [Consumes("application/x-www-form-urlencoded")]
    [RequestSizeLimit(8192)]
    [SwaggerOperation(Summary = "兑换或续期桌面应用令牌", Description = """
        使用 HTTPS 表单提交 grant_type 和 client_id。
        authorization_code 请求另填 code、redirect_uri 和 code_verifier。
        refresh_token 请求另填 refresh_token，并在成功后替换客户端保存的刷新令牌。
        """)]
    public async Task<IActionResult> TokenAsync([FromForm] DesktopTokenRequest request, CancellationToken cancellationToken)
    {
        if (await IsRateLimitedAsync("token").ConfigureAwait(false))
        {
            return RateLimited();
        }

        if (Request.Form.Any(parameter => parameter.Value.Count != 1))
        {
            return BadRequest(new { error = "invalid_request" });
        }

        DesktopTokenResponse? response;
        switch (request.GrantType)
        {
            case "authorization_code":
                response = await tokens.ExchangeAsync(request, cancellationToken).ConfigureAwait(false);
                break;
            case "refresh_token":
                response = await tokens.RefreshAsync(request, cancellationToken).ConfigureAwait(false);
                break;
            default:
                return BadRequest(new { error = "unsupported_grant_type" });
        }

        return response is null ? BadRequest(new { error = "invalid_grant" }) : Ok(response);
    }

    private Task<bool> IsRateLimitedAsync(string operation)
    {
        return flow.IsRateLimitedAsync(operation, ClientIpAddress.Resolve(HttpContext, options.WebPortal.TrustedProxies));
    }

    private IActionResult RateLimited()
    {
        Response.Headers.RetryAfter = "60";
        return StatusCode(StatusCodes.Status429TooManyRequests, new { error = "slow_down" });
    }
}
