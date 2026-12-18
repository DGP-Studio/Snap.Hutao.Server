// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Cors;
using Snap.Hutao.Server.Controller.Filter;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Model.WebPortal;
using Snap.Hutao.Server.Service.OAuth;
using Snap.Hutao.Server.Service.WebPortal;
using Swashbuckle.AspNetCore.Annotations;

namespace Snap.Hutao.Server.Controller;

[ApiController]
[ApiExplorerSettings(IgnoreApi = true)]
[DisableCors]
[Authorize(AuthenticationSchemes = WebPortalAuthentication.Scheme)]
[TypeFilter(typeof(ClientUserAgentAntiforgeryFilter))]
[Route("api/web/auth")]
public sealed class WebPortalAuthController : ControllerBase
{
    private readonly WebPortalSignIn signIn;

    public WebPortalAuthController(WebPortalSignIn signIn)
    {
        this.signIn = signIn;
    }

    [AllowAnonymous]
    [HttpGet("antiforgery")]
    [SwaggerOperation(Summary = "获取网页表单令牌", Description = "保留响应 Cookie，写请求带上 X-Hutao-CSRF。登录后重新获取。")]
    public IActionResult GetAntiforgery([FromServices] IAntiforgery antiforgery)
    {
        return Ok(new { token = antiforgery.GetAndStoreTokens(HttpContext).RequestToken });
    }

    [AllowAnonymous]
    [HttpPost("login")]
    [RequestSizeLimit(8192)]
    [SwaggerOperation(Summary = "登录胡桃云网页", Description = "通过 HTTPS 提交 UserName、Password 和网页表单令牌。开启人机验证时提交 TurnstileToken，action 为 web_login。")]
    public async Task<IActionResult> LoginAsync([FromBody] WebPasswordLogin request)
    {
        int status = await signIn.SignInWithPasswordAsync(HttpContext, request.UserName, request.Password, request.TurnstileToken, maintainerOnly: false).ConfigureAwait(false);
        return status switch
        {
            StatusCodes.Status204NoContent => NoContent(),
            StatusCodes.Status400BadRequest => BadRequest(new { error = "captchaFailed" }),
            StatusCodes.Status429TooManyRequests => StatusCode(status, new { error = "rateLimited" }),
            _ => Unauthorized(new { error = "invalidLogin" }),
        };
    }

    [AllowAnonymous]
    [HttpGet("providers")]
    [SwaggerOperation(Summary = "查询可用的网页登录方式", Description = "返回 github 与 discord 是否已配置。建号开关不影响已绑定用户登录。")]
    public IActionResult Providers()
    {
        return Ok(new { github = signIn.GithubConfigured, discord = signIn.DiscordConfigured });
    }

    [AllowAnonymous]
    [HttpPost("github")]
    [RequestSizeLimit(8192)]
    [SwaggerOperation(Summary = "开始网页 GitHub 登录", Description = "可提交站内 ReturnTo；无需人机验证。Locale 字段仅为旧版兼容保留，不控制页面语言。验证成功后让浏览器访问响应的 url。")]
    public async Task<IActionResult> StartGithubAsync([FromBody] WebOAuthLogin request)
    {
        return OAuthAuthorizationReply(await signIn.StartOAuthAsync(HttpContext, OAuthProviderKind.Github, request.ReturnTo).ConfigureAwait(false));
    }

    [AllowAnonymous]
    [HttpGet("github/link")]
    [SwaggerOperation(Summary = "查看待绑定的 GitHub 账号", Description = "在发起授权的浏览器中获取待确认邮箱、GitHub 用户名及请求标识。过期时重新发起授权。")]
    public async Task<IActionResult> ReadLinkAsync()
    {
        var link = await signIn.ReadPasswordLinkAsync(HttpContext, OAuthProviderKind.Github).ConfigureAwait(false);
        return link is null ? StatusCode(410, new { error = "oauthExpired" })
            : Ok(new { email = link.Email, github = link.Identity.DisplayName, requestId = link.RequestId });
    }

    [AllowAnonymous]
    [HttpPost("github/link")]
    [RequestSizeLimit(8192)]
    [SwaggerOperation(Summary = "验证密码并绑定 GitHub", Description = "提交 RequestId、Password、表单令牌及启用验证时的 web_login TurnstileToken。成功后打开站内 url。")]
    public async Task<IActionResult> ConfirmLinkAsync([FromBody] WebOAuthLinkConfirmation request)
    {
        var result = await signIn.ConfirmPasswordLinkAsync(HttpContext, OAuthProviderKind.Github, request).ConfigureAwait(false);
        return result.Url is null ? StatusCode(result.Status, new { error = result.Error }) : Ok(new { url = result.Url });
    }

