// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Controller;
using Snap.Hutao.Server.Extension;
using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Model.Passport;
using Snap.Hutao.Server.Option;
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

        HutaoUser newUser = new() { UserName = passport.UserName };
        IdentityResult result = await userManager.CreateAsync(newUser, passport.Password).ConfigureAwait(false);

        if (!result.Succeeded)
        {
            StringBuilder messageBuilder = new();

            foreach (IdentityError error in result.Errors)
            {
                messageBuilder.AppendLine($"[{error.Code}]: {error.Description}");
            }

            return new(false, $"注册失败:{messageBuilder}", ServerKeys.ServerPassportServiceInternalException);
        }

        TokenResponse tokenResponse = await CreateTokenResponseAsync(newUser, deviceInfo).ConfigureAwait(false);

        if (await IsFirstRegistrationAsync(passport.UserName).ConfigureAwait(false))
        {
            await RecordFirstRegistrationAsync(newUser, passport.UserName).ConfigureAwait(false);
            await userManager.UpdateAsync(newUser).ConfigureAwait(false);
            return new(true, "注册成功，首次注册获赠 3 天胡桃云权限", ServerKeys.ServerPassportRegisterSucceedFirstTime, tokenResponse);
        }

        return new(true, "注册成功", ServerKeys.ServerPassportRegisterSucceed, tokenResponse);
    }

    public async Task<PassportResult> ResetPasswordAsync(Passport passport, DeviceInfo? deviceInfo)
    {
        if (await userManager.FindByNameAsync(passport.UserName).ConfigureAwait(false) is { } user)
        {
            if (await userManager.CheckPasswordAsync(user, passport.Password).ConfigureAwait(false))
            {
                return new(false, "新密码不能与旧密码相同", ServerKeys.ServerPassportResetPasswordTheSamePassword);
            }

            await userManager.RemovePasswordAsync(user).ConfigureAwait(false);
            await userManager.AddPasswordAsync(user, passport.Password).ConfigureAwait(false);

            TokenResponse tokenResponse = await CreateTokenResponseAsync(user, deviceInfo).ConfigureAwait(false);
            return new(true, "新密码设置成功", ServerKeys.ServerPassportResetPasswordSucceed, tokenResponse);
        }

        return new(false, "该邮箱尚未注册", ServerKeys.ServerPassportServiceEmailHasNotRegistered);
    }

    public async Task<PassportResult> ResetUsernameAsync(Passport passport, DeviceInfo? deviceInfo)
    {
        if (await userManager.FindByNameAsync(passport.NewUserName).ConfigureAwait(false) is not null)
        {
            return new(false, "邮箱已被注册", ServerKeys.ServerPassportServiceEmailHasRegistered);
        }

        if (await userManager.FindByNameAsync(passport.UserName).ConfigureAwait(false) is { } user)
        {
            await userManager.SetUserNameAsync(user, passport.NewUserName).ConfigureAwait(false);

            if (!await appDbContext.RegistrationRecords.AnyAsync(r => r.UserName == passport.NewUserName).ConfigureAwait(false))
            {
                await appDbContext.RegistrationRecords.AddAndSaveAsync(new() { UserName = passport.NewUserName }).ConfigureAwait(false);
            }

            TokenResponse tokenResponse = await CreateTokenResponseAsync(user, deviceInfo).ConfigureAwait(false);
            return new(true, "邮箱修改成功", ServerKeys.ServerPassportResetUserNameSucceed, tokenResponse);
        }

        return new(false, "该邮箱尚未注册", ServerKeys.ServerPassportServiceEmailHasNotRegistered);
    }

    public async Task<PassportResult> LoginAsync(Passport passport, DeviceInfo? deviceInfo)
    {
        if (await userManager.FindByNameAsync(passport.UserName).ConfigureAwait(false) is { } user)
        {
            if (await userManager.CheckPasswordAsync(user, passport.Password).ConfigureAwait(false))
            {
                TokenResponse tokenResponse = await CreateTokenResponseAsync(user, deviceInfo).ConfigureAwait(false);
                return new(true, "登录成功", ServerKeys.ServerPassportLoginSucceed, tokenResponse);
            }
        }

        return new(false, "邮箱或密码不正确", ServerKeys.ServerPassportUserNameOrPasswordIncorrect);
    }

    public async Task<PassportResult> CancelAsync(Passport passport)
    {
        if (await userManager.FindByNameAsync(passport.UserName).ConfigureAwait(false) is { } user)
        {
            if (await userManager.CheckPasswordAsync(user, passport.Password).ConfigureAwait(false))
            {
                await userManager.DeleteAsync(user).ConfigureAwait(false);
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
        RefreshToken? refreshToken = await appDbContext.RefreshTokens
            .Include(rt => rt.User)
            .FirstOrDefaultAsync(rt => rt.Token == refreshTokenValue)
            .ConfigureAwait(false);

        if (refreshToken is null || refreshToken.ExpiresAt <= DateTime.UtcNow)
        {
            return default;
        }

        await appDbContext.RefreshTokens.RemoveAndSaveAsync(refreshToken).ConfigureAwait(false);
        return await CreateTokenResponseAsync(refreshToken);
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
        return CreateTokenResponseAsync(user.Id, deviceInfo);
    }

    public async Task<TokenResponse> CreateTokenResponseAsync(int userId, DeviceInfo? deviceInfo)
    {
        string accessToken = CreateAccessToken(userId, deviceInfo);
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

    internal async Task<bool> RegisterGithubAsync(string email, OAuthBindIdentity binding)
    {
        using var transaction = await appDbContext.Database.BeginTransactionAsync().ConfigureAwait(false);
        HutaoUser user = new() { UserName = email, Email = email, EmailConfirmed = true };
        IdentityResult result = await userManager.CreateAsync(user).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            return false;
        }

        if (await IsFirstRegistrationAsync(email).ConfigureAwait(false))
        {
            await RecordFirstRegistrationAsync(user, email).ConfigureAwait(false);
            result = await userManager.UpdateAsync(user).ConfigureAwait(false);
            if (!result.Succeeded)
            {
                return false;
            }
        }

        binding.UserId = user.Id;
        await appDbContext.OAuthBindIdentities.AddAndSaveAsync(binding).ConfigureAwait(false);
        await transaction.CommitAsync().ConfigureAwait(false);
        return true;
    }

    private static unsafe string GenerateRefreshToken()
    {
        Span<byte> randomBytes = stackalloc byte[64];
        RandomNumberGenerator.Create().GetBytes(randomBytes);
        return Convert.ToBase64String(randomBytes);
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

    private string CreateAccessToken(int userId, DeviceInfo? deviceInfo)
    {
        JwtSecurityTokenHandler handler = new();
        ClaimsIdentity claimsIdentity = new ClaimsIdentity([
            new(PassportClaimTypes.UserId, userId.ToString()),
        ]);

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