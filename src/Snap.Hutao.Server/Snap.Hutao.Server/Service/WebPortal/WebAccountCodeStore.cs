// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.WebPortal;
using Snap.Hutao.Server.Option;
using Snap.Hutao.Server.Service.Authorization;
using StackExchange.Redis;
using System.Globalization;
using System.Security.Cryptography;

namespace Snap.Hutao.Server.Service.WebPortal;

public sealed class WebAccountCodeStore
{
    public const int ResendSeconds = 60;
    public const int LifetimeMinutes = 10;

    private const string CountScript = """
        local count = redis.call('INCR', KEYS[1])
        if count == 1 then redis.call('EXPIRE', KEYS[1], ARGV[1]) end
        return count
        """;

    private const string ReserveScript = """
        local cooldown = redis.call('TTL', KEYS[1])
        if cooldown > 0 then return cooldown end
        if tonumber(redis.call('GET', KEYS[2]) or '0') >= 5 then return math.max(1, redis.call('TTL', KEYS[2])) end
        if tonumber(redis.call('GET', KEYS[3]) or '0') >= 20 then return math.max(1, redis.call('TTL', KEYS[3])) end
        for i = 2, 3 do
            if redis.call('INCR', KEYS[i]) == 1 then redis.call('EXPIRE', KEYS[i], 3600) end
        end
        redis.call('SET', KEYS[1], '1', 'EX', ARGV[4])
        redis.call('SET', KEYS[4], ARGV[1], 'EX', ARGV[3])
        redis.call('HSET', KEYS[5], 'code', ARGV[2], 'attempts', 0)
        redis.call('EXPIRE', KEYS[5], ARGV[3])
        return 0
        """;

    private const string ConsumeScript = """
        if tonumber(redis.call('GET', KEYS[1]) or '0') >= 10 then return -1 end
        if redis.call('INCR', KEYS[1]) == 1 then redis.call('EXPIRE', KEYS[1], 60) end
        local valid = 1
        for i = 2, #KEYS, 2 do
            local id = ARGV[i - 1]
            local hash = redis.call('HGET', KEYS[i + 1], 'code')
            if redis.call('GET', KEYS[i]) ~= id or not hash then
                valid = 0
            elseif hash ~= ARGV[i] then
                valid = 0
                if redis.call('HINCRBY', KEYS[i + 1], 'attempts', 1) >= 5 then
                    redis.call('DEL', KEYS[i], KEYS[i + 1])
                end
            end
        end
        if valid == 1 then
            for i = 2, #KEYS do redis.call('DEL', KEYS[i]) end
        end
        return valid
        """;

    private readonly RedisWebPortalStore portalStore;
    private readonly byte[] hashKey;
    private readonly string prefix;

    public WebAccountCodeStore(RedisWebPortalStore portalStore, AppOptions options)
        : this(portalStore, options, "{hutao-web-account}:")
    {
    }

    internal WebAccountCodeStore(RedisWebPortalStore portalStore, AppOptions options, string prefix)
    {
        this.portalStore = portalStore;
        this.prefix = prefix;
        hashKey = HMACSHA256.HashData(options.GetJwtSecurityKey().Key, "hutao-web-account-code"u8);
    }

    internal async Task<int> ReserveAsync(WebAccountCodePurpose purpose, string email, string ip, string scope, string requestId, string code)
    {
        IDatabase redis = await portalStore.GetDatabaseAsync().ConfigureAwait(false);
        string emailHash = Hash(email);
        string ratePrefix = RatePrefix(purpose);
        RedisResult result = await redis.ScriptEvaluateAsync(ReserveScript,
            [prefix + "cooldown:" + purpose + ":" + emailHash, ratePrefix + "mail:" + emailHash, ratePrefix + "send:" + Hash(ip), ActiveKey(scope), CodeKey(requestId)],
            [requestId, CodeHash(requestId, code), LifetimeMinutes * 60, ResendSeconds]).ConfigureAwait(false);
        return (int)result;
    }

    internal async Task<int> ConsumeAsync(WebAccountCodePurpose purpose, string ip, params (WebEmailCode Verification, string Scope)[] proofs)
    {
        RedisKey[] keys = new RedisKey[1 + (proofs.Length * 2)];
        RedisValue[] values = new RedisValue[proofs.Length * 2];
        keys[0] = RatePrefix(purpose) + "verify:" + Hash(ip);
        for (int i = 0; i < proofs.Length; i++)
        {
            (WebEmailCode proof, string scope) = proofs[i];
            int offset = i * 2;
            keys[offset + 1] = ActiveKey(scope);
            keys[offset + 2] = CodeKey(proof.RequestId);
            values[offset] = proof.RequestId;
            values[offset + 1] = CodeHash(proof.RequestId, proof.Code);
        }

        IDatabase redis = await portalStore.GetDatabaseAsync().ConfigureAwait(false);
        return (int)await redis.ScriptEvaluateAsync(ConsumeScript, keys, values).ConfigureAwait(false);
    }

    internal async Task<bool> IsCurrentAsync(string scope, string requestId)
    {
        IDatabase redis = await portalStore.GetDatabaseAsync().ConfigureAwait(false);
        return await redis.StringGetAsync(ActiveKey(scope)).ConfigureAwait(false) == requestId
            && await redis.KeyExistsAsync(CodeKey(requestId)).ConfigureAwait(false);
    }

    internal async Task CancelAsync(string requestId)
    {
        IDatabase redis = await portalStore.GetDatabaseAsync().ConfigureAwait(false);
        await redis.KeyDeleteAsync(CodeKey(requestId)).ConfigureAwait(false);
    }

    internal async Task<bool> IsRequestRateLimitedAsync(WebAccountCodePurpose purpose, string ip)
    {
        return await CountAsync(RatePrefix(purpose) + "request:" + Hash(ip), 60).ConfigureAwait(false) > 30;
    }

    internal async Task<bool> IsPasswordChangeRateLimitedAsync(int userId)
    {
        return await CountAsync(prefix + "password:" + userId.ToString(CultureInfo.InvariantCulture), 900).ConfigureAwait(false) > 10;
    }

    internal async Task ClearDesktopCodesAsync(string oldName, string newName)
    {
        IDatabase redis = await portalStore.GetDatabaseAsync().ConfigureAwait(false);
        await redis.KeyDeleteAsync(PassportVerificationService.GetEmailCodeKeys(oldName, newName)).ConfigureAwait(false);
    }

    private static string Hash(string value)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }

    private string RatePrefix(WebAccountCodePurpose purpose)
    {
        string category = purpose switch
        {
            WebAccountCodePurpose.ResetPassword => "recovery:",
            WebAccountCodePurpose.Register => "register:",
            _ => "profile:",
        };
        return prefix + category;
    }

    private string ActiveKey(string scope)
    {
        return prefix + "active:" + Hash(scope);
    }

    private string CodeKey(string requestId)
    {
        return prefix + "code:" + requestId;
    }

    private string CodeHash(string requestId, string code)
    {
        return Convert.ToHexString(HMACSHA256.HashData(hashKey, Encoding.UTF8.GetBytes(requestId + ":" + code)));
    }

    private async Task<long> CountAsync(string key, int seconds)
    {
        IDatabase redis = await portalStore.GetDatabaseAsync().ConfigureAwait(false);
        return (long)await redis.ScriptEvaluateAsync(CountScript, [key], [seconds]).ConfigureAwait(false);
    }
}
