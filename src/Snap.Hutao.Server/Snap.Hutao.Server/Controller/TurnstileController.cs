// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.Response;
using Snap.Hutao.Server.Option;
using Swashbuckle.AspNetCore.Annotations;

namespace Snap.Hutao.Server.Controller;

[ApiController]
[Route("Turnstile")]
[ApiExplorerSettings(GroupName = "Passport")]
public sealed class TurnstileController : ControllerBase
{
    private readonly AppOptions options;

    public TurnstileController(AppOptions options)
    {
        this.options = options;
    }

    [HttpGet("Config")]
    [SwaggerOperation(Summary = "获取网页人机验证配置", Description = "返回 Turnstile 可用状态 Enabled 和公开的 SiteKey。无需登录；不可用时请勿提交许可证申请或匿名兑换。")]
    public IActionResult Config()
    {
        Response.Headers.CacheControl = "no-store";
        TurnstileOptions turnstile = options.GetTurnstileOptions();
        return Response<object>.Success("获取配置成功", new { Enabled = turnstile.IsAvailable, SiteKey = turnstile.IsAvailable ? turnstile.SiteKey : null });
    }
}
