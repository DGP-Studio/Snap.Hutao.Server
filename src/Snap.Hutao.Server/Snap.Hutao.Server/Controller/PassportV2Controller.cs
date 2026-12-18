// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using MailKit.Net.Smtp;
using MimeKit;
using Snap.Hutao.Server.Controller.Filter;
using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Model.Passport;
using Snap.Hutao.Server.Model.Response;
using Snap.Hutao.Server.Service;
using Snap.Hutao.Server.Service.Authorization;
using Swashbuckle.AspNetCore.Annotations;

namespace Snap.Hutao.Server.Controller;

[ApiController]
[Route("Passport/v2")]
[ApiExplorerSettings(GroupName = "Passport")]
public class PassportV2Controller : ControllerBase
{
    private readonly PassportVerificationService passportVerificationService;
    private readonly AppDbContext appDbContext;
    private readonly PassportService passportService;
    private readonly MailService mailService;

    public PassportV2Controller(IServiceProvider serviceProvider)
    {
        passportVerificationService = serviceProvider.GetRequiredService<PassportVerificationService>();
        appDbContext = serviceProvider.GetRequiredService<AppDbContext>();
        passportService = serviceProvider.GetRequiredService<PassportService>();
        mailService = serviceProvider.GetRequiredService<MailService>();
    }

    [SwaggerOperation(
        Summary = "申请邮箱验证码以完成注册、找回密码或账号安全操作。",
        Description = """
        请求体字段：
        - UserName：申请验证码所对应的邮箱账号。
        - IsResetPassword/IsResetUserName/IsResetUserNameNew/IsCancelRegistration：根据场景设置对应标记，其余保持 false。

        注意事项：
        - 同一邮箱同一类型验证码在 60 秒内只能申请一次，请在客户端进行节流处理。
        - 若需要重置用户名，请分别提交旧邮箱与新邮箱两次请求以获取成对验证码。
        """)]
    [HttpPost("Verify")]
    [ValidateClientUserAgent]
    public async Task<IActionResult> RequestVerifyCodeAsync([FromBody] PassportRequest request)
    {
        string normalizedUserName = passportService.DecryptNormalizedUserName(request, out string userName);
        string key = request switch
        {
            { IsResetPassword: true } => PassportVerificationService.ResetPassword,
            { IsResetUserName: true } => PassportVerificationService.ResetUserName,
            { IsResetUserNameNew: true } => PassportVerificationService.ResetUserNameNew,
            { IsCancelRegistration: true } => PassportVerificationService.CancelRegistration,
            _ => "Registration",
        };

        if (passportVerificationService.TryGetNonExpiredVerifyCode(normalizedUserName, key, out _))
        {
            return Model.Response.Response.Fail(ReturnCode.VerifyCodeTooFrequently, "请求过快，请 1 分钟后再试", ServerKeys.ServerPassportVerifyTooFrequent);
        }

        bool userExists = appDbContext.Users.Any(u => u.NormalizedUserName == normalizedUserName);
        string code = passportVerificationService.GenerateVerifyCode(normalizedUserName, key);

        try
        {
            return await PrivateRequestVerifyCodeAsync(request, normalizedUserName, userName, userExists, code).ConfigureAwait(false);
        }
        catch (SmtpCommandException)
        {
            return Model.Response.Response.Success("请求验证码失败", ServerKeys.ServerPassportVerifyRequestFailed);
        }
    }

