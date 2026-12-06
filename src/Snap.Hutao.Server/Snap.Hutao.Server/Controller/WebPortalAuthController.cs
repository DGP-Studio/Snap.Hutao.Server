// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Cors;
using Snap.Hutao.Server.Controller.Filter;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Model.WebPortal;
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
    [HttpPost("github")]
    [RequestSizeLimit(8192)]
    [SwaggerOperation(Summary = "开始网页 GitHub 登录", Description = "可提交 Locale 和站内 ReturnTo。开启人机验证时提交 TurnstileToken，action 为 web_login。验证成功后让浏览器访问响应的 url。")]
    public async Task<IActionResult> StartGithubAsync([FromBody] WebGithubLogin request)
    {
        (int status, string? url) = await signIn.StartGithubAsync(HttpContext, request.Locale, request.ReturnTo, request.TurnstileToken).ConfigureAwait(false);
        return status switch
        {
            StatusCodes.Status200OK => Ok(new { url }),
            StatusCodes.Status400BadRequest => BadRequest(new { error = "captchaFailed" }),
            StatusCodes.Status429TooManyRequests => StatusCode(status, new { error = "rateLimited" }),
            _ => StatusCode(status, new { error = "unavailable" }),
        };
    }

    [HttpGet("session")]
    [SwaggerOperation(Summary = "查看当前网页账号", Description = "使用会话 Cookie，返回当前账号、服务到期时间及维护者权限。")]
    public IActionResult GetSession()
    {
        HutaoUser user = WebPortalAuthentication.CurrentUser(HttpContext);
        return Ok(new
        {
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
}
