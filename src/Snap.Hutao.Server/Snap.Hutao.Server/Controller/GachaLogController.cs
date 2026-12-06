// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Controller.Filter;
using Snap.Hutao.Server.Model.Entity.GachaLog;
using Snap.Hutao.Server.Model.GachaLog;
using Snap.Hutao.Server.Model.Metadata;
using Snap.Hutao.Server.Model.Response;
using Snap.Hutao.Server.Service.GachaLog;
using Swashbuckle.AspNetCore.Annotations;

namespace Snap.Hutao.Server.Controller;

[ApiController]
[ValidateClientUserAgent]
[Route("[controller]")]
[ApiExplorerSettings(GroupName = "GachaLog")]
public class GachaLogController : ControllerBase
{
    private readonly GachaLogService gachaLogService;

    public GachaLogController(GachaLogService gachaLogService)
    {
        this.gachaLogService = gachaLogService;
    }

    [HttpGet("Statistics/CurrentEventStatistics")]
    public IActionResult CurrentEventStatistics()
    {
        return GetGachaLogStatistics<GachaEventStatistics>(GachaStatistics.GachaEventStatistics);
    }

    [Authorize]
    [ServiceFilter(typeof(ValidateGachaLogPermission))]
    [HttpGet("Statistics/Distribution/AvatarEvent")]
    public IActionResult AvatarEventDistribution()
    {
        return GetGachaLogStatistics<GachaDistribution>(GachaStatistics.AvaterEventGachaDistribution);
    }

    [Authorize]
    [ServiceFilter(typeof(ValidateGachaLogPermission))]
    [HttpGet("Statistics/Distribution/WeaponEvent")]
    public IActionResult WeaponEventDistribution()
    {
        return GetGachaLogStatistics<GachaDistribution>(GachaStatistics.WeaponEventGachaDistribution);
    }

    [Authorize]
    [ServiceFilter(typeof(ValidateGachaLogPermission))]
    [HttpGet("Statistics/Distribution/Chronicled")]
    public IActionResult ChronicledDistribution()
    {
        return GetGachaLogStatistics<GachaDistribution>(GachaStatistics.ChronicledGachaDistribution);
    }

    [Authorize]
    [ServiceFilter(typeof(ValidateGachaLogPermission))]
    [HttpGet("Statistics/Distribution/Standard")]
    public IActionResult StandardDistribution()
    {
        return GetGachaLogStatistics<GachaDistribution>(GachaStatistics.StandardGachaDistribution);
    }

    [Authorize]
    [HttpGet("Entries")]
    [SwaggerOperation(Summary = "列出当前账号的祈愿备份", Description = "使用胡桃通行证 Bearer 凭证。返回当前账号仍保存祈愿记录的 UID 和条数，支持祈愿云服务已到期的账号。")]
    public async Task<IActionResult> GetGachaEntriesAsync()
    {
        if (!this.TryGetUserId(out int userId))
        {
            return Model.Response.Response.Fail(ReturnCode.LoginFail, "请先登录或注册胡桃通行证", ServerKeys.ServerPassportLoginRequired);
        }

        List<GachaEntry> entries = await gachaLogService.GetGachaEntriesForUserAsync(userId).ConfigureAwait(false);
        return Response<List<GachaEntry>>.Success("获取 Entry 成功", entries);
    }

    [Authorize]
    [ServiceFilter(typeof(ValidateGachaLogPermission))]
    [HttpGet("EndIds")]
    public async Task<IActionResult> GetEndIdsAsync([FromQuery(Name = "Uid")] string uid)
    {
        EndIds endIds = await gachaLogService.GetNewestEndIdsAsync(this.GetUserId(), uid).ConfigureAwait(false);
        return Response<EndIds>.Success("获取最新的 EndIds 成功", endIds);
    }

