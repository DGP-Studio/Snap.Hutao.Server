// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Cors;
using Snap.Hutao.Server.Controller.Filter;
using Snap.Hutao.Server.Model.WebPortal;
using Snap.Hutao.Server.Service.WebPortal;
using Swashbuckle.AspNetCore.Annotations;

namespace Snap.Hutao.Server.Controller;

[ApiController]
[Authorize(AuthenticationSchemes = WebPortalAuthentication.Scheme)]
[DisableCors]
[TypeFilter(typeof(ClientUserAgentAntiforgeryFilter))]
[Route("api/web/email-recovery")]
public sealed class WebEmailRecoveryController : ControllerBase
{
    private readonly AccountEmailRecoveryService recovery;

    public WebEmailRecoveryController(AccountEmailRecoveryService recovery)
    {
        this.recovery = recovery;
    }

    [AllowAnonymous]
    [HttpPost("confirm")]
    [RequestSizeLimit(1024)]
    [SwaggerOperation(Summary = "确认新登录邮箱", Description = "无需登录。提交新邮箱收到的 Code 和网页表单令牌 X-Hutao-CSRF。验证后可用新邮箱登录。")]
    public async Task<IActionResult> ConfirmAsync(EmailRecoveryConfirmation request, CancellationToken cancellationToken)
    {
        return await recovery.ConfirmAsync(request.Code, cancellationToken).ConfigureAwait(false) switch
        {
            AccountManagementResult.Success => NoContent(),
            AccountManagementResult.EmailInUse => Conflict(new { error = "emailInUse" }),
            AccountManagementResult.Conflict => Conflict(new { error = "conflict" }),
            _ => BadRequest(new { error = "recoveryInvalid" }),
        };
    }
}
