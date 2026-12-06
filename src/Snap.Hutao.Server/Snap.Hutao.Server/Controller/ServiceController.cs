// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Controller.Filter;
using Snap.Hutao.Server.Job;
using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Model.Redeem;
using Snap.Hutao.Server.Model.Response;
using Snap.Hutao.Server.Model.Upload;
using Snap.Hutao.Server.Service.Announcement;
using Snap.Hutao.Server.Service.Expire;
using Snap.Hutao.Server.Service.Redeem;
using Swashbuckle.AspNetCore.Annotations;

namespace Snap.Hutao.Server.Controller;

[Authorize]
[ApiController]
[Route("[controller]")]
[ServiceFilter(typeof(ValidateMaintainPermission))]
[ApiExplorerSettings(GroupName = "Services")]
public class ServiceController : ControllerBase
{
    private readonly GachaLogExpireService gachaLogExpireService;
    private readonly CdnExpireService cdnExpireService;
    private readonly RedeemService redeemService;
    private readonly AnnouncementService announcementService;
    private readonly AppDbContext appDbContext;
    private readonly IServiceProvider serviceProvider;

    public ServiceController(IServiceProvider serviceProvider)
    {
        gachaLogExpireService = serviceProvider.GetRequiredService<GachaLogExpireService>();
        cdnExpireService = serviceProvider.GetRequiredService<CdnExpireService>();
        redeemService = serviceProvider.GetRequiredService<RedeemService>();
        announcementService = serviceProvider.GetRequiredService<AnnouncementService>();
        appDbContext = serviceProvider.GetRequiredService<AppDbContext>();
        this.serviceProvider = serviceProvider;
    }

    [HttpGet("Statistics/Run")]
    public async Task<IActionResult> RunStatisticsAsync()
    {
        LegacyStatisticsRefreshJob job = serviceProvider.GetRequiredService<LegacyStatisticsRefreshJob>();
        await job.Execute(default!, CancellationToken.None).ConfigureAwait(false);
        return Model.Response.Response.Success("操作成功");
    }

    [HttpGet("GachaLog/Compensation")]
    [ValidateClientUserAgent]
    [SwaggerOperation(Summary = "为所有祈愿云用户补偿服务时长", Description = "查询参数 days 为补偿天数。需携带有维护权限的 Bearer 凭证。启用 UA 校验时，请发送已获准的客户端 User-Agent。")]
    public async Task<IActionResult> GachaLogCompensationAsync([FromQuery] int days)
    {
        DateTimeOffset target = await gachaLogExpireService.ExtendTermForAllUsersAsync(days).ConfigureAwait(false);
        return Model.Response.Response.Success($"操作成功，增加了 {days} 天时长，到期时间: {target}");
    }

    [HttpGet("GachaLog/Designation")]
    [ValidateClientUserAgent]
    [SwaggerOperation(Summary = "为指定账号增加祈愿云服务时长", Description = "查询参数 userName 为胡桃通行证，days 为增加的天数。需携带有维护权限的 Bearer 凭证。启用 UA 校验时，请发送已获准的客户端 User-Agent。")]
    public async Task<IActionResult> GachaLogDesignationAsync([FromQuery] string userName, [FromQuery] int days)
    {
        TermExtendResult result = await gachaLogExpireService.ExtendTermForUserNameAsync(userName, days).ConfigureAwait(false);
        return result.Kind switch
        {
            TermExtendResultKind.Ok => Model.Response.Response.Success($"操作成功，增加了 {days} 天时长，到期时间: {result.ExpiredAt}"),
            TermExtendResultKind.NoSuchUser => Model.Response.Response.Fail(ReturnCode.UserNameNotExists, $"用户名不存在"),
            _ => Model.Response.Response.Fail(ReturnCode.GachaLogExtendDbException, $"数据库错误"),
        };
    }

    [HttpGet("Distribution/Compensation")]
    [ValidateClientUserAgent]
    [SwaggerOperation(Summary = "为所有 CDN 用户补偿服务时长", Description = "查询参数 days 为补偿天数。需携带有维护权限的 Bearer 凭证。启用 UA 校验时，请发送已获准的客户端 User-Agent。")]
    public async Task<IActionResult> DistributionCompensationAsync([FromQuery] int days)
    {
        DateTimeOffset target = await cdnExpireService.ExtendTermForAllUsersAsync(days).ConfigureAwait(false);
        return Model.Response.Response.Success($"操作成功，增加了 {days} 天时长，到期时间: {target}");
    }

    [HttpGet("Distribution/Designation")]
    [ValidateClientUserAgent]
    [SwaggerOperation(Summary = "为指定账号增加 CDN 服务时长", Description = "查询参数 userName 为胡桃通行证，days 为增加的天数。需携带有维护权限的 Bearer 凭证。启用 UA 校验时，请发送已获准的客户端 User-Agent。")]
    public async Task<IActionResult> DistributionDesignationAsync([FromQuery] string userName, [FromQuery] int days)
    {
        TermExtendResult result = await cdnExpireService.ExtendTermForUserNameAsync(userName, days).ConfigureAwait(false);
        return result.Kind switch
        {
            TermExtendResultKind.Ok => Model.Response.Response.Success($"操作成功，增加了 {days} 天时长，到期时间: {result.ExpiredAt}"),
            TermExtendResultKind.NoSuchUser => Model.Response.Response.Fail(ReturnCode.UserNameNotExists, $"用户名不存在"),
            _ => Model.Response.Response.Fail(ReturnCode.CdnExtendDbException, $"数据库错误"),
        };
    }

    [HttpPost("Announcement/Upload")]
    public async Task<IActionResult> UploadAnnouncementAsync([FromBody] HutaoUploadAnnouncement announcement)
    {
        await announcementService.ProcessUploadAnnouncementAsync(announcement).ConfigureAwait(false);
        return Model.Response.Response.Success("上传公告成功");
    }

    [HttpPost("Redeem/Generate")]
    [ValidateClientUserAgent]
    [SwaggerOperation(Summary = "生成胡桃云兑换码", Description = """
        请求体字段：
        - Count 为生成数量，ServiceType 为兑换的服务，Value 为兑换的服务天数。
        - Type 为兑换限制类型，ExpireTime 为有效期截止时间，Times 为可兑换次数，Description 为说明。

        需携带有维护权限的 Bearer 凭证。启用 UA 校验时，请发送已获准的客户端 User-Agent。
        """)]
    public async Task<IActionResult> GenerateRedeemCodesAsync([FromBody] RedeemGenerateRequest req)
    {
        HutaoUser? hutaoUser = await this.GetUserAsync(appDbContext.Users).ConfigureAwait(false);
        ArgumentNullException.ThrowIfNull(hutaoUser?.UserName);
        req.Creator = hutaoUser.UserName;

        RedeemGenerateResponse response = await redeemService.GenerateRedeemCodesAsync(req).ConfigureAwait(false);
        return Response<RedeemGenerateResponse>.Success("生成成功", response);
    }
}