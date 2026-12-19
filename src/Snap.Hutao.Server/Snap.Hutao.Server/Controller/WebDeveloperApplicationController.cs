// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Cors;
using Snap.Hutao.Server.Controller.Filter;
using Snap.Hutao.Server.Model.DesktopAuth;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Service.DesktopAuth;
using Snap.Hutao.Server.Service.WebPortal;
using Swashbuckle.AspNetCore.Annotations;

namespace Snap.Hutao.Server.Controller;

[ApiController]
[ApiExplorerSettings(IgnoreApi = true)]
[DisableCors]
[Authorize(AuthenticationSchemes = WebPortalAuthentication.Scheme)]
[TypeFilter(typeof(ClientUserAgentAntiforgeryFilter))]
[Route("api/web/account/developer-applications")]
public sealed class WebDeveloperApplicationController : ControllerBase
{
    private readonly DesktopApplicationService applications;

    public WebDeveloperApplicationController(DesktopApplicationService applications)
    {
        this.applications = applications;
    }

    [HttpGet]
    [SwaggerOperation(Summary = "查询当前开发者的应用和申请", Description = "使用有开发者许可的网页会话，查看审核状态、拒绝原因和已获批的 Client ID。")]
    public async Task<IActionResult> ListAsync(CancellationToken cancellationToken)
    {
        HutaoUser user = WebPortalAuthentication.CurrentUser(HttpContext);
        return user.IsLicensedDeveloper
            ? Ok(await applications.ListRequestsAsync(user.Id, cancellationToken).ConfigureAwait(false))
            : Forbid(WebPortalAuthentication.Scheme);
    }

    [HttpPost]
    [RequestSizeLimit(8192)]
    [SwaggerOperation(Summary = "提交桌面应用审核", Description = """
        提供网页表单令牌、SubmissionId 和 Application，包括 Name、Publisher、ProjectUrl、RedirectUri 和 Scope。回调支持 HTTP 环回或应用自定义协议。HTTP 环回登记会省略端口。
        同一提交失败重试时复用 SubmissionId。每个账号最多同时保留五份待审申请，达到上限时返回 409。审批通过后在开发者平台查看 Client ID。
        """)]
    public async Task<IActionResult> SubmitAsync(SubmitDesktopApplication request, CancellationToken cancellationToken)
    {
        int userId = WebPortalAuthentication.CurrentUser(HttpContext).Id;
        var (status, id, error) = await applications.SubmitAsync(userId, request, cancellationToken).ConfigureAwait(false);
        if (error is not null)
        {
            return StatusCode(status, new { error });
        }

        return id.HasValue ? StatusCode(status, new { id }) : StatusCode(status);
    }

    [HttpPost("{clientId:guid}/scope-requests")]
    [RequestSizeLimit(4096)]
    [SwaggerOperation(Summary = "申请增加桌面应用权限", Description = "提供原 Client ID、SubmissionId、仅包含新增权限的 Scope 和网页表单令牌。重试使用原 SubmissionId。批准后用户需重新授权。")]
    public async Task<IActionResult> SubmitScopeChangeAsync(Guid clientId, SubmitDesktopScopeChange request, CancellationToken cancellationToken)
    {
        int userId = WebPortalAuthentication.CurrentUser(HttpContext).Id;
        var (status, id, error) = await applications.SubmitScopeChangeAsync(userId, clientId, request, cancellationToken).ConfigureAwait(false);
        return error is not null ? StatusCode(status, new { error }) : id.HasValue ? StatusCode(status, new { id }) : StatusCode(status);
    }

    [HttpPost("{clientId:guid}/disable")]
    [SwaggerOperation(Summary = "停用自己拥有的桌面应用", Description = "提供 Client ID 和网页表单令牌。需要开发者许可，停用后拒绝后续换码、续期和访问。")]
    public async Task<IActionResult> DisableAsync(Guid clientId, CancellationToken cancellationToken)
    {
        int userId = WebPortalAuthentication.CurrentUser(HttpContext).Id;
        return StatusCode(await applications.DisableOwnedAsync(userId, clientId, cancellationToken).ConfigureAwait(false));
    }
}
