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
using Swashbuckle.AspNetCore.Annotations;
using System.Globalization;

namespace Snap.Hutao.Server.Controller;

[ApiController]
[ApiExplorerSettings(GroupName = "DesktopAuthorization")]
[DisableCors]
[Route(DesktopProtocol.ApiPath)]
public sealed class DesktopResourcesController : ControllerBase
{
    private readonly DesktopTokenService tokens;
    private readonly GachaLogService gacha;
    private readonly GachaWebExportService archive;

    public DesktopResourcesController(DesktopTokenService tokens, GachaLogService gacha, GachaWebExportService archive)
    {
        this.tokens = tokens;
        this.gacha = gacha;
        this.archive = archive;
    }

    [HttpGet("me")]
    [SwaggerOperation(Summary = "查询桌面应用授权用户", Description = "使用桌面应用访问令牌和 identity 权限。sub 是该用户在当前应用内稳定的标识。")]
    public async Task<IActionResult> GetIdentityAsync(CancellationToken cancellationToken)
    {
        var (grant, error) = await AuthorizeAsync(DesktopScope.Identity, cancellationToken).ConfigureAwait(false);
        return grant is null ? error! : Ok(new { sub = DesktopTokenService.GetSubject(grant) });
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
            || request.Items.Any(item => item is null || item.Id <= 0 || item.ItemId <= 0
                || !Enum.IsDefined(item.GachaType) || !Enum.IsDefined(item.QueryType) || item.Time == default))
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
