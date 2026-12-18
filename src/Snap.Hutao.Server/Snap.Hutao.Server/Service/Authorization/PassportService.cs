// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Controller;
using Snap.Hutao.Server.Extension;
using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Model.Passport;
using Snap.Hutao.Server.Option;
using Snap.Hutao.Server.Service.OAuth;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;

namespace Snap.Hutao.Server.Service.Authorization;

// Scoped
public sealed class PassportService
{
    private const int LegacyAccessTokenExpirationMinutes = 3 * 60;
    private const int AccessTokenExpirationMinutes = 15;
    private const int RefreshTokenExpirationDays = 30;

    private readonly UserManager<HutaoUser> userManager;
    private readonly AppDbContext appDbContext;
    private readonly SymmetricSecurityKey jwtSigningKey;
    private readonly string rsaPrivateKey;

    public PassportService(UserManager<HutaoUser> userManager, AppDbContext appDbContext, AppOptions appOptions)
    {
        this.userManager = userManager;
        this.appDbContext = appDbContext;

        jwtSigningKey = appOptions.GetJwtSecurityKey();
        rsaPrivateKey = appOptions.RSAPrivateKey;
    }

    public string Decrypt(string source)
    {
        using (RSA rsa = RSA.Create(2048))
        {
            rsa.ImportFromPem(rsaPrivateKey);
            byte[] decryptedBytes = rsa.Decrypt(Convert.FromBase64String(source), RSAEncryptionPadding.OaepSHA1);
            return Encoding.UTF8.GetString(decryptedBytes);
        }
    }

    public async Task<PassportResult> RegisterAsync(Passport passport, DeviceInfo? deviceInfo)
    {
        if (await userManager.FindByNameAsync(passport.UserName).ConfigureAwait(false) is not null)
        {
            return new(false, "邮箱已被注册", ServerKeys.ServerPassportServiceEmailHasRegistered);
        }

        var (newUser, firstRegistration, result) = await CreateAccountAsync(passport.UserName, passport.Password, null).ConfigureAwait(false);
        if (newUser is null)
        {
            string errors = string.Join(Environment.NewLine, result.Errors.Select(error => $"[{error.Code}]: {error.Description}"));
            return new(false, $"注册失败:{errors}", ServerKeys.ServerPassportServiceInternalException);
        }

        TokenResponse tokenResponse = await CreateTokenResponseAsync(newUser, deviceInfo).ConfigureAwait(false);
        if (firstRegistration)
        {
            return new(true, "注册成功，首次注册获赠 3 天胡桃云权限", ServerKeys.ServerPassportRegisterSucceedFirstTime, tokenResponse);
        }

        return new(true, "注册成功", ServerKeys.ServerPassportRegisterSucceed, tokenResponse);
    }

    public async Task<PassportResult> ResetPasswordAsync(Passport passport, DeviceInfo? deviceInfo)
    {
        string? normalizedName = userManager.NormalizeName(passport.UserName);
        int? userId = await appDbContext.Users.Where(candidate => candidate.NormalizedUserName == normalizedName)
            .Select(candidate => (int?)candidate.Id).SingleOrDefaultAsync().ConfigureAwait(false);
        if (userId is null)
        {
            return new(false, "该邮箱尚未注册", ServerKeys.ServerPassportServiceEmailHasNotRegistered);
        }

        using var transaction = await appDbContext.Database.BeginTransactionAsync().ConfigureAwait(false);
        HutaoUser? user = await LoadAccountForUpdateAsync(userId.Value).ConfigureAwait(false);
        if (user is null || !string.Equals(user.NormalizedUserName, normalizedName, StringComparison.Ordinal))
        {
            return new(false, "该邮箱尚未注册", ServerKeys.ServerPassportServiceEmailHasNotRegistered);
        }

        if (await userManager.CheckPasswordAsync(user, passport.Password).ConfigureAwait(false))
        {
            return new(false, "新密码不能与旧密码相同", ServerKeys.ServerPassportResetPasswordTheSamePassword);
        }

        IdentityResult result = await ChangePasswordAsync(user, passport.Password, currentPassword: null, mailboxVerified: true).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            string message = string.Join(Environment.NewLine, result.Errors.Select(error => error.Description));
            return new(false, message, ServerKeys.ServerPassportServiceInternalException);
        }