    [Authorize]
    [HttpPost("Retrieve")]
    [SwaggerOperation(Summary = "读取当前账号指定 UID 的祈愿备份", Description = """
        使用胡桃通行证 Bearer 凭证。Uid 为原神 UID，EndIds 指定各查询卡池的记录 ID 上限，0 表示读取该池的全部记录。
        仅查询当前账号的记录。祈愿云服务到期后仍可读取保留的备份。
        """)]
    public async Task<IActionResult> RetrieveAsync([FromBody] UidAndEndIds uidAndEndIds)
    {
        if (!this.TryGetUserId(out int userId))
        {
            return Model.Response.Response.Fail(ReturnCode.LoginFail, "请先登录或注册胡桃通行证", ServerKeys.ServerPassportLoginRequired);
        }

        List<SimpleGachaItem> gachaItems = await gachaLogService.GetGachaItemsEarlyThanEndIdsAsync(userId, uidAndEndIds).ConfigureAwait(false);
        return Response<List<SimpleGachaItem>>.Success(userId.ToString(), gachaItems);
    }

    [Authorize]
    [ServiceFilter(typeof(ValidateGachaLogPermission))]
    [HttpGet("LimitedRetrieve")]
    public async Task<IActionResult> LimitedRetrieveAsync([FromQuery(Name = "uid")] string uid, [FromQuery(Name = "configType")] int configType, [FromQuery(Name = "endId")] long endId = long.MaxValue, [FromQuery(Name = "count")] int count = 20)
    {
        int userId = this.GetUserId();
        List<SimpleGachaItem> gachaItems = await gachaLogService.GetLimitedGachaItemsEarlyThanEndIdsAsync(userId, uid, (GachaConfigType)configType, endId, count).ConfigureAwait(false);
        return Response<List<SimpleGachaItem>>.Success(userId.ToString(), gachaItems);
    }

    [Authorize]
    [ServiceFilter(typeof(ValidateGachaLogPermission))]
    [HttpPost("Upload")]
    public async Task<IActionResult> UploadAsync([FromBody] UidAndItems uidAndItems)
    {
        int userId = this.GetUserId();
        GachaLogSaveResult result = await gachaLogService.SaveGachaItemsAsync(userId, uidAndItems).ConfigureAwait(false);

        return result.Kind switch
        {
            GachaLogSaveResultKind.Ok => Response<GachaLogSaveResult>.Success($"上传了 {uidAndItems.Uid} 的 {uidAndItems.Items.Count} 条数据，存储了 {result.SaveCount} 条数据", ServerKeys.ServerGachaLogServiceUploadEntrySucceed, result),
            GachaLogSaveResultKind.UidPerUserLimitExceeded => Model.Response.Response.Fail(ReturnCode.TooManyGachaLogUids, "单个胡桃通行证最多保存 5 个 Uid 的祈愿记录", ServerKeys.ServerGachaLogServiceInsufficientRecordSlot),
            GachaLogSaveResultKind.InvalidGachaItemDetected => Model.Response.Response.Fail(ReturnCode.InvalidGachaLogItems, "无效的数据，无法保存至云端", ServerKeys.ServerGachaLogServiceInvalidGachaLogData),
            GachaLogSaveResultKind.DatebaseOperationFailed => Model.Response.Response.Fail(ReturnCode.GachaLogDbException, "数据异常，无法保存至云端", ServerKeys.ServerGachaLogServiceServerDatabaseError),
            _ => throw new InvalidOperationException(),
        };
    }

    [Authorize]
    [ServiceFilter(typeof(ValidateGachaLogPermission))]
    [HttpGet("Delete")]
    public async Task<IActionResult> DeleteAsync([FromQuery(Name = "Uid")] string uid)
    {
        int count = await gachaLogService.DeleteGachaItemsAsync(this.GetUserId(), uid).ConfigureAwait(false);
        return Response<int>.Success($"删除了 {count} 条记录", ServerKeys.ServerGachaLogServiceDeleteEntrySucceed, count);
    }

    private IActionResult GetGachaLogStatistics<T>(string name)
        where T : class
    {
        T? data = gachaLogService.GetGachaLogStatistics<T>(name);
        return Response<T>.Success("获取祈愿统计数据成功", data!);
    }
}
