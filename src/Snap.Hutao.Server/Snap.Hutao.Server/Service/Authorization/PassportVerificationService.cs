// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Option;
using StackExchange.Redis;
using System.Security.Cryptography;

namespace Snap.Hutao.Server.Service.Authorization;

// Scoped
public sealed class PassportVerificationService : IPassportRegistrationVerification, IDisposable
{
    public const string ResetPassword = "ResetPassword";
    public const string CancelRegistration = "CancelRegistration";
    public const string Registration = "Registration";
    public const string ResetUserName = "ResetUsername";
    public const string ResetUserNameNew = "ResetUsernameNew";

    private const int ExpireThresholdSeconds = 15 * 60;
    private const int RegenerateThresholdSeconds = 60;

    private readonly ConnectionMultiplexer redis;

    public PassportVerificationService(AppOptions appOptions, ILogger<PassportVerificationService> logger)
    {
        string redisAddress = appOptions.RedisAddress;
        this.redis = ConnectionMultiplexer.Connect(redisAddress);
    }

    public void Dispose()
    {
        redis.Dispose();
    }

    // This method will remove verification code if new one can regenerate.
    public bool TryGetNonExpiredVerifyCode(string normalizedUserName, string key, out string? code)
    {
        IDatabase db = this.redis.GetDatabase(15);

        string? redisCode = db.StringGet($"{normalizedUserName}.{key}");
        if (redisCode is null)
        {
            code = default;
            return false;
        }

        if (db.StringGet($"{normalizedUserName}.{key}.regenerate") != RedisValue.EmptyString)
        {
            db.KeyDelete($"{normalizedUserName}.{key}");
            code = default;
            return false;
        }

        code = redisCode;
        return true;
    }

    public string GenerateVerifyCode(string normalizedUserName, string key)
    {
        string code = RandomNumberGenerator.GetString("ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789", 8);
        IDatabase db = this.redis.GetDatabase(15);

        db.StringSet($"{normalizedUserName}.{key}", code, TimeSpan.FromSeconds(ExpireThresholdSeconds));
        db.StringSet($"{normalizedUserName}.{key}.regenerate", RedisValue.EmptyString, TimeSpan.FromSeconds(RegenerateThresholdSeconds));
        return code;
    }

    public void RemoveVerifyCode(string normalizedUserName, string key)
    {
        IDatabase db = this.redis.GetDatabase(15);

        db.KeyDelete($"{normalizedUserName}.{key}");
        db.KeyDelete($"{normalizedUserName}.{key}.regenerate");
    }

    public Task InvalidateEmailCodesAsync(string oldNormalizedName, string newNormalizedName)
    {
        IDatabase db = redis.GetDatabase(15);
        return db.KeyDeleteAsync(GetEmailCodeKeys(oldNormalizedName, newNormalizedName));
    }

    public bool TryValidateVerifyCode(string normalizedUserName, string key, string code)
    {
        return ConsumeCode(normalizedUserName, key, code).Execute();
    }

    public Task<bool> TryConsumeRegistrationCodeAsync(string normalizedUserName, string code)
    {
        return ConsumeCode(normalizedUserName, Registration, code).ExecuteAsync();
    }

    internal static RedisKey[] GetEmailCodeKeys(string oldNormalizedName, string newNormalizedName)
    {
        string[] purposes = [ResetPassword, CancelRegistration, Registration, ResetUserName, ResetUserNameNew];
        return [.. from address in new[] { oldNormalizedName, newNormalizedName }
                    from purpose in purposes
                    from suffix in new[] { string.Empty, ".regenerate" }
                    select (RedisKey)$"{address}.{purpose}{suffix}"];
    }

    private ITransaction ConsumeCode(string normalizedUserName, string key, string code)
    {
        string redisKey = $"{normalizedUserName}.{key}";
        ITransaction transaction = redis.GetDatabase(15).CreateTransaction();
        _ = transaction.AddCondition(Condition.StringEqual(redisKey, code.ToUpperInvariant()));
        _ = transaction.KeyDeleteAsync(redisKey);
        _ = transaction.KeyDeleteAsync($"{redisKey}.regenerate");
        return transaction;
    }
}