    [HttpPost("github/bind")]
    [RequestSizeLimit(8192)]
    [SwaggerOperation(Summary = "开始绑定当前通行证的 GitHub 账号", Description = "使用当前网页会话和 X-Hutao-CSRF，随后让浏览器访问响应中的 url。授权完成后使用同一会话返回个人中心。")]
    public async Task<IActionResult> StartGithubBindingAsync()
    {
        return OAuthAuthorizationReply(await signIn.StartBindingAsync(HttpContext, OAuthProviderKind.Github).ConfigureAwait(false));
    }

    [AllowAnonymous]
    [HttpPost("discord")]
    [RequestSizeLimit(8192)]
    [SwaggerOperation(Summary = "开始网页 Discord 登录", Description = "可提交站内 ReturnTo；每次均须授权读取已验证的 Discord 邮箱。Locale 字段仅为旧版兼容保留，不控制页面语言。验证成功后让浏览器访问响应的 url。")]
    public async Task<IActionResult> StartDiscordAsync([FromBody] WebOAuthLogin request)
    {
        return OAuthAuthorizationReply(await signIn.StartOAuthAsync(HttpContext, OAuthProviderKind.Discord, request.ReturnTo).ConfigureAwait(false));
    }

    [AllowAnonymous]
    [HttpGet("discord/link")]
    [SwaggerOperation(Summary = "查看待绑定的 Discord 账号", Description = "在发起授权的浏览器中获取待确认邮箱、Discord 用户名及请求标识。过期时重新发起授权。")]
    public async Task<IActionResult> ReadDiscordLinkAsync()
    {
        var link = await signIn.ReadPasswordLinkAsync(HttpContext, OAuthProviderKind.Discord).ConfigureAwait(false);
        return link is null ? StatusCode(410, new { error = "oauthExpired" })
            : Ok(new { email = link.Email, discord = link.Identity.DisplayName, requestId = link.RequestId });
    }

    [AllowAnonymous]
    [HttpPost("discord/link")]
    [RequestSizeLimit(8192)]
    [SwaggerOperation(Summary = "验证密码并绑定 Discord", Description = "提交 RequestId、Password、表单令牌及启用验证时的 web_login TurnstileToken。成功后打开站内 url。")]
    public async Task<IActionResult> ConfirmDiscordLinkAsync([FromBody] WebOAuthLinkConfirmation request)
    {
        var result = await signIn.ConfirmPasswordLinkAsync(HttpContext, OAuthProviderKind.Discord, request).ConfigureAwait(false);
        return result.Url is null ? StatusCode(result.Status, new { error = result.Error }) : Ok(new { url = result.Url });
    }

    [HttpPost("discord/bind")]
    [RequestSizeLimit(8192)]
    [SwaggerOperation(Summary = "开始绑定当前通行证的 Discord 账号", Description = "使用当前网页会话和 X-Hutao-CSRF，随后让浏览器访问响应中的 url。Discord 邮箱须已验证，可与通行证邮箱不同。授权完成后使用同一会话返回个人中心。")]
    public async Task<IActionResult> StartDiscordBindingAsync()
    {
        return OAuthAuthorizationReply(await signIn.StartBindingAsync(HttpContext, OAuthProviderKind.Discord).ConfigureAwait(false));
    }

    [HttpGet("session")]
    [SwaggerOperation(Summary = "查看当前网页账号", Description = "使用会话 Cookie，返回当前账号、服务到期时间及维护者权限。")]
    public IActionResult GetSession()
    {
        HutaoUser user = WebPortalAuthentication.CurrentUser(HttpContext);
        return Ok(new
        {
            userId = user.Id,
            userName = user.UserName,
            isMaintainer = user.IsMaintainer,
            isLicensedDeveloper = user.IsLicensedDeveloper,
            gachaLogExpireAt = DateTimeOffset.FromUnixTimeSeconds(user.GachaLogExpireAt),
            cdnExpireAt = DateTimeOffset.FromUnixTimeSeconds(user.CdnExpireAt),
        });
    }

    [HttpPost("logout")]
    [SwaggerOperation(Summary = "退出胡桃云网页", Description = "提供会话 Cookie 和网页表单令牌，撤销当前浏览器会话。")]
    public async Task<IActionResult> LogoutAsync()
    {
        await WebPortalAuthentication.SignOutAsync(HttpContext).ConfigureAwait(false);
        return NoContent();
    }

    private IActionResult OAuthAuthorizationReply((int Status, string? Url) result)
    {
        return result.Status switch
        {
            StatusCodes.Status200OK => Ok(new { url = result.Url }),
            StatusCodes.Status401Unauthorized => Unauthorized(),
            StatusCodes.Status429TooManyRequests => StatusCode(result.Status, new { error = "rateLimited" }),
            _ => StatusCode(result.Status, new { error = "unavailable" }),
        };
    }
}
