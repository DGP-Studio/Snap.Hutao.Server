// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Authentication;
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
[Route("api/web")]
[RequestSizeLimit(8192)]
public sealed class WebAccountProfileController : ControllerBase
{
    private const string Profile = "account/profile";
    private const string Recovery = "auth/password-reset";

    private readonly WebAccountProfileService profiles;

    public WebAccountProfileController(WebAccountProfileService profiles)
    {
        this.profiles = profiles;
    }

    [HttpGet(Profile)]
    [SwaggerOperation(Summary = "查看当前通行证的安全设置", Description = "使用网页会话 Cookie，返回邮箱和验证、密码及 GitHub 绑定状态。")]
    public async Task<IActionResult> GetAsync(CancellationToken cancellationToken)
    {
        return Ok(await profiles.ReadAsync(CurrentUser(), cancellationToken).ConfigureAwait(false));
    }

    [HttpPost(Profile + "/code")]
    [SwaggerOperation(Summary = "为当前通行证申请邮箱验证码", Description = "提交 Purpose 和网页表单令牌。可选择 verifyEmail、changeEmailCurrent、changeEmailNew 或 setPassword。新邮箱需提交 Email。")]
    public async Task<IActionResult> SendProfileCodeAsync([FromBody] WebAccountCodeRequest request)
    {
        return Reply(await profiles.SendProfileCodeAsync(HttpContext, CurrentUser(), request).ConfigureAwait(false));
    }

    [HttpPost(Profile + "/verify-email")]
    [SwaggerOperation(Summary = "验证当前通行证邮箱", Description = "提交 RequestId、Code 和网页表单令牌。")]
    public async Task<IActionResult> ConfirmEmailAsync([FromBody] WebEmailCode request)
    {
        return Reply(await profiles.ConfirmEmailAsync(HttpContext, CurrentUser(), request).ConfigureAwait(false));
    }

    [HttpPost(Profile + "/change-email")]
    [SwaggerOperation(Summary = "更换当前通行证邮箱", Description = "提交 Email、CurrentEmail 和 NewEmail 两组验证码及网页表单令牌。成功后请重新登录。")]
    public async Task<IActionResult> ChangeEmailAsync([FromBody] WebEmailChange request)
    {
        WebAccountResult result = await profiles.ChangeEmailAsync(HttpContext, CurrentUser(), request).ConfigureAwait(false);
        return await ReplyAfterCredentialChangeAsync(result).ConfigureAwait(false);
    }

    [HttpPost(Profile + "/password")]
    [SwaggerOperation(Summary = "更新或首次设置通行证密码", Description = "提交 Password 和网页表单令牌。有密码时提供 CurrentPassword，首次设置时提供 Verification 邮箱验证码。")]
    public async Task<IActionResult> ChangePasswordAsync([FromBody] WebPasswordChange request)
    {
        WebAccountResult result = await profiles.ChangePasswordAsync(HttpContext, CurrentUser(), request).ConfigureAwait(false);
        return await ReplyAfterCredentialChangeAsync(result).ConfigureAwait(false);
    }

    [AllowAnonymous]
    [HttpPost(Recovery + "/code")]
    [SwaggerOperation(Summary = "申请找回密码验证码", Description = "提交 Email 和网页表单令牌。开启人机验证时提交 TurnstileToken，action 为 web_password_reset。")]
    public async Task<IActionResult> SendResetCodeAsync([FromBody] WebAccountCodeRequest request)
    {
        return Reply(await profiles.SendResetCodeAsync(HttpContext, request).ConfigureAwait(false));
    }

    [AllowAnonymous]
    [HttpPost(Recovery)]
    [SwaggerOperation(Summary = "使用邮箱验证码找回密码", Description = "提交 Email、Password、Verification 和网页表单令牌。成功后请使用新密码登录。")]
    public async Task<IActionResult> ResetPasswordAsync([FromBody] WebPasswordChange request)
    {
        return Reply(await profiles.ResetPasswordAsync(HttpContext, request).ConfigureAwait(false));
    }

    private HutaoUser CurrentUser()
    {
        return WebPortalAuthentication.CurrentUser(HttpContext);
    }

    private IActionResult Reply(WebAccountResult result)
    {
        if (result.Status == StatusCodes.Status204NoContent)
        {
            return NoContent();
        }

        if (result.Status == StatusCodes.Status202Accepted)
        {
            return Accepted(new { requestId = result.RequestId, retryAfter = result.RetryAfter });
        }

        if (result.RetryAfter > 0)
        {
            Response.Headers.RetryAfter = result.RetryAfter.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        return StatusCode(result.Status, new { error = result.Error });
    }

    private async Task<IActionResult> ReplyAfterCredentialChangeAsync(WebAccountResult result)
    {
        if (result.Status == StatusCodes.Status204NoContent)
        {
            // The new security stamp has already invalidated the stored ticket.
            await HttpContext.SignOutAsync(WebPortalAuthentication.Scheme).ConfigureAwait(false);
        }

        return Reply(result);
    }
}
