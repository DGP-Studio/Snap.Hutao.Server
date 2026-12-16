// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Cors;
using Snap.Hutao.Server.Controller.Filter;
using Snap.Hutao.Server.Model.DesktopAuth;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Model.GachaLog;
using Snap.Hutao.Server.Model.GachaLog.WebExport;
using Snap.Hutao.Server.Model.WebPortal;
using Snap.Hutao.Server.Service.DesktopAuth;
using Snap.Hutao.Server.Service.GachaLog;
using Snap.Hutao.Server.Service.GachaLog.WebExport;
using Snap.Hutao.Server.Service.WebPortal;
using Swashbuckle.AspNetCore.Annotations;
using System.Globalization;
using System.Threading.RateLimiting;

namespace Snap.Hutao.Server.Controller;

[ApiController]
[ApiExplorerSettings(GroupName = "DesktopAuthorization")]
[DisableCors]
[Route(DesktopProtocol.ApiPath)]
public sealed class DesktopResourcesController : ControllerBase
{
    internal const int ExportRecordLimit = 25000;
    internal const string ExportLimiterKey = "DesktopGachaExport";

    private readonly DesktopTokenService tokens;
    private readonly GachaLogService gacha;
    private readonly GachaWebExportService archive;
    private readonly WebAccountProfileService profiles;

    public DesktopResourcesController(DesktopTokenService tokens, GachaLogService gacha, GachaWebExportService archive, WebAccountProfileService profiles)
    {
        this.tokens = tokens;
        this.gacha = gacha;
        this.archive = archive;
        this.profiles = profiles;
    }

    [HttpGet("me")]
    [SwaggerOperation(Summary = "查询桌面应用授权用户", Description = "使用桌面应用访问令牌和 identity 权限。sub 是该用户在当前应用内稳定的标识。")]
    public async Task<IActionResult> GetIdentityAsync(CancellationToken cancellationToken)
    {
        var (grant, error) = await AuthorizeAsync(DesktopScope.Identity, cancellationToken).ConfigureAwait(false);
        return grant is null ? error! : Ok(new { sub = DesktopTokenService.GetSubject(grant) });
    }

    [HttpGet("profile")]
    [SwaggerOperation(
        Summary = "查询当前用户的通行证资料",
        Description = """
        使用桌面应用访问令牌和 profile 权限。
        返回 email、emailVerified、githubLinked 和 githubAccount。已绑定 GitHub 时 githubAccount.username 为 GitHub 登录名；未绑定时 githubAccount 为 null。
        """)]
    public async Task<IActionResult> GetProfileAsync(CancellationToken cancellationToken)
    {
        var (grant, error) = await AuthorizeAsync(DesktopScope.Profile, cancellationToken).ConfigureAwait(false);
        return grant is null ? error! : Ok(await profiles.ReadDesktopAsync(grant.User, cancellationToken).ConfigureAwait(false));
    }

    [HttpGet("gacha/entries")]
    [SwaggerOperation(Summary = "查询用户的祈愿备份", Description = "使用桌面应用访问令牌和 gacha.read 权限。返回已授权用户保存的 UID 和记录数。")]
    public async Task<IActionResult> GetEntriesAsync(CancellationToken cancellationToken)
    {
        var (grant, error) = await AuthorizeAsync(DesktopScope.GachaRead, cancellationToken).ConfigureAwait(false);
        return grant is null ? error! : Ok(await gacha.GetGachaEntriesForUserAsync(grant.UserId).ConfigureAwait(false));
    }

    [HttpGet("gacha/records/{uid}")]
    [SwaggerOperation(Summary = "分页读取用户祈愿记录", Description = "使用 gacha.read 权限。每页最多 1,000 条。将响应中的 NextBeforeId 作为下一次的 beforeId；为空时结束。")]
    public async Task<IActionResult> GetRecordsAsync(string uid, string? beforeId, CancellationToken cancellationToken)
    {
        var (grant, error) = await AuthorizeAsync(DesktopScope.GachaRead, cancellationToken).ConfigureAwait(false);
        if (grant is null)
        {
            return error!;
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
                return BadRequest(new { error = "invalid_request" });
            }

            cursor = id;
        }

