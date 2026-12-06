// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.Response;
using Snap.Hutao.Server.Service.Turnstile;
using Swashbuckle.AspNetCore.Annotations;

namespace Snap.Hutao.Server.Controller;

[ApiController]
[Route("Turnstile")]
[ApiExplorerSettings(GroupName = "Passport")]
public sealed class TurnstileController : ControllerBase
{
    private readonly TurnstileSettingsService settings;

    public TurnstileController(TurnstileSettingsService settings)
    {
        this.settings = settings;
    }

    [HttpGet("Config")]
    [SwaggerOperation(Summary = "获取网页人机验证配置", Description = "Required 表示操作须完成人机验证。Enabled 表示可加载组件。Required 为 true 且 Enabled 为 false 时请稍后重试。")]
    public async Task<IActionResult> Config(CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        TurnstilePolicy? policy = await settings.ReadAsync(cancellationToken).ConfigureAwait(false);
        bool required = policy?.Required ?? true;
        bool enabled = required && policy?.Widget.IsAvailable == true;
        return Response<object>.Success("获取配置成功", new { Required = required, Enabled = enabled, SiteKey = enabled ? policy!.Widget.SiteKey : null });
    }
}
