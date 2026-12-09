// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Cors;
using Snap.Hutao.Server.Controller.Filter;
using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.WebPortal;
using Snap.Hutao.Server.Option;
using Snap.Hutao.Server.Service.WebPortal;
using Swashbuckle.AspNetCore.Annotations;

namespace Snap.Hutao.Server.Controller;

[ApiController]
[ApiExplorerSettings(IgnoreApi = true)]
[DisableCors]
[Authorize(Policy = WebPortalAuthentication.MaintainerPolicy)]
[TypeFilter(typeof(ClientUserAgentAntiforgeryFilter))]
[Route("api/web/maintenance/settings/github")]
public sealed class WebGithubSettingsController(AppDbContext db, AppOptions options) : ControllerBase
{
    [HttpGet]
    [SwaggerOperation(Summary = "读取网页 GitHub 注册设置", Description = "使用维护者会话。返回注册开关、OAuth 配置是否齐备及修订号。")]
    public async Task<IActionResult> GetAsync(CancellationToken cancellationToken)
    {
        var row = await db.WebGithubSettings.AsNoTracking().SingleAsync(row => row.Id == 1, cancellationToken).ConfigureAwait(false);
        return Ok(new { enabled = row.Enabled ?? options.Github?.RegistrationEnabled ?? false, configured = Configured(), revision = row.Revision });
    }

    [HttpPut]
    [SwaggerOperation(Summary = "设置是否允许网页 GitHub 建号", Description = "提交 Enabled、Revision 和网页表单令牌。发生并发修改时重新读取确认。不会改变已绑定账号登录。")]
    public async Task<IActionResult> UpdateAsync([FromBody] WebGithubSettingsUpdate update, CancellationToken cancellationToken)
    {
        if (update.Enabled == true && !Configured())
        {
            return BadRequest(new { error = "githubNotConfigured" });
        }

        Guid revision = Guid.NewGuid();
        int count = await db.WebGithubSettings.Where(row => row.Id == 1 && row.Revision == update.Revision)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.Enabled, update.Enabled).SetProperty(row => row.Revision, revision), cancellationToken).ConfigureAwait(false);
        return count == 1 ? NoContent() : Conflict(new { error = "conflict" });
    }

    private bool Configured()
    {
        return !string.IsNullOrWhiteSpace(options.Github?.ClientId) && !string.IsNullOrWhiteSpace(options.Github.ClientSecret);
    }
}
