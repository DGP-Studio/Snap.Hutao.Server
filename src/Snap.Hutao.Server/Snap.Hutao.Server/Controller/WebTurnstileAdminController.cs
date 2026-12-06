// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Cors;
using Snap.Hutao.Server.Controller.Filter;
using Snap.Hutao.Server.Model.WebPortal;
using Snap.Hutao.Server.Service.Turnstile;
using Snap.Hutao.Server.Service.WebPortal;
using Swashbuckle.AspNetCore.Annotations;

namespace Snap.Hutao.Server.Controller;

[ApiController]
[ApiExplorerSettings(IgnoreApi = true)]
[DisableCors]
[Authorize(Policy = WebPortalAuthentication.MaintainerPolicy)]
[TypeFilter(typeof(ClientUserAgentAntiforgeryFilter))]
[Route("api/web/maintenance/turnstile")]
public sealed class WebTurnstileAdminController : ControllerBase
{
    private readonly TurnstileSettingsService settings;

    public WebTurnstileAdminController(TurnstileSettingsService settings)
    {
        this.settings = settings;
    }

    [HttpGet]
    [SwaggerOperation(Summary = "查看 Turnstile 网页验证配置", Description = "使用维护者网页会话。返回开关、公开 Site Key、允许域名和修订号。Secret Key 只返回是否已配置。")]
    public async Task<IActionResult> GetAsync(CancellationToken cancellationToken)
    {
        if (await settings.ReadAsync(cancellationToken).ConfigureAwait(false) is not { } policy)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "unavailable" });
        }

        return Ok(new
        {
            enabled = policy.Required,
            siteKey = policy.Widget.SiteKey,
            allowedHostnames = policy.Widget.AllowedHostnames,
            hasSecret = !string.IsNullOrWhiteSpace(policy.Widget.SecretKey),
            revision = policy.Revision,
        });
    }

    [HttpPut]
    [RequestSizeLimit(65536)]
    [SwaggerOperation(Summary = "保存 Turnstile 网页验证配置", Description = "提交 Enabled、SiteKey、AllowedHostnames 和当前 Revision，附带 X-Hutao-CSRF。SecretKey 留空时保留当前密钥。收到 409 后重新查询。")]
    public async Task<IActionResult> SaveAsync([FromBody] TurnstileSettingsUpdate update, CancellationToken cancellationToken)
    {
        return await settings.UpdateAsync(update, cancellationToken).ConfigureAwait(false) switch
        {
            TurnstileUpdateResult.Saved => NoContent(),
            TurnstileUpdateResult.Conflict => Conflict(new { error = "turnstileConflict" }),
            TurnstileUpdateResult.Invalid => BadRequest(new { error = "turnstileInvalid" }),
            _ => StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "unavailable" }),
        };
    }
}
