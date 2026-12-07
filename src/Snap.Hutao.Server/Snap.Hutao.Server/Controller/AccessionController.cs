// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Swashbuckle.AspNetCore.Annotations;

namespace Snap.Hutao.Server.Controller;

[ApiController]
[Route("[controller]")]
[ApiExplorerSettings(IgnoreApi = true)]
public sealed class AccessionController : ControllerBase
{
    [HttpPost("ApplyOpenSourceLicense")]
    [SwaggerOperation(Summary = "旧版开发者许可申请入口", Description = "请使用返回的网页地址登录并提交完整的开发者许可申请。")]
    public IActionResult ApplyOpenSourceLicense()
    {
        Response.Headers.CacheControl = "no-store";
        return StatusCode(StatusCodes.Status410Gone, new { error = "developerPlatformRequired", url = "/account/developer-license/" });
    }

    [HttpGet("ApproveOpenSourceLicense")]
    [SwaggerOperation(Summary = "旧版开发者许可审批入口", Description = "打开维护者网页，在开发者许可审批队列中核对并处理申请。")]
    public IActionResult ApproveOpenSourceLicense()
    {
        Response.Headers.CacheControl = "no-store";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        return LocalRedirect("/account/maintenance/developer-licenses/");
    }
}
