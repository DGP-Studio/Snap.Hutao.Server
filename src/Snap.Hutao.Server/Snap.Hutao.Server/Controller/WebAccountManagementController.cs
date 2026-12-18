// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Http.Extensions;
using Snap.Hutao.Server.Controller.Filter;
using Snap.Hutao.Server.Model.WebPortal;
using Snap.Hutao.Server.Service.WebPortal;
using Swashbuckle.AspNetCore.Annotations;
using System.Security.Claims;

namespace Snap.Hutao.Server.Controller;

[ApiController]
[DisableCors]
[Authorize(Policy = WebPortalAuthentication.MaintainerPolicy)]
[TypeFilter(typeof(ClientUserAgentAntiforgeryFilter))]
[RequestSizeLimit(8192)]
[Route("api/web/maintenance/users")]
public sealed class WebAccountManagementController : ControllerBase
{
    private readonly AccountManagementService accounts;
    private readonly AccountEmailRecoveryService recovery;

    public WebAccountManagementController(AccountManagementService accounts, AccountEmailRecoveryService recovery)
    {
        this.accounts = accounts;
        this.recovery = recovery;
    }

    private int ActorId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!, System.Globalization.CultureInfo.InvariantCulture);

    private string ConfirmationPage => UriHelper.BuildAbsolute(Request.Scheme, Request.Host, Request.PathBase, "/email-recovery/");

    [HttpPost("search")]
    [SwaggerOperation(Summary = "分页查询通行证", Description = "使用维护者网页会话和 X-Hutao-CSRF。Page 从 1 开始。可组合 UserId、Email、Maintainer、Developer、GachaActive 和 CdnActive。")]
    public async Task<IActionResult> SearchAsync(UserSearch search, CancellationToken cancellationToken)
    {
        return Ok(await accounts.SearchAsync(search, cancellationToken).ConfigureAwait(false));
    }

    [HttpGet("{userId:int:min(1)}")]
    [SwaggerOperation(Summary = "查看通行证详情", Description = "使用维护者网页会话。返回用户身份、权益、GitHub 和 Discord 绑定、当前邮箱恢复状态和最近操作记录。")]
    public async Task<IActionResult> GetAsync(int userId, CancellationToken cancellationToken)
    {
        object? result = await accounts.GetAsync(userId, cancellationToken).ConfigureAwait(false);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPut("{userId:int:min(1)}/developer")]
    [SwaggerOperation(Summary = "设置持证开发者身份", Description = "提交 Enabled、详情中的 Revision、Reason 和 X-Hutao-CSRF。收到 409 时重新查看账号详情。")]
    public async Task<IActionResult> SetDeveloperAsync(int userId, DeveloperIdentityUpdate update, CancellationToken cancellationToken)
    {
        return Result(await accounts.SetDeveloperAsync(ActorId, userId, update, cancellationToken).ConfigureAwait(false));
    }

    [HttpPost("{userId:int:min(1)}/email-recovery")]
    [SwaggerOperation(Summary = "发起普通账号邮箱恢复", Description = "确认账号归属后提交 CurrentAddress、Address、Reason 和 X-Hutao-CSRF。已有恢复记录时提供其 Revision。用户验证新邮箱后生效。")]
    public async Task<IActionResult> StartRecoveryAsync(int userId, EmailRecoveryRequest request, CancellationToken cancellationToken)
    {
        return Result(await recovery.SendAsync(ActorId, userId, request, request.Revision, ConfirmationPage, cancellationToken).ConfigureAwait(false));
    }

    [HttpPost("{userId:int:min(1)}/email-recovery/resend")]
    [SwaggerOperation(Summary = "重新发送邮箱恢复验证", Description = "提交最新恢复 Revision 和 X-Hutao-CSRF。重新发送后，先前的验证码失效。")]
    public async Task<IActionResult> ResendAsync(int userId, EmailRecoveryRevision request, CancellationToken cancellationToken)
    {
        return Result(await recovery.SendAsync(ActorId, userId, null, request.Revision, ConfirmationPage, cancellationToken).ConfigureAwait(false));
    }

    [HttpPost("{userId:int:min(1)}/email-recovery/cancel")]
    [SwaggerOperation(Summary = "取消邮箱恢复", Description = "提交最新恢复 Revision 和 X-Hutao-CSRF。取消后用户需要新的恢复请求。")]
    public async Task<IActionResult> CancelAsync(int userId, EmailRecoveryRevision request, CancellationToken cancellationToken)
    {
        return Result(await recovery.CancelAsync(ActorId, userId, request.Revision!.Value, cancellationToken).ConfigureAwait(false));
    }

    private IActionResult Result(AccountManagementResult result)
    {
        return result switch
        {
            AccountManagementResult.Success => NoContent(),
            AccountManagementResult.NotFound => NotFound(),
            AccountManagementResult.Forbidden => StatusCode(403, new { error = "forbidden" }),
            AccountManagementResult.Conflict => Conflict(new { error = "conflict" }),
            AccountManagementResult.EmailInUse => Conflict(new { error = "emailInUse" }),
            AccountManagementResult.RateLimited => StatusCode(429, new { error = "rateLimited" }),
            AccountManagementResult.MailFailed => StatusCode(503, new { error = "recoveryMailFailed" }),
            _ => BadRequest(new { error = "invalidRequest" }),
        };
    }
}
