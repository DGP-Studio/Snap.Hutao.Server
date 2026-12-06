// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Controller.Filter;
using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.Entity.Redeem;
using Snap.Hutao.Server.Model.Redeem;
using Snap.Hutao.Server.Model.Response;
using Snap.Hutao.Server.Service.ClientUserAgent;
using Snap.Hutao.Server.Service.Redeem;
using Snap.Hutao.Server.Service.Turnstile;
using Swashbuckle.AspNetCore.Annotations;

namespace Snap.Hutao.Server.Controller;

[ApiController]
[Route("[controller]")]
[ApiExplorerSettings(GroupName = "Redeem")]
public class RedeemController : ControllerBase
{
    private readonly RedeemService redeemService;
    private readonly AppDbContext appDbContext;
    private readonly TurnstileService turnstile;
    private readonly ClientUserAgentService clientUserAgent;

    public RedeemController(IServiceProvider serviceProvider)
    {
        redeemService = serviceProvider.GetRequiredService<RedeemService>();
        appDbContext = serviceProvider.GetRequiredService<AppDbContext>();
        turnstile = serviceProvider.GetRequiredService<TurnstileService>();
        clientUserAgent = serviceProvider.GetRequiredService<ClientUserAgentService>();
    }

    [HttpPost("Use")]
    [ValidateClientUserAgent(DesktopBranchOnly = true)]
    [SwaggerOperation(Summary = "使用胡桃云兑换码", Description = """
        code：兑换码。网页调用须提供 username（胡桃账号邮箱）和 Token（本次 Turnstile 验证令牌，action 为 redeem）。
        已登录客户端可以省略 username 和 Token，以有效的 Bearer 凭证为自己的账号兑换。
        网页每次提交后须重新完成人机验证。
        """)]
    public async Task<IActionResult> UseRedeemCodeAsync([FromBody] RedeemUseRequest req, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        if (req.Username is null)
        {
            if (await this.GetUserAsync(appDbContext.Users).ConfigureAwait(false) is not { } user)
            {
                return Model.Response.Response.Fail(ReturnCode.NoUserIdentity, "请先登录或注册胡桃账号");
            }

            if (await clientUserAgent.CheckAsync(HttpContext, ClientUserAgentEndpoints.GetId(HttpContext)).ConfigureAwait(false) is { } rejection)
            {
                return rejection;
            }

            req.Username = user.UserName;
        }
        else if (!await turnstile.VerifyAsync(req.Token, TurnstileService.RedeemAction, cancellationToken).ConfigureAwait(false))
        {
            return Model.Response.Response.Fail(ReturnCode.CaptchaVerifyFailed, "人机验证失败，请重新完成验证");
        }

        RedeemUseResponse response = await redeemService.UseRedeemCodeAsync(req).ConfigureAwait(false);

        return response.Status switch
        {
            RedeemStatus.Ok => Response<RedeemUseResponse>.Success($"兑换成功，获得 {response.Value} 天 {response.Type.ToServiceName()} 服务权限，到期时间: {response.ExpireTime:yyyy/M/d hh:mm:ss}", response),
            RedeemStatus.Invalid => Model.Response.Response.Fail(ReturnCode.RedeemCodeInvalid, "兑换码无效"),
            RedeemStatus.NotExists => Model.Response.Response.Fail(ReturnCode.RedeemCodeNotExists, "兑换码不存在"),
            RedeemStatus.AlreadyUsed => Model.Response.Response.Fail(ReturnCode.RedeemCodeAlreadyUsed, "兑换码已被使用"),
            RedeemStatus.Expired => Model.Response.Response.Fail(ReturnCode.RedeemCodeExpired, "兑换码已过期"),
            RedeemStatus.NotEnough => Model.Response.Response.Fail(ReturnCode.RedeemCodeNotEnough, "兑换码剩余次数不足"),
            RedeemStatus.NoSuchUser => Model.Response.Response.Fail(ReturnCode.RedeemCodeNoSuchUser, "用户不存在"),
            RedeemStatus.DbError => Model.Response.Response.Fail(ReturnCode.RedeemCodeDbException, "数据库错误"),
            _ => throw new NotSupportedException(),
        };
    }
}
