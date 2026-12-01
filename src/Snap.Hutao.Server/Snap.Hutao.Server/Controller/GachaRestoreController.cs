// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Model.GachaLog.WebExport;
using Snap.Hutao.Server.Model.Response;
using Snap.Hutao.Server.Service.GachaLog;
using Snap.Hutao.Server.Service.GachaLog.WebExport;
using Swashbuckle.AspNetCore.Annotations;

namespace Snap.Hutao.Server.Controller;

[ApiController]
[Authorize]
[Route("GachaLog/Restore")]
[ApiExplorerSettings(GroupName = "GachaLog")]
[RequestSizeLimit(16384)]
public sealed class GachaRestoreController : ControllerBase
{
    private readonly AppDbContext context;
    private readonly GachaBackupService backups;

    public GachaRestoreController(AppDbContext context, GachaBackupService backups)
    {
        this.context = context;
        this.backups = backups;
    }

    [HttpGet("Entries")]
    [SwaggerOperation(Summary = "列出可恢复的原神祈愿备份", Description = """
        使用胡桃通行证 Bearer access token。返回当前账号仍保存祈愿记录的 UID 和条数。
        祈愿云服务到期不影响读取仍保留的备份。
        """)]
    public async Task<IActionResult> EntriesAsync(CancellationToken cancellationToken)
    {
        HutaoUser? user = await this.GetUserAsync(context.Users).ConfigureAwait(false);
        if (user is null)
        {
            return LoginRequired();
        }

        List<ExportEntrySummary> entries = await backups.GetEntriesAsync(user.Id, user.NormalizedUserName, cancellationToken).ConfigureAwait(false);
        return Response<object>.Success("获取 UID 成功", entries);
    }

    [HttpPost("Download")]
    [SwaggerOperation(Summary = "下载所选 UID 的完整祈愿备份", Description = """
        使用胡桃通行证 Bearer access token。Uids 为 1 到 100 个当前账号下仍有备份的原神 UID 字符串。
        成功时返回一个 UIGF v4.1 JSON 附件。任一 UID 无备份或不属于此账号时，整个下载失败。
        """)]
    public async Task<IActionResult> DownloadAsync([FromBody] DownloadExportRequest request, CancellationToken cancellationToken)
    {
        HutaoUser? user = await this.GetUserAsync(context.Users).ConfigureAwait(false);
        if (user is null)
        {
            return LoginRequired();
        }

        try
        {
            UigfExport export = await backups.ExportAsync(user.Id, user.NormalizedUserName, request.Uids, cancellationToken).ConfigureAwait(false);
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(export);
            return File(bytes, "application/json", $"SnapHutao-UIGF-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}.json");
        }
        catch (WebExportException exception)
        {
            return StatusCode(exception.StatusCode, new Response(exception.Code, exception.Message));
        }
    }

    private IActionResult LoginRequired()
    {
        return Unauthorized(Model.Response.Response.FailResponse(ReturnCode.LoginFail, "请重新登录胡桃通行证", ServerKeys.ServerPassportLoginRequired));
    }
}
