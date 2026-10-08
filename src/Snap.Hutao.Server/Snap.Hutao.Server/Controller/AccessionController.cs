// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Controller.Filter;
using Snap.Hutao.Server.Model.OpenSource;
using Snap.Hutao.Server.Model.Response;
using Snap.Hutao.Server.Service.Licensing;
using Swashbuckle.AspNetCore.Annotations;

namespace Snap.Hutao.Server.Controller;

[ApiController]
[Route("[controller]")]
[ApiExplorerSettings(IgnoreApi = true)]
public sealed class AccessionController : ControllerBase
{
    private readonly AccessionService accessionService;

    public AccessionController(AccessionService accessionService)
    {
        this.accessionService = accessionService;
    }

    [HttpPost("ApplyOpenSourceLicense")]
    [SwaggerOperation(Summary = "申请开源开发者许可证", Description = """
        UserName：胡桃账号邮箱。ProjectUrl：维护的开源项目地址。Token：本次 Turnstile 验证令牌，action 为 license_application。
        每次提交后须重新完成人机验证。成功提交后请等待邮件答复。
        """)]
    public async Task<IActionResult> ApplyOpenSourceLicenseAsync([FromBody] LicenseApplication info, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        return await accessionService.ProcessApplicationAsync(info, cancellationToken).ConfigureAwait(false) switch
        {
            ApplicationProcessResult.Ok => Model.Response.Response.Success("申请成功，请耐心等待"),
            ApplicationProcessResult.TurnstileVerificationFailed => Model.Response.Response.Fail(ReturnCode.CaptchaVerifyFailed, "申请失败，人机验证失败，请重新完成验证"),
            ApplicationProcessResult.UsetNotExists => Model.Response.Response.Fail(ReturnCode.UserNameNotExists, "申请失败，账户不存在"),
            ApplicationProcessResult.AlreadyApplied => Model.Response.Response.Fail(ReturnCode.AlreadyAppliedForLicense, "申请成功，请勿重复申请"),
            _ => throw new InvalidOperationException(),
        };
    }

    [HttpGet("ApproveOpenSourceLicense")]
    [SwaggerOperation(Summary = "批准开源开发者许可证申请", Description = "userName：申请账号。code：审批邮件中的批准凭证。仅供收到审批邮件的维护人员使用。")]
    public async Task<IActionResult> ApproveOpenSourceLicenseAsync([FromQuery] string userName, [FromQuery] string code)
    {
        if (string.IsNullOrEmpty(userName) || string.IsNullOrEmpty(code))
        {
            return Model.Response.Response.Fail(ReturnCode.LicenseApprovalFailed, "批准失败");
        }

        return await accessionService.ApproveApplicationAsync(userName, code).ConfigureAwait(false) switch
        {
            ApplicationApproveResult.Ok => Model.Response.Response.Success("批准成功"),
            ApplicationApproveResult.UsetNotExists => Model.Response.Response.Fail(ReturnCode.LicenseApprovalFailed, "批准失败，账户不存在"),
            ApplicationApproveResult.NoSuchApplication => Model.Response.Response.Fail(ReturnCode.LicenseApprovalFailed, "批准失败，申请不存在"),
            _ => Model.Response.Response.Fail(ReturnCode.LicenseApprovalFailed, "批准失败"),
        };
    }
}