        ExportIdentity identity = new(grant.UserId, grant.User.NormalizedUserName ?? string.Empty);
        WebGachaRecordPage? page = await archive.GetRecordsAsync(identity, uid, cursor, cancellationToken).ConfigureAwait(false);
        return page is null ? NotFound() : Ok(page);
    }

    [HttpPost("gacha/records")]
    [RequestSizeLimit(2 * 1024 * 1024)]
    [SwaggerOperation(Summary = "上传用户祈愿记录", Description = "使用 gacha.upload 权限并满足祈愿云权益。每次提交一个 Uid 和 1 至 5,000 条 Items；Id 推荐使用十进制字符串。")]
    public async Task<IActionResult> UploadAsync([FromBody] UidAndItems request, CancellationToken cancellationToken)
    {
        var (grant, error) = await AuthorizeAsync(DesktopScope.GachaUpload, cancellationToken).ConfigureAwait(false);
        if (grant is null)
        {
            return error!;
        }

        if (!ValidateGachaLogPermission.CanUpload(grant.User))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = "gacha_upload_unavailable" });
        }

        if (!GachaWebExportService.IsValidUid(request.Uid) || request.Items is not { Count: >= 1 and <= 5000 }
            || request.Items.Any(item => item is null || item.Time == default
                || !GachaWebExportService.CanExportRecord(item.Id, item.ItemId, item.GachaType, item.QueryType)))
        {
            return BadRequest(new { error = "invalid_records" });
        }

        GachaLogSaveResult result = await gacha.SaveDesktopGachaItemsAsync(grant.UserId, request, cancellationToken).ConfigureAwait(false);
        return result.Kind switch
        {
            GachaLogSaveResultKind.Ok => Ok(new { saveCount = result.SaveCount }),
            GachaLogSaveResultKind.UidPerUserLimitExceeded => Conflict(new { error = "uid_limit" }),
            GachaLogSaveResultKind.InvalidGachaItemDetected => BadRequest(new { error = "invalid_records" }),
            _ => StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "unavailable" }),
        };
    }

    [HttpGet("gacha/upload-status")]
    [SwaggerOperation(Summary = "查询祈愿上传资格", Description = "使用 gacha.upload 权限。canUpload 表示当前账号是否具备上传权益，上传时会重新检查。")]
    public async Task<IActionResult> GetUploadStatusAsync(CancellationToken cancellationToken)
    {
        var (grant, error) = await AuthorizeAsync(DesktopScope.GachaUpload, cancellationToken).ConfigureAwait(false);
        return grant is null ? error! : Ok(new { canUpload = ValidateGachaLogPermission.CanUpload(grant.User) });
    }

    [HttpPost("gacha/export")]
    [RequestSizeLimit(8192)]
    [SwaggerOperation(Summary = "下载祈愿备份", Description = "使用 gacha.read 权限，提交 Uids（1 至 100 个当前账号的 UID）。返回完整 UIGF v4.1 JSON 文件。权益到期后仍可导出。每次最多 25,000 条，超过时返回 413，请分页读取；繁忙时按 Retry-After 重试。")]
    public async Task<IActionResult> ExportAsync(
        [FromBody] DownloadExportRequest request,
        [FromKeyedServices(ExportLimiterKey)] ConcurrencyLimiter limiter,
        CancellationToken cancellationToken)
    {
        var (grant, error) = await AuthorizeAsync(DesktopScope.GachaRead, cancellationToken).ConfigureAwait(false);
        if (grant is null)
        {
            return error!;
        }

        RateLimitLease lease = limiter.AttemptAcquire();
        if (!lease.IsAcquired)
        {
            lease.Dispose();
            Response.Headers.RetryAfter = "5";
            return StatusCode(StatusCodes.Status429TooManyRequests, new { error = "slow_down" });
        }

        // Keep the permit while the response still holds the serialized archive.
        Response.RegisterForDispose(lease);
        try
        {
            ExportIdentity identity = new(grant.UserId, grant.User.NormalizedUserName ?? string.Empty);
            UigfExport result = await archive.ExportAsync(identity, request.Uids, cancellationToken, ExportRecordLimit).ConfigureAwait(false);
            return File(JsonSerializer.SerializeToUtf8Bytes(result), "application/json", $"SnapHutao-UIGF-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}.json");
        }
        catch (WebExportException exception)
        {
            string code = exception.StatusCode switch
            {
                403 => "export_ownership",
                413 => "export_too_large",
                422 => "invalid_records",
                _ => "invalid_request",
            };
            return StatusCode(exception.StatusCode, new { error = code });
        }
    }

    [HttpDelete("gacha/records/{uid}")]
    [SwaggerOperation(Summary = "删除指定 UID 的整份云备份", Description = "需要 gacha.delete 权限及有效的祈愿云权益。永久删除当前账号该 UID 的所有来源记录。成功或没有记录均返回 204。")]
    public async Task<IActionResult> DeleteAsync(string uid, CancellationToken cancellationToken)
    {
        var (grant, error) = await AuthorizeAsync(DesktopScope.GachaDelete, cancellationToken).ConfigureAwait(false);
        if (grant is null)
        {
            return error!;
        }

        if (!ValidateGachaLogPermission.CanUpload(grant.User))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = "gacha_delete_unavailable" });
        }

        if (!GachaWebExportService.IsValidUid(uid))
        {
            return BadRequest(new { error = "invalid_request" });
        }

        await gacha.DeleteGachaItemsAsync(grant.UserId, uid, clearStatisticsExclusion: false).ConfigureAwait(false);
        return NoContent();
    }

    internal static void ConfigureExportLimits(IServiceCollection services)
    {
        services.AddKeyedSingleton<ConcurrencyLimiter>(ExportLimiterKey, (_, _) =>
            new ConcurrencyLimiter(new() { PermitLimit = 2, QueueLimit = 0 }));
    }

    private async Task<(DesktopGrant? Grant, IActionResult? Error)> AuthorizeAsync(DesktopScope scope, CancellationToken cancellationToken)
    {
        DesktopGrant? grant = await tokens.AuthenticateAsync(Request.Headers.Authorization, cancellationToken).ConfigureAwait(false);
        if (grant is null)
        {
            Response.Headers.WWWAuthenticate = "Bearer error=\"invalid_token\"";
            return (null, Unauthorized(new { error = "invalid_token" }));
        }

        if (!grant.Scopes.HasFlag(scope))
        {
            Response.Headers.WWWAuthenticate = "Bearer error=\"insufficient_scope\", scope=\"" + DesktopProtocol.FormatScope(scope) + "\"";
            return (null, StatusCode(StatusCodes.Status403Forbidden, new { error = "insufficient_scope" }));
        }

        return (grant, null);
    }
}
