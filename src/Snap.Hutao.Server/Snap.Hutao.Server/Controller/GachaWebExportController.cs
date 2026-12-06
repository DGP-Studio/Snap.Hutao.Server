// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Controller.Filter;
using Snap.Hutao.Server.Model.GachaLog.WebExport;
using Snap.Hutao.Server.Model.Response;
using Snap.Hutao.Server.Option;
using Snap.Hutao.Server.Service.GachaLog.WebExport;
using Snap.Hutao.Server.Service.Turnstile;
using Swashbuckle.AspNetCore.Annotations;

namespace Snap.Hutao.Server.Controller;

[ApiController]
[Route("GachaLog/WebExport")]
[ApiExplorerSettings(GroupName = "GachaLog")]
[ServiceFilter(typeof(WebExportFilter), Order = -3000)]
[RequestSizeLimit(16384)]
public sealed class GachaWebExportController : ControllerBase
{
    private readonly IServiceProvider serviceProvider;
    private readonly AppOptions options;

    public GachaWebExportController(IServiceProvider serviceProvider, AppOptions options)
    {
        this.serviceProvider = serviceProvider;
        this.options = options;
    }

    private GachaWebExportService Service => serviceProvider.GetRequiredService<GachaWebExportService>();

    [HttpGet("Config")]
    [SwaggerOperation(Summary = "获取网页导出配置", Description = "Enabled 表示导出服务可用。CaptchaRequired 为 true 时使用公开 SiteKey 完成人机验证。")]
    public async Task<IActionResult> Config(CancellationToken cancellationToken)
    {
        TurnstilePolicy? policy = options.GachaWebExport.Enabled
            ? await serviceProvider.GetRequiredService<TurnstileSettingsService>().ReadAsync(cancellationToken).ConfigureAwait(false)
            : null;
        bool enabled = policy?.CanProceed == true;
        bool captchaRequired = policy?.Required ?? true;
        return Response<object>.Success("获取配置成功", new { Enabled = enabled, CaptchaRequired = captchaRequired, SiteKey = enabled && captchaRequired ? policy!.Widget.SiteKey : null });
    }

    [HttpPost("SendCode")]
    [SwaggerOperation(Summary = "发送祈愿导出邮箱验证码", Description = """
        Email：胡桃通行证的邮箱地址。人机验证开启时提交 TurnstileToken，action 为 gacha_export。
        若邮箱已注册，将发送有效期 10 分钟的验证码，60 秒后可重发。
        保存返回的 RequestId，在验证邮箱接口中使用；发送成功不代表此邮箱已有胡桃通行证。
        """)]
    public async Task<IActionResult> SendCodeAsync([FromBody] SendExportCodeRequest request, CancellationToken cancellationToken)
    {
        string requestId = await Service.SendCodeAsync(request.Email, request.TurnstileToken, ExportSecurity.GetClientIp(HttpContext, options.GachaWebExport), cancellationToken).ConfigureAwait(false);
        return Response<object>.Success("若此邮箱已注册，将收到导出验证码，请检查收件箱。", new { RequestId = requestId, RetryAfter = 60 });
    }

    [HttpPost("VerifyCode")]
    [SwaggerOperation(Summary = "验证邮箱并授权网页导出", Description = """
        RequestId：发送验证码接口返回的验证请求标识。Code：邮件中的六位数字验证码。
        验证码只能使用一次，最多尝试五次。成功后返回有效期 15 分钟的 Token 和 ExpiresAt（Unix 秒）。
        后续查询和下载通过 X-Gacha-Export-Token 请求头传递 Token，仅授权网页导出。
        """)]
    public async Task<IActionResult> VerifyCodeAsync([FromBody] VerifyExportCodeRequest request, CancellationToken cancellationToken)
    {
        string token = await Service.VerifyCodeAsync(request.RequestId, request.Code, ExportSecurity.GetClientIp(HttpContext, options.GachaWebExport), cancellationToken).ConfigureAwait(false);
        return Response<object>.Success("邮箱验证成功", new { Token = token, ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(RedisExportVerificationStore.SessionLifetimeSeconds).ToUnixTimeSeconds() });
    }

    [HttpGet("Entries")]
    [SwaggerOperation(Summary = "列出账号的云端原神 UID", Description = """
        请求头 X-Gacha-Export-Token：邮箱验证成功后取得的导出凭证。
        返回此账号已保存祈愿记录的全部 UID 和记录数量，服务到期不影响取回仍存在的数据。
        """)]
    public async Task<IActionResult> EntriesAsync(CancellationToken cancellationToken)
    {
        ExportIdentity identity = await Service.AuthorizeAsync(Request.Headers[ExportSecurity.TokenHeader].ToString(), cancellationToken).ConfigureAwait(false);
        return Response<object>.Success("获取 UID 成功", await Service.GetEntriesAsync(identity, cancellationToken).ConfigureAwait(false));
    }

    [HttpPost("Download")]
    [SwaggerOperation(Summary = "下载选中 UID 的 UIGF 文件", Description = """
        请求头 X-Gacha-Export-Token：导出凭证。Uids：至少一个属于此账号的原神 UID 字符串，最多 100 个。
        全部选中 UID 合并为一个 UIGF v4.1 JSON 附件，包含服务器尚存的完整记录。
        所选 UID 不属于此账号或记录已不存在时，本次下载整体失败，请刷新列表。
        """)]
    public async Task<IActionResult> DownloadAsync([FromBody] DownloadExportRequest request, CancellationToken cancellationToken)
    {
        ExportIdentity identity = await Service.AuthorizeAsync(Request.Headers[ExportSecurity.TokenHeader].ToString(), cancellationToken).ConfigureAwait(false);
        UigfExport export = await Service.ExportAsync(identity, request.Uids, cancellationToken).ConfigureAwait(false);
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(export, new JsonSerializerOptions { WriteIndented = true });
        return File(bytes, "application/json", $"SnapHutao-UIGF-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}.json");
    }

    [HttpPost("Logout")]
    [SwaggerOperation(Summary = "撤销网页导出凭证", Description = "请求头 X-Gacha-Export-Token：需要撤销的导出凭证。切换邮箱或结束导出时调用；重复撤销可安全重试。")]
    public async Task<IActionResult> LogoutAsync()
    {
        await Service.LogoutAsync(Request.Headers[ExportSecurity.TokenHeader].ToString()).ConfigureAwait(false);
        return Model.Response.Response.Success("已结束导出验证");
    }
}