    [SwaggerOperation(
        Summary = "使用邮箱验证码注册 Snap Hutao 账号并下发一组访问令牌。",
        Description = """
        请求体字段：
        - UserName：待注册的邮箱账号。
        - Password：新密码，至少 8 位。
        - VerifyCode：通过“申请验证码”接口获取的 8 位字母或数字验证码。

        注意事项：
        - 请在客户端妥善保存返回的访问令牌与刷新令牌，以便后续调用需要鉴权的接口。
        - 若验证码已失效或被重复使用，将返回 RegisterFail 错误码。
        """)]
    [HttpPost("Register")]
    [ValidateClientUserAgent]
    public async Task<IActionResult> RegisterAsync([FromBody] PassportRequest request)
    {
        DeviceInfo deviceInfo = this.GetDeviceInfo();
        string normalizedUserName = passportService.DecryptNormalizedUserNameAndVerifyCode(request, out string userName, out string code);

        if (!this.passportVerificationService.TryValidateVerifyCode(normalizedUserName, PassportVerificationService.Registration, code))
        {
            return Model.Response.Response.Fail(ReturnCode.RegisterFail, "验证失败", ServerKeys.ServerPassportVerifyFailed);
        }

        Passport passport = new()
        {
            UserName = userName,
            Password = passportService.Decrypt(request.Password),
        };

        if (passport.Password.Length < 8)
        {
            return Model.Response.Response.Fail(ReturnCode.TooShortPassword, "密码长度不能小于 8 位", ServerKeys.ServerPassportPasswordTooShort);
        }

        PassportResult result = await passportService.RegisterAsync(passport, deviceInfo).ConfigureAwait(false);
        return result.Success
            ? Response<TokenResponse>.Success(result.Message, result.LocalizationKey!, result.Token)
            : Model.Response.Response.Fail(ReturnCode.RegisterFail, result.Message, result.LocalizationKey!);
    }

    [SwaggerOperation(
        Summary = "注销现有账号并删除关联数据。",
        Description = """
        请求体字段：
        - UserName：待注销账号绑定的邮箱。
        - Password：当前登录密码。
        - VerifyCode：申请验证码时设置 IsCancelRegistration 标记后收到的验证码。

        注意事项：
        - 注销操作不可逆，请在客户端做好二次确认。
        - 验证码必须由当前登录用户申请，以避免误操作风险。
        - 仅 retcode 为 0 时才表示注销成功。注销未完成时，请重新获取验证码后再试。
        """)]
    [HttpPost("Cancel")]
    [ValidateClientUserAgent]
    public async Task<IActionResult> CancelRegistrationAsync([FromBody] PassportRequest request)
    {
        string normalizedUserName = passportService.DecryptNormalizedUserNameAndVerifyCode(request, out string userName, out string code);

        if (!passportVerificationService.TryValidateVerifyCode(normalizedUserName, PassportVerificationService.CancelRegistration, code))
        {
            return Model.Response.Response.Fail(ReturnCode.RegisterFail, "验证失败", ServerKeys.ServerPassportVerifyFailed);
        }

        Passport passport = new()
        {
            UserName = userName,
            Password = passportService.Decrypt(request.Password),
        };

        PassportResult result = await passportService.CancelAsync(passport).ConfigureAwait(false);

        return result.Success
            ? Model.Response.Response.Success(result.Message, result.LocalizationKey!)
            : Model.Response.Response.Fail(ReturnCode.CancelFail, result.Message, result.LocalizationKey!);
    }

    [SwaggerOperation(
        Summary = "通过邮箱验证码设置新的登录密码。",
        Description = """
        请求体字段：
        - UserName：需要重置密码的邮箱账号。
        - Password：新的登录密码，必须与旧密码不同。
        - VerifyCode：申请验证码时设置 IsResetPassword 标记后收到的验证码。

        注意事项：
        - 操作成功后会解除 GitHub 绑定、撤销旧刷新令牌并重新签发凭证，请同步更新客户端持有的令牌。
        """)]
    [HttpPost("ResetPassword")]
    [ValidateClientUserAgent]
    public async Task<IActionResult> ResetPasswordAsync([FromBody] PassportRequest request)
    {
        DeviceInfo deviceInfo = this.GetDeviceInfo();
        string normalizedUserName = passportService.DecryptNormalizedUserNameAndVerifyCode(request, out string userName, out string code);

        if (!passportVerificationService.TryValidateVerifyCode(normalizedUserName, PassportVerificationService.ResetPassword, code))
        {
            return Model.Response.Response.Fail(ReturnCode.RegisterFail, "验证失败", ServerKeys.ServerPassportVerifyFailed);
        }

        Passport passport = new()
        {
            UserName = userName,
            Password = passportService.Decrypt(request.Password),
        };

        if (passport.Password.Length < 8)
        {
            return Model.Response.Response.Fail(ReturnCode.TooShortPassword, "密码长度不能小于 8 位", ServerKeys.ServerPassportPasswordTooShort);
        }

        PassportResult result = await passportService.ResetPasswordAsync(passport, deviceInfo).ConfigureAwait(false);

        return result.Success
            ? Response<TokenResponse>.Success(result.Message, result.LocalizationKey!, result.Token)
            : Model.Response.Response.Fail(ReturnCode.RegisterFail, result.Message, result.LocalizationKey!);
    }

