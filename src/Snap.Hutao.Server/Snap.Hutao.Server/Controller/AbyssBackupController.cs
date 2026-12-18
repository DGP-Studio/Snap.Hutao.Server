// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Controller.Filter;
using Snap.Hutao.Server.Model.AbyssBackup;
using Snap.Hutao.Server.Model.Response;
using Snap.Hutao.Server.Service.AbyssBackup;
using Swashbuckle.AspNetCore.Annotations;

namespace Snap.Hutao.Server.Controller;

[ApiController]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
[ValidateClientUserAgent]
[TypeFilter(typeof(AbyssBackupFilter), Order = -3000)]
[Route("AbyssBackup")]
[ApiExplorerSettings(GroupName = "AbyssBackup")]
public sealed class AbyssBackupController : ControllerBase
{
    private readonly AbyssBackupService service;

    public AbyssBackupController(AbyssBackupService service)
    {
        this.service = service;
    }

    [HttpGet("Entries")]
    [ProducesResponseType<Response<AbyssEntries>>(StatusCodes.Status200OK)]
    [SwaggerOperation(Summary = "列出深渊备份档案", Description = "使用胡桃通行证 Bearer 凭证，返回当前账号的 UID、各玩法期数、版本和剩余名额。新增前保存 CreateRevision，首次删除前该字段可为空。权益到期后仍可查询。")]
    public async Task<IActionResult> EntriesAsync(CancellationToken token)
    {
        return Response<AbyssEntries>.Success("获取档案成功", await service.EntriesAsync(this.GetUserId(), token).ConfigureAwait(false));
    }

    [HttpGet("Manifest")]
    [ProducesResponseType<Response<AbyssManifest>>(StatusCodes.Status200OK)]
    [SwaggerOperation(Summary = "获取指定 UID 的分期清单", Description = "Uid 为原神 UID。返回每期的玩法、期号、内容摘要、版本及更新时间。删除整个玩法或 UID 时使用对应级别的版本。")]
    public async Task<IActionResult> ManifestAsync([FromQuery] string uid, CancellationToken token)
    {
        return Response<AbyssManifest>.Success("获取清单成功", await service.ManifestAsync(this.GetUserId(), uid, token).ConfigureAwait(false));
    }

    [HttpPost("Upload")]
    [ProducesResponseType<Response<AbyssUploadResponse>>(StatusCodes.Status200OK)]
    [RequestSizeLimit(4 * 1024 * 1024)]
    [ServiceFilter(typeof(ValidateGachaLogPermission))]
    [SwaggerOperation(Summary = "上传深渊记录", Description = """
        每次提交一个 Uid 和 1 至 20 条 Items，每期 Payload 最多 1 MiB。Kind 1、2、3 分别对应深境螺旋、幻想真境剧诗、幽境危战。
        ScheduleId 必须和 Payload 中的期号一致。新增时在请求顶层提交 Entries 的 CreateRevision，不传单期 ExpectedRevision。更新时提交上次同步的 ExpectedRevision。
        网络重试必须使用原请求。遇到 CreateRevisionChanged 时停止自动重试，刷新档案并请用户重新选择要备份的期次。
        逐项检查 Status。版本冲突时先比较云端记录，经用户确认后用当前版本和 ConfirmOverwrite=true 重试。上传需要祈愿云权益或开发者身份。
        """)]
    public async Task<IActionResult> UploadAsync([FromBody] AbyssUpload request, CancellationToken token)
    {
        return Response<AbyssUploadResponse>.Success("备份请求处理完成", await service.UploadAsync(this.GetUserId(), request, token).ConfigureAwait(false));
    }

    [HttpPost("Retrieve")]
    [ProducesResponseType<Response<List<AbyssRetrievedItem>>>(StatusCodes.Status200OK)]
    [RequestSizeLimit(16384)]
    [SwaggerOperation(Summary = "下载深渊记录", Description = "提交 Uid 和 1 至 20 个包含 Kind、ScheduleId 的 Items。按请求顺序返回完整 Payload 及版本。任一期不存在时请重新获取清单。权益到期后仍可下载。")]
    public async Task<IActionResult> RetrieveAsync([FromBody] AbyssRetrieve request, CancellationToken token)
    {
        return Response<List<AbyssRetrievedItem>>.Success("获取记录成功", await service.RetrieveAsync(this.GetUserId(), request, token).ConfigureAwait(false));
    }

    [HttpPost("Delete")]
    [ProducesResponseType<Response<int>>(StatusCodes.Status200OK)]
    [RequestSizeLimit(2048)]
    [ServiceFilter(typeof(ValidateGachaLogPermission))]
    [SwaggerOperation(Summary = "删除深渊备份", Description = """
        提交 Uid、Scope 和对应的 ExpectedRevision。Schedule 还需 Kind 和 ScheduleId，Kind 还需 Kind，Archive 仅删除该 UID 的全部深渊备份并释放名额。
        需要祈愿云权益或开发者身份。操作不可撤销，版本过期时请刷新清单并再次确认。删除成功后账号的 CreateRevision 更新。
        """)]
    public async Task<IActionResult> DeleteAsync([FromBody] AbyssDelete request, CancellationToken token)
    {
        return Response<int>.Success("删除成功", await service.DeleteAsync(this.GetUserId(), request, token).ConfigureAwait(false));
    }
}