        TokenResponse tokenResponse = await CreateTokenResponseAsync(user, deviceInfo).ConfigureAwait(false);
        await transaction.CommitAsync().ConfigureAwait(false);
        return new(true, "新密码设置成功", ServerKeys.ServerPassportResetPasswordSucceed, tokenResponse);
    }

    public async Task<PassportResult> ResetUsernameAsync(Passport passport, DeviceInfo? deviceInfo)
    {
        string normalizedName = userManager.NormalizeName(passport.UserName);
        int? userId = await appDbContext.Users.Where(candidate => candidate.NormalizedUserName == normalizedName)
            .Select(candidate => (int?)candidate.Id).SingleOrDefaultAsync().ConfigureAwait(false);
        if (userId is null)
        {
            return new(false, "该邮箱尚未注册", ServerKeys.ServerPassportServiceEmailHasNotRegistered);
        }

        using var transaction = await appDbContext.Database.BeginTransactionAsync().ConfigureAwait(false);
        HutaoUser? user = await LoadAccountForUpdateAsync(userId.Value).ConfigureAwait(false);
        if (await userManager.FindByNameAsync(passport.NewUserName).ConfigureAwait(false) is not null)
        {
            return new(false, "邮箱已被注册", ServerKeys.ServerPassportServiceEmailHasRegistered);
        }

        if (user is null || !string.Equals(user.NormalizedUserName, normalizedName, StringComparison.Ordinal))
        {
            return new(false, "该邮箱尚未注册", ServerKeys.ServerPassportServiceEmailHasNotRegistered);
        }

        if (!(await ChangeEmailAsync(user, passport.NewUserName).ConfigureAwait(false)).Succeeded)
        {
            return new(false, "邮箱修改失败", ServerKeys.ServerPassportServiceInternalException);
        }

        TokenResponse tokenResponse = await CreateTokenResponseAsync(user, deviceInfo).ConfigureAwait(false);
        await transaction.CommitAsync().ConfigureAwait(false);
        return new(true, "邮箱修改成功", ServerKeys.ServerPassportResetUserNameSucceed, tokenResponse);
    }

    public async Task<PassportResult> LoginAsync(Passport passport, DeviceInfo? deviceInfo)
    {
        string? normalizedUserName = userManager.NormalizeName(passport.UserName);
        int? userId = await appDbContext.Users.Where(user => user.NormalizedUserName == normalizedUserName)
            .Select(user => (int?)user.Id).SingleOrDefaultAsync().ConfigureAwait(false);
        if (userId is null)
        {
            return new(false, "邮箱或密码不正确", ServerKeys.ServerPassportUserNameOrPasswordIncorrect);
        }

        using var transaction = await appDbContext.Database.BeginTransactionAsync().ConfigureAwait(false);
        await appDbContext.LockAccountAsync(userId.Value).ConfigureAwait(false);
        HutaoUser? user = await appDbContext.Users
            .SingleOrDefaultAsync(account => account.Id == userId.Value && account.NormalizedUserName == normalizedUserName)
            .ConfigureAwait(false);
        if (user is null ||
            !await userManager.CheckPasswordAsync(user, passport.Password).ConfigureAwait(false))
        {
            return new(false, "邮箱或密码不正确", ServerKeys.ServerPassportUserNameOrPasswordIncorrect);
        }

        TokenResponse tokenResponse = await CreateTokenResponseAsync(user, deviceInfo).ConfigureAwait(false);
        await transaction.CommitAsync().ConfigureAwait(false);
        return new(true, "登录成功", ServerKeys.ServerPassportLoginSucceed, tokenResponse);
    }

    public async Task<PassportResult> CancelAsync(Passport passport)
    {
        if (await userManager.FindByNameAsync(passport.UserName).ConfigureAwait(false) is { } user)
        {
            if (await userManager.CheckPasswordAsync(user, passport.Password).ConfigureAwait(false))
            {
                IdentityResult deletion = await userManager.DeleteAsync(user).ConfigureAwait(false);
                if (!deletion.Succeeded)
                {
                    return new(false, "注销未完成，请重新获取验证码后重试", ServerKeys.ServerPassportServiceUnregisterFailed);
                }

                return new(true, "用户注销成功", ServerKeys.ServerPassportUnregisterSucceed);
            }

            return new(false, "用户注销失败", ServerKeys.ServerPassportServiceUnregisterPasswordIncorrect);
        }

        return new PassportResult(false, "用户注销失败", ServerKeys.ServerPassportServiceUnregisterUserNotFound);
    }

    public async Task<List<LoggedInDeviceInfo>> GetLoggedInDevicesAsync(int userId, DeviceInfo deviceInfo)
    {
        return await appDbContext.RefreshTokens
            .Where(rt => rt.UserId == userId)
            .Select(rt => new LoggedInDeviceInfo
            {
                DeviceId = rt.DeviceId,
                DeviceName = rt.DeviceName,
                OperatingSystem = rt.OperatingSystem,
                LastLoginAt = rt.CreatedAt,
                ExpiresAt = rt.ExpiresAt,
                IsCurrentDevice = rt.DeviceId == deviceInfo.DeviceId,
            })
            .ToListAsync()
            .ConfigureAwait(false);
    }

    public async Task<TokenResponse?> RefreshTokenAsync(string refreshTokenValue)
    {
        int? userId = await appDbContext.RefreshTokens.Where(token => token.Token == refreshTokenValue)
            .Select(token => (int?)token.UserId).FirstOrDefaultAsync().ConfigureAwait(false);
        if (userId is null)
        {
            return null;
        }

        using var transaction = await appDbContext.Database.BeginTransactionAsync().ConfigureAwait(false);
        await appDbContext.LockAccountAsync(userId.Value).ConfigureAwait(false);

        RefreshToken? refreshToken = await appDbContext.RefreshTokens
            .Include(token => token.User)
            .FirstOrDefaultAsync(token => token.UserId == userId.Value && token.Token == refreshTokenValue)
            .ConfigureAwait(false);
        if (refreshToken is null || refreshToken.ExpiresAt <= DateTime.UtcNow)
        {
            return null;
        }

        await appDbContext.RefreshTokens.RemoveAndSaveAsync(refreshToken).ConfigureAwait(false);
        DeviceInfo device = new(refreshToken.DeviceId, refreshToken.DeviceName, refreshToken.OperatingSystem);
        TokenResponse response = await CreateTokenResponseAsync(refreshToken.User, device).ConfigureAwait(false);
        await transaction.CommitAsync().ConfigureAwait(false);
        return response;
    }

    public async Task<bool> RevokeRefreshTokenAsync(int userId, string deviceId)
    {
        int removed = await appDbContext.RefreshTokens
            .Where(rt => rt.UserId == userId && rt.DeviceId == deviceId)
            .ExecuteDeleteAsync()
            .ConfigureAwait(false);
        return removed > 0;
    }

    public async Task RevokeAllUserTokensAsync(int userId)
    {
        await appDbContext.RefreshTokens
            .Where(rt => rt.UserId == userId)
            .ExecuteDeleteAsync()
            .ConfigureAwait(false);
    }

    public Task<TokenResponse> CreateTokenResponseAsync(RefreshToken refreshToken)
    {
        return CreateTokenResponseAsync(refreshToken.UserId, new(refreshToken.DeviceId, refreshToken.DeviceName, refreshToken.OperatingSystem));
    }

    public Task<TokenResponse> CreateTokenResponseAsync(HutaoUser user, DeviceInfo? deviceInfo)
    {
        return CreateTokenResponseAsync(user.Id, deviceInfo, HashCredentialStamp(user.SecurityStamp ?? string.Empty));
    }

    public async Task<TokenResponse> CreateTokenResponseAsync(int userId, DeviceInfo? deviceInfo)
    {
        string? credentialVersion = await GetCredentialVersionAsync(userId).ConfigureAwait(false);
        return await CreateTokenResponseAsync(userId, deviceInfo, credentialVersion).ConfigureAwait(false);
    }

    internal static string HashCredentialStamp(string stamp)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(stamp)));
    }

    internal async Task<string?> GetCredentialVersionAsync(int userId)
    {
        string? stamp = await appDbContext.Users.Where(user => user.Id == userId)
            .Select(user => user.SecurityStamp ?? string.Empty).SingleOrDefaultAsync().ConfigureAwait(false);
        return stamp is null ? null : HashCredentialStamp(stamp);
    }

    internal async Task<HutaoUser?> LoadAccountForUpdateAsync(int userId)
    {
        await appDbContext.LockAccountAsync(userId).ConfigureAwait(false);
        if (appDbContext.Users.Local.FirstOrDefault(user => user.Id == userId) is { } tracked)
        {
            var entry = appDbContext.Entry(tracked);
            await entry.ReloadAsync().ConfigureAwait(false);
            return entry.State == EntityState.Detached ? null : tracked;
        }

        return await appDbContext.Users.SingleOrDefaultAsync(user => user.Id == userId).ConfigureAwait(false);
    }

    internal async Task<IdentityResult> ChangePasswordAsync(HutaoUser user, string newPassword, string? currentPassword, bool mailboxVerified)
    {
        if (mailboxVerified)
        {
            MarkEmailVerified(user, user.UserName!);
        }

        IdentityResult result;
        if (currentPassword is not null)
        {
            result = await userManager.ChangePasswordAsync(user, currentPassword, newPassword).ConfigureAwait(false);
        }
        else
        {
            if (user.PasswordHash is not null)
            {
                result = await userManager.RemovePasswordAsync(user).ConfigureAwait(false);
                if (!result.Succeeded)
                {
                    return result;
                }
            }

            result = await userManager.AddPasswordAsync(user, newPassword).ConfigureAwait(false);
        }

        if (result.Succeeded)
        {
            await RevokeAllUserTokensAsync(user.Id).ConfigureAwait(false);
        }

        return result;
    }

    internal async Task<IdentityResult> ChangeEmailAsync(HutaoUser user, string email)
    {
        MarkEmailVerified(user, email);
        IdentityResult result = await userManager.SetUserNameAsync(user, email).ConfigureAwait(false);
        if (result.Succeeded)
        {
            if (!await appDbContext.RegistrationRecords.AnyAsync(record => record.UserName == email).ConfigureAwait(false))
            {
                await appDbContext.RegistrationRecords.AddAndSaveAsync(new() { UserName = email }).ConfigureAwait(false);
            }

            await RevokeAllUserTokensAsync(user.Id).ConfigureAwait(false);
        }

        return result;
    }

    internal Task<IdentityResult> ConfirmEmailAsync(HutaoUser user)
    {
        MarkEmailVerified(user, user.UserName!);
        return userManager.UpdateAsync(user);
    }

    internal async Task<(HutaoUser? User, bool FirstRegistration, IdentityResult Result)> CreateAccountAsync(string email, string? password, OAuthBindIdentity? binding)
    {
        using var transaction = await appDbContext.Database.BeginTransactionAsync().ConfigureAwait(false);
        var result = await InsertAccountAsync(email, password, binding).ConfigureAwait(false);
        if (result.User is not null)
        {
            await transaction.CommitAsync().ConfigureAwait(false);
        }

        return result;
    }

    // The caller owns the transaction for the account, first-registration benefits and binding.
    internal async Task<(HutaoUser? User, bool FirstRegistration, IdentityResult Result)> InsertAccountAsync(string email, string? password, OAuthBindIdentity? binding)
    {
        HutaoUser user = new() { UserName = email, Email = email, EmailConfirmed = true };
        IdentityResult result = password is null
            ? await userManager.CreateAsync(user).ConfigureAwait(false)
            : await userManager.CreateAsync(user, password).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            return (null, false, result);
        }

        bool first = await IsFirstRegistrationAsync(email).ConfigureAwait(false);
        if (first)
        {
            await RecordFirstRegistrationAsync(user, email).ConfigureAwait(false);
            result = await userManager.UpdateAsync(user).ConfigureAwait(false);
            if (!result.Succeeded)
            {
                return (null, false, result);
            }
        }

        if (binding is not null)
        {
            binding.UserId = user.Id;
            await appDbContext.OAuthBindIdentities.AddAndSaveAsync(binding).ConfigureAwait(false);
        }

        return (user, first, result);
    }

    private static void MarkEmailVerified(HutaoUser user, string email)
    {
        user.Email = email;
        user.EmailConfirmed = true;
    }

    private static unsafe string GenerateRefreshToken()
    {
        Span<byte> randomBytes = stackalloc byte[64];
        RandomNumberGenerator.Create().GetBytes(randomBytes);
        return Convert.ToBase64String(randomBytes);
    }

    private async Task<TokenResponse> CreateTokenResponseAsync(int userId, DeviceInfo? deviceInfo, string? credentialVersion)
    {
        string accessToken = CreateAccessToken(userId, deviceInfo, credentialVersion);
        int expirationMinutes = deviceInfo is null ? LegacyAccessTokenExpirationMinutes : AccessTokenExpirationMinutes;
        if (deviceInfo is null)
        {
            return new()
            {
                AccessToken = accessToken,
                RefreshToken = default!,
                ExpiresIn = expirationMinutes * 60,
            };
        }

        RefreshToken refreshToken = await CreateRefreshTokenAsync(userId, deviceInfo);

        return new()
        {
            AccessToken = accessToken,
            RefreshToken = refreshToken.Token,
            ExpiresIn = expirationMinutes * 60,
        };
    }

    private async Task<bool> IsFirstRegistrationAsync(string userName)
    {
        return !await appDbContext.RegistrationRecords.AnyAsync(r => r.UserName == userName).ConfigureAwait(false);
    }

    private async Task RecordFirstRegistrationAsync(HutaoUser user, string userName)
    {
        await appDbContext.RegistrationRecords.AddAndSaveAsync(new() { UserName = userName }).ConfigureAwait(false);
        long expiresAt = DateTimeOffset.UtcNow.AddDays(3).ToUnixTimeSeconds();
        user.CdnExpireAt = expiresAt;
        user.GachaLogExpireAt = expiresAt;
    }

    private string CreateAccessToken(int userId, DeviceInfo? deviceInfo, string? credentialVersion)
    {
        JwtSecurityTokenHandler handler = new();
        ClaimsIdentity claimsIdentity = new ClaimsIdentity([
            new(PassportClaimTypes.UserId, userId.ToString()),
        ]);

        if (credentialVersion is not null)
        {
            claimsIdentity.AddClaim(new(PassportClaimTypes.CredentialVersion, credentialVersion));
        }

        if (deviceInfo is not null)
        {
            claimsIdentity.AddClaim(new(JwtRegisteredClaimNames.Jti, deviceInfo.DeviceId));
        }

        int expirationMinutes = deviceInfo is null ? LegacyAccessTokenExpirationMinutes : AccessTokenExpirationMinutes;

        SecurityTokenDescriptor descriptor = new()
        {
            Subject = claimsIdentity,
            Expires = DateTime.UtcNow.AddMinutes(expirationMinutes),
            Issuer = "homa.snapgenshin.com",
            SigningCredentials = new(jwtSigningKey, SecurityAlgorithms.HmacSha256Signature),
        };

        SecurityToken token = handler.CreateToken(descriptor);
        return handler.WriteToken(token);
    }

    private async Task<RefreshToken> CreateRefreshTokenAsync(int userId, DeviceInfo deviceInfo)
    {
        RefreshToken refreshToken = new()
        {
            UserId = userId,
            Token = GenerateRefreshToken(),
            ExpiresAt = DateTime.UtcNow.AddDays(RefreshTokenExpirationDays),
            CreatedAt = DateTime.UtcNow,
            DeviceId = deviceInfo.DeviceId,
            DeviceName = deviceInfo.DeviceName,
            OperatingSystem = deviceInfo.OperatingSystem,
        };

        await appDbContext.RefreshTokens.AddAndSaveAsync(refreshToken);
        return refreshToken;
    }
}