    [SwaggerOperation(
        Summary = "修改绑定邮箱并重新签发访问令牌。",
        Description = """
        请求体字段：
        - UserName 与 VerifyCode：原邮箱及其验证码。
        - NewUserName 与 NewVerifyCode：新邮箱及其验证码。

        注意事项：
        - 请分别为旧邮箱与新邮箱申请验证码，并在同一次请求中提交。
        - 成功后将返回新的访问令牌与刷新令牌，请替换客户端本地缓存。
        """)]
    [HttpPost("ResetUsername")]
    [ValidateClientUserAgent]
    public async Task<IActionResult> ResetUsernameAsync([FromBody] PassportRequest request)
    {
        DeviceInfo deviceInfo = this.GetDeviceInfo();
        string normalizedUserName = passportService.DecryptNormalizedUserNameAndVerifyCode(request, out string userName, out string code);
        string newNormalizedUserName = passportService.DecryptNewNormalizedUserNameAndNewVerifyCode(request, out string newUserName, out string newCode);

        if (!passportVerificationService.TryValidateVerifyCode(normalizedUserName, PassportVerificationService.ResetUserName, code) ||
            !passportVerificationService.TryValidateVerifyCode(newNormalizedUserName, PassportVerificationService.ResetUserNameNew, newCode))
        {
            return Model.Response.Response.Fail(ReturnCode.RegisterFail, "验证失败", ServerKeys.ServerPassportVerifyFailed);
        }

        Passport passport = new()
        {
            UserName = userName,
            NewUserName = newUserName,
        };

        PassportResult result = await passportService.ResetUsernameAsync(passport, deviceInfo).ConfigureAwait(false);

        return result.Success
            ? Response<TokenResponse>.Success(result.Message, result.LocalizationKey!, result.Token)
            : Model.Response.Response.Fail(ReturnCode.RegisterFail, result.Message, result.LocalizationKey!);
    }

    [SwaggerOperation(
        Summary = "使用邮箱与密码登录并颁发访问令牌与刷新令牌。",
        Description = """
        请求体字段：
        - UserName：登录所使用的邮箱账号。
        - Password：账号密码。

        注意事项：
        - 登录成功后返回访问令牌与刷新令牌，请在客户端安全保存。
        - 若账号存在安全风险，可结合设备管理接口执行强制登出。
        """)]
    [HttpPost("Login")]
    [ValidateClientUserAgent]
    public async Task<IActionResult> LoginAsync([FromBody] PassportRequest request)
    {
        DeviceInfo deviceInfo = this.GetDeviceInfo();
        Passport passport = new()
        {
            UserName = passportService.Decrypt(request.UserName),
            Password = passportService.Decrypt(request.Password),
        };

        PassportResult result = await passportService.LoginAsync(passport, deviceInfo).ConfigureAwait(false);

        return result.Success
            ? Response<TokenResponse>.Success(result.Message, result.LocalizationKey!, result.Token)
            : Model.Response.Response.Fail(ReturnCode.LoginFail, result.Message, result.LocalizationKey!);
    }

