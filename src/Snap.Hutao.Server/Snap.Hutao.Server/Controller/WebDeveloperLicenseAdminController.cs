// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Cors;
using Snap.Hutao.Server.Controller.Filter;
using Snap.Hutao.Server.Model.WebPortal;
using Snap.Hutao.Server.Service.Licensing;
using Snap.Hutao.Server.Service.WebPortal;
using Swashbuckle.AspNetCore.Annotations;

namespace Snap.Hutao.Server.Controller;

[ApiController]
[ApiExplorerSettings(IgnoreApi = true)]
[DisableCors]
[Authorize(Policy = WebPortalAuthentication.MaintainerPolicy)]
[TypeFilter(typeof(ClientUserAgentAntiforgeryFilter))]
[Route("api/web/maintenance/developer-licenses")]
public sealed class WebDeveloperLicenseAdminController : ControllerBase
{
    private readonly AccessionService accession;

    public WebDeveloperLicenseAdminController(AccessionService accession)
    {
        this.accession = accession;
    }

    [HttpGet]
    [SwaggerOperation(Summary = "查询开发者许可申请", Description = "使用维护者网页会话。默认查询待审核申请；Processed 为 true 时查询已处理记录。下一页传入 NextBeforeId。")]
    public async Task<IActionResult> ListAsync([FromQuery] bool processed, [FromQuery] long? beforeId, CancellationToken cancellationToken)
    {
        return Ok(await accession.ListAsync(processed, beforeId, cancellationToken).ConfigureAwait(false));
    }

    [HttpPost("{id:long}/review")]
    [RequestSizeLimit(4096)]
    [SwaggerOperation(Summary = "审批开发者许可申请", Description = "提供申请 ID、Approve 和网页表单令牌。拒绝时需填写 Reason。收到 409 时刷新列表。")]
    public async Task<IActionResult> ReviewAsync(long id, ReviewDecision request, CancellationToken cancellationToken)
    {
        int result = await accession.ReviewAsync(id, WebPortalAuthentication.CurrentUser(HttpContext).Id, request, cancellationToken).ConfigureAwait(false);
        return result == StatusCodes.Status409Conflict ? Conflict(new { error = "reviewConflict" }) : StatusCode(result);
    }
}
