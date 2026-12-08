// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Cors;
using Snap.Hutao.Server.Controller.Filter;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Model.GachaLog.WebExport;
using Snap.Hutao.Server.Model.Redeem;
using Snap.Hutao.Server.Model.Response;
using Snap.Hutao.Server.Model.WebPortal;
using Snap.Hutao.Server.Option;
using Snap.Hutao.Server.Service.GachaLog.WebExport;
using Snap.Hutao.Server.Service.Licensing;
using Snap.Hutao.Server.Service.Redeem;
using Snap.Hutao.Server.Service.WebPortal;
using Swashbuckle.AspNetCore.Annotations;
using System.Globalization;

namespace Snap.Hutao.Server.Controller;

[ApiController]
[ApiExplorerSettings(IgnoreApi = true)]
[DisableCors]
[Authorize(AuthenticationSchemes = WebPortalAuthentication.Scheme)]
[TypeFilter(typeof(ClientUserAgentAntiforgeryFilter))]
[Route("api/web/account")]
public sealed class WebPortalAccountController : ControllerBase
{
    private readonly AppOptions options;
    private readonly RedeemService redeem;
    private readonly GachaWebExportService export;
    private readonly AccessionService accession;

    public WebPortalAccountController(AppOptions options, RedeemService redeem, GachaWebExportService export, AccessionService accession)
    {
        this.options = options;
        this.redeem = redeem;
        this.export = export;
        this.accession = accession;
    }

    [HttpPost("redeem")]
    [RequestSizeLimit(4096)]
    [SwaggerOperation(Summary = "为当前网页账号兑换", Description = "提交 Code 和网页表单令牌。成功返回服务种类、天数及到期时间。")]
    public async Task<IActionResult> RedeemAsync([FromBody] WebRedeemRequest request)
    {
        int userId = WebPortalAuthentication.CurrentUser(HttpContext).Id;
        RedeemUseResponse result = await redeem.UseRedeemCodeAsync(userId, request.Code.Trim()).ConfigureAwait(false);

        return result.Status == RedeemStatus.Ok
            ? Ok(new { type = (int)result.Type, days = result.Value, expiresAt = result.ExpireTime })
            : BadRequest(new { error = "redeem" + result.Status });
    }

    [HttpGet("gacha-export")]
    [SwaggerOperation(Summary = "查询当前账号可导出的原神 UID", Description = "使用网页会话 Cookie，获取 UID 和记录数。网页导出关闭时返回 503。")]
    public async Task<IActionResult> GetExportEntriesAsync(CancellationToken cancellationToken)
    {
        if (!options.GachaWebExport.Enabled)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "exportDisabled" });
        }

        return Ok(await export.GetEntriesAsync(GetExportIdentity(), cancellationToken).ConfigureAwait(false));
    }

    [HttpGet("gacha-records/{uid}")]
    [SwaggerOperation(Summary = "分页查看当前账号的祈愿记录", Description = """
        使用网页会话 Cookie，指定要查看的原神 UID。每页最多 1,000 条，按记录 ID 降序返回。
        从第二页起将上次返回的 NextBeforeId 作为 beforeId；该值为空时已到最后一页。
        """)]
    public async Task<IActionResult> GetGachaRecordsAsync([FromRoute] string uid, [FromQuery] string? beforeId, CancellationToken cancellationToken)
    {
        if (!options.GachaWebExport.Enabled)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "exportDisabled" });
        }

        if (!GachaWebExportService.IsValidUid(uid))
        {
            return NotFound();
        }

        long? cursor = null;
        if (beforeId is not null)
        {
            if (!long.TryParse(beforeId, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long id)
                || id.ToString(CultureInfo.InvariantCulture) != beforeId)
            {
                return BadRequest(new { error = "invalidRequest" });
            }

            cursor = id;
        }

        WebGachaRecordPage? page = await export.GetRecordsAsync(GetExportIdentity(), uid, cursor, cancellationToken, includeCapturingRadiance: true).ConfigureAwait(false);
        return page is null ? NotFound() : Ok(page);
    }

    [HttpPost("gacha-export")]
    [RequestSizeLimit(8192)]
    [SwaggerOperation(Summary = "下载当前账号的 UIGF 文件", Description = "提供网页表单令牌及 Uids，最多包含 100 个归属当前账号的 UID。下载完整 UIGF v4.1 JSON。")]
    public async Task<IActionResult> DownloadAsync([FromBody] DownloadExportRequest request, CancellationToken cancellationToken)
    {
        if (!options.GachaWebExport.Enabled)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "exportDisabled" });
        }

        try
        {
            UigfExport result = await export.ExportAsync(GetExportIdentity(), request.Uids, cancellationToken).ConfigureAwait(false);
            byte[] json = JsonSerializer.SerializeToUtf8Bytes(result, new JsonSerializerOptions { WriteIndented = true });
            return File(json, "application/json", $"SnapHutao-UIGF-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}.json");
        }
        catch (WebExportException exception)
        {
            string error = exception.Code switch
            {
                ReturnCode.InvalidQueryString => "exportOwnership",
                ReturnCode.InvalidGachaLogItems => "exportInvalidData",
                _ => "invalidRequest",
            };
            return StatusCode(exception.StatusCode, new { error });
        }
    }

    [HttpGet("developer-license")]
    [SwaggerOperation(Summary = "查询当前账号的开发者许可", Description = "使用网页会话查询许可、最新申请的处理结果和可预填的 GitHub 用户名。")]
    public async Task<IActionResult> GetLicenseAsync(CancellationToken cancellationToken)
    {
        HutaoUser user = WebPortalAuthentication.CurrentUser(HttpContext);
        return Ok(await accession.ReadAsync(user, cancellationToken).ConfigureAwait(false));
    }

    [HttpPost("developer-license")]
    [RequestSizeLimit(16384)]
    [SwaggerOperation(Summary = "为当前胡桃通行证申请开发者许可", Description = """
        提供 ApplicantName、GithubUsername、ProjectUrl、ProjectRole 和网页表单令牌。
        OpenSourceLicense、NoGameCheating、ResourceCopyright 均须确认。
        待审核期间请在开发者平台查看状态。
        """)]
    public async Task<IActionResult> ApplyForLicenseAsync([FromBody] WebLicenseRequest request, CancellationToken cancellationToken)
    {
        if (!request.OpenSourceLicense || !request.NoGameCheating || !request.ResourceCopyright)
        {
            return BadRequest(new { error = "licenseDeclarationsRequired" });
        }

        string url = request.ProjectUrl.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? project)
            || (project.Scheme != Uri.UriSchemeHttps && project.Scheme != Uri.UriSchemeHttp)
            || project.UserInfo.Length != 0 || string.IsNullOrEmpty(project.Host))
        {
            return BadRequest(new { error = "invalidProjectUrl" });
        }

        int userId = WebPortalAuthentication.CurrentUser(HttpContext).Id;
        return await accession.SubmitAsync(userId, request, url, cancellationToken).ConfigureAwait(false) switch
        {
            ApplicationProcessResult.Success => NoContent(),
            ApplicationProcessResult.AlreadyLicensed => Conflict(new { error = "alreadyLicensed" }),
            ApplicationProcessResult.Pending => Conflict(new { error = "licensePending" }),
            _ => Unauthorized(),
        };
    }

    private ExportIdentity GetExportIdentity()
    {
        HutaoUser user = WebPortalAuthentication.CurrentUser(HttpContext);
        return new(user.Id, user.NormalizedUserName!);
    }
}