    [SwaggerOperation(
        Summary = "获取当前登录用户的基础资料与资源到期时间。",
        Description = """
        注意事项：
        - 需携带有效的 Bearer Token 才能访问。
        - 可用于刷新客户端缓存的账号信息与服务到期时间。
        """)]
    [Authorize]
    [HttpGet("UserInfo")]
    [ValidateClientUserAgent]
    public async Task<IActionResult> GetUserInfoAsync()
    {
        HutaoUser? user = await this.GetUserAsync(appDbContext.Users).ConfigureAwait(false);

        if (user is null)
        {
            return Model.Response.Response.Fail(ReturnCode.UserNameNotExists, "用户不存在", ServerKeys.ServerPassportUserInfoNotExist);
        }

        return Response<UserInfo>.Success("获取用户信息成功", new()
        {
            NormalizedUserName = user.NormalizedUserName ?? user.UserName,
            UserName = user.UserName,
            IsLicensedDeveloper = user.IsLicensedDeveloper,
            IsMaintainer = user.IsMaintainer,
            GachaLogExpireAt = DateTimeOffset.FromUnixTimeSeconds(user.GachaLogExpireAt),
            CdnExpireAt = DateTimeOffset.FromUnixTimeSeconds(user.CdnExpireAt),
        });
    }

    [SwaggerOperation(
        Summary = "查询当前账号所有有效的登录设备。",
        Description = """
        注意事项：
        - 需携带有效的 Bearer Token 才能访问。
        - 返回数据包含设备标识、名称、系统类型与登录时间，可据此实现设备管理。
        - 即使客户端版本不符合 UA 规则，也可查询当前账号的设备以便撤销其刷新令牌。
        """)]
    [Authorize]
    [HttpGet("LoggedInDevices")]
    public async Task<IActionResult> GetLoggedInDevicesAsync()
    {
        DeviceInfo deviceInfo = this.GetDeviceInfo();
        int userId = this.GetUserId();
        List<LoggedInDeviceInfo> devices = await passportService.GetLoggedInDevicesAsync(userId, deviceInfo).ConfigureAwait(false);
        return Response<List<LoggedInDeviceInfo>>.Success("获取已登录设备成功", devices);
    }

    [SwaggerOperation(
        Summary = "使用刷新令牌换取新的访问令牌。",
        Description = """
        请求体字段：
        - RefreshToken：刷新令牌。

        注意事项：
        - 刷新接口无需登录态，但请求仍需走安全信道。
        - 若刷新令牌无效或已过期，将返回对应错误码。
        """)]
    [HttpPost("RefreshToken")]
    [ValidateClientUserAgent]
    public async Task<IActionResult> RefreshTokenAsync([FromBody] RefreshTokenRequest request)
    {
        if (string.IsNullOrEmpty(request.RefreshToken))
        {
            return Model.Response.Response.Fail(ReturnCode.InvalidRequestBody, "刷新令牌不能为空", ServerKeys.ServerPassportRefreshTokenEmpty);
        }

        TokenResponse? tokenResponse = await passportService.RefreshTokenAsync(passportService.Decrypt(request.RefreshToken));
        if (tokenResponse is null)
        {
            return Model.Response.Response.Fail(ReturnCode.LoginFail, "刷新令牌无效或已过期", ServerKeys.ServerPassportRefreshTokenInvalid);
        }

        return Response<TokenResponse>.Success("令牌刷新成功", tokenResponse);
    }

    [SwaggerOperation(
        Summary = "撤销指定设备的刷新令牌。",
        Description = """
        请求体字段：
        - DeviceId：设备唯一标识，可从“查询已登录设备”接口获取。

        注意事项：
        - 需携带有效的 Bearer Token，并仅能操作当前账号的设备。
        - 即使客户端版本不符合 UA 规则，也可撤销该设备的刷新令牌。
        """)]
    [Authorize]
    [HttpPost("RevokeToken")]
    public async Task<IActionResult> RevokeTokenAsync([FromBody] RefreshTokenRequest request)
    {
        if (string.IsNullOrEmpty(request.DeviceId))
        {
            return Model.Response.Response.Fail(ReturnCode.InvalidRequestBody, "设备 ID 不能为空", ServerKeys.ServerPassportDeviceIdEmpty);
        }

        int userId = this.GetUserId();
        return await passportService.RevokeRefreshTokenAsync(userId, passportService.Decrypt(request.DeviceId)).ConfigureAwait(false)
            ? Model.Response.Response.Success("令牌撤销成功", ServerKeys.ServerPassportTokenRevokeSuccess)
            : Model.Response.Response.Fail(ReturnCode.RefreshTokenDbException, "令牌撤销失败", ServerKeys.ServerPassportTokenRevokeFailed);
    }

