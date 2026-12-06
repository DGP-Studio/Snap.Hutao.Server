// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Cors;
using Snap.Hutao.Server.Controller.Filter;
using Snap.Hutao.Server.Model.WebPortal;
using Snap.Hutao.Server.Service.WebPortal;
using Swashbuckle.AspNetCore.Annotations;
using System.Globalization;
using System.Security.Claims;

namespace Snap.Hutao.Server.Controller;

[ApiController]
[DisableCors]
[Authorize(Policy = WebPortalAuthentication.MaintainerPolicy)]
[TypeFilter(typeof(ClientUserAgentAntiforgeryFilter))]
[RequestSizeLimit(8192)]
[Route("api/web/maintenance")]
public sealed class WebBenefitGrantController : ControllerBase
{
    private readonly BenefitGrantService grants;

    public WebBenefitGrantController(BenefitGrantService grants)
    {
        this.grants = grants;
    }

    private int ActorId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!, CultureInfo.InvariantCulture);

    [HttpGet("users/{userId:int:min(1)}/benefit-grants")]
    [SwaggerOperation(Summary = "查看本人最近对指定通行证的发放记录", Description = "使用维护者网页会话。返回本人向该通行证发放的最近 10 条记录，时间为 Unix 秒。")]
    public async Task<IActionResult> GetRecentForUserAsync(int userId, CancellationToken cancellationToken)
    {
        return Ok(await grants.GetRecentAsync(ActorId, userId, cancellationToken).ConfigureAwait(false));
    }

    [HttpGet("user-activity/benefit-grants")]
    [SwaggerOperation(Summary = "查看本人最近的全体发放记录", Description = "使用维护者网页会话。返回本人最近 10 条全体发放记录，时间为 Unix 秒。")]
    public async Task<IActionResult> GetRecentForAllUsersAsync(CancellationToken cancellationToken)
    {
        return Ok(await grants.GetRecentAsync(ActorId, null, cancellationToken).ConfigureAwait(false));
    }

    [HttpPost("users/{userId:int:min(1)}/benefit-grants")]
    [SwaggerOperation(Summary = "为指定通行证发放云权益", Description = """
        使用维护者网页会话和 X-Hutao-CSRF。
        - Service 为 gachaLog（祈愿备份）或 cdn（下载加速）。
        - Days 为增加的整数天数，至少为 1。
        - OperationId 为本次发放的 UUID。重试同一次发放时重复使用相同参数和编号。
        """)]
    public Task<IActionResult> GrantForUserAsync(int userId, BenefitGrantRequest request, CancellationToken cancellationToken)
    {
        return GrantAsync(userId, request, cancellationToken);
    }

    [HttpPost("user-activity/benefit-grants")]
    [SwaggerOperation(Summary = "为全体通行证发放云权益", Description = """
        使用维护者网页会话和 X-Hutao-CSRF。为当前已注册的通行证发放权益时长。
        - Service 为 gachaLog（祈愿备份）或 cdn（下载加速）。
        - Days 为增加的整数天数，至少为 1。
        - OperationId 为本次发放的 UUID。重试同一次发放时重复使用相同参数和编号。
        """)]
    public Task<IActionResult> GrantForAllUsersAsync(BenefitGrantRequest request, CancellationToken cancellationToken)
    {
        return GrantAsync(null, request, cancellationToken);
    }

    private async Task<IActionResult> GrantAsync(int? userId, BenefitGrantRequest request, CancellationToken cancellationToken)
    {
        var (result, grant) = await grants.GrantAsync(ActorId, userId, request, cancellationToken).ConfigureAwait(false);

        return result switch
        {
            AccountManagementResult.Success => Ok(new { operationId = grant!.Id, affectedUsers = grant.AffectedUsers, expiresAt = grant.ExpiresAt }),
            AccountManagementResult.NotFound => NotFound(new { error = "notFound" }),
            AccountManagementResult.Conflict => Conflict(new { error = "grantOperationConflict" }),
            _ => BadRequest(new { error = "invalidRequest" }),
        };
    }
}