    [SwaggerOperation(
        Summary = "撤销当前账号所有设备的刷新令牌。",
        Description = """
        注意事项：
        - 需携带有效的 Bearer Token 才能访问。
        - 即使客户端版本不符合 UA 规则，也可撤销刷新令牌。
        - 已发出的访问令牌仍按原有效期失效。
        """)]
    [Authorize]
    [HttpPost("RevokeAllTokens")]
    public async Task<IActionResult> RevokeAllTokensAsync()
    {
        int userId = this.GetUserId();
        await passportService.RevokeAllUserTokensAsync(userId);
        return Model.Response.Response.Success("所有令牌已撤销", ServerKeys.ServerPassportTokenRevokeSuccess);
    }

    private async Task<IActionResult> PrivateRequestVerifyCodeAsync(PassportRequest request, string normalizedUserName, string userName, bool userExists, string code)
    {
        try
        {
            if (request.IsResetPassword)
            {
                if (!userExists)
                {
                    passportVerificationService.RemoveVerifyCode(normalizedUserName, PassportVerificationService.ResetPassword);
                    return Model.Response.Response.Fail(ReturnCode.VerifyCodeNotAllowed, "请求验证码失败", ServerKeys.ServerPassportVerifyRequestUserNotExisted);
                }

                await mailService.SendResetPasswordVerifyCodeAsync(userName, code).ConfigureAwait(false);
                return Model.Response.Response.Success("请求验证码成功", ServerKeys.ServerPassportVerifyRequestSuccess);
            }

            if (request.IsResetUserName)
            {
                if (!userExists)
                {
                    passportVerificationService.RemoveVerifyCode(normalizedUserName, PassportVerificationService.ResetUserName);
                    return Model.Response.Response.Fail(ReturnCode.VerifyCodeNotAllowed, "请求验证码失败", ServerKeys.ServerPassportVerifyRequestUserNotExisted);
                }

                await mailService.SendResetUsernameVerifyCodeAsync(userName, code).ConfigureAwait(false);
                return Model.Response.Response.Success("请求验证码成功", ServerKeys.ServerPassportVerifyRequestSuccess);
            }

            if (request.IsCancelRegistration)
            {
                if (!userExists)
                {
                    passportVerificationService.RemoveVerifyCode(normalizedUserName, PassportVerificationService.CancelRegistration);
                    return Model.Response.Response.Fail(ReturnCode.VerifyCodeNotAllowed, "请求验证码失败", ServerKeys.ServerPassportVerifyRequestUserNotExisted);
                }

                await mailService.SendCancelRegistrationVerifyCodeAsync(userName, code).ConfigureAwait(false);
                return Model.Response.Response.Success("请求验证码成功", ServerKeys.ServerPassportVerifyRequestSuccess);
            }

            if (userExists)
            {
                passportVerificationService.RemoveVerifyCode(normalizedUserName, PassportVerificationService.Registration);
                passportVerificationService.RemoveVerifyCode(normalizedUserName, PassportVerificationService.ResetUserNameNew);
                return Model.Response.Response.Fail(ReturnCode.VerifyCodeNotAllowed, "请求验证码失败", ServerKeys.ServerPassportVerifyRequestUserAlreadyExisted);
            }

            if (request.IsResetUserNameNew)
            {
                await mailService.SendResetUsernameVerifyCodeAsync(userName, code).ConfigureAwait(false);
                return Model.Response.Response.Success("请求验证码成功", ServerKeys.ServerPassportVerifyRequestSuccess);
            }

            await mailService.SendRegistrationVerifyCodeAsync(userName, code).ConfigureAwait(false);
            return Model.Response.Response.Success("请求验证码成功", ServerKeys.ServerPassportVerifyRequestSuccess);
        }
        catch (ParseException)
        {
            return Model.Response.Response.Fail(ReturnCode.InvalidUserName, "请求验证码失败", ServerKeys.ServerPassportVerifyRequestUserNameInvalid);
        }
    }
}