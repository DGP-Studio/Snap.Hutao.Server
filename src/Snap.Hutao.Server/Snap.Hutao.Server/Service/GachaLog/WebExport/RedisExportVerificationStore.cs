// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.GachaLog.WebExport;
using Snap.Hutao.Server.Model.Response;
using Snap.Hutao.Server.Option;
using StackExchange.Redis;

namespace Snap.Hutao.Server.Service.GachaLog.WebExport;

public sealed class RedisExportVerificationStore : IExportVerificationStore, IDisposable
{
    public const int CodeLifetimeSeconds = 600;
    public const int SessionLifetimeSeconds = 900;

    private const string Prefix = "{gacha-web-export}:";
    private const string ReserveScript = """
        local cooldown = redis.call('TTL', KEYS[1])
        if cooldown > 0 then return cooldown end
        if tonumber(redis.call('GET', KEYS[2]) or '0') >= 5 then return math.max(1, redis.call('TTL', KEYS[2])) end
        if tonumber(redis.call('GET', KEYS[3]) or '0') >= 20 then return math.max(1, redis.call('TTL', KEYS[3])) end
        for i = 2, 3 do
            if redis.call('INCR', KEYS[i]) == 1 then redis.call('EXPIRE', KEYS[i], 3600) end
        end
        local old = redis.call('GET', KEYS[4])
        if old then redis.call('DEL', ARGV[5] .. old) end
        redis.call('SET', KEYS[1], '1', 'EX', 60)
        redis.call('SET', KEYS[4], ARGV[1], 'EX', ARGV[4])
        redis.call('HSET', KEYS[5], 'code', ARGV[2], 'identity', ARGV[3], 'attempts', 0, 'active', KEYS[4], 'ready', 0)
        redis.call('EXPIRE', KEYS[5], ARGV[4])
        return 0
        """;

    private const string ConsumeScript = """
        if tonumber(redis.call('GET', KEYS[2]) or '0') >= 10 then return '-rate-limited' end
        if redis.call('INCR', KEYS[2]) == 1 then redis.call('EXPIRE', KEYS[2], 60) end
        local active = redis.call('HGET', KEYS[1], 'active')
        if not active or redis.call('HGET', KEYS[1], 'ready') ~= '1' or redis.call('GET', active) ~= ARGV[1] then return '' end
        if redis.call('HGET', KEYS[1], 'code') ~= ARGV[2] then
            if redis.call('HINCRBY', KEYS[1], 'attempts', 1) >= 5 then redis.call('DEL', KEYS[1]) end
            return ''
        end
        local identity = redis.call('HGET', KEYS[1], 'identity')
        redis.call('DEL', KEYS[1], active)
        return identity
        """;

    private const string ActivateScript = """
        if redis.call('EXISTS', KEYS[1]) == 1 then redis.call('HSET', KEYS[1], 'ready', 1) end
        return 0
        """;

    private const string CancelScript = """
        local active = redis.call('HGET', KEYS[1], 'active')
        if active and redis.call('GET', active) == ARGV[1] then redis.call('DEL', active) end
        redis.call('DEL', KEYS[1])
        return 0
        """;

    private readonly Lazy<ConnectionMultiplexer> connection;

    public RedisExportVerificationStore(AppOptions options)
    {
        connection = new(() => ConnectionMultiplexer.Connect(options.RedisAddress));
    }

    private IDatabase Database => connection.Value.GetDatabase(15);

    public async Task<int> ReserveSendAsync(string normalizedEmail, string ip, string requestId, string codeHash, ExportIdentity? identity)
    {
        string emailHash = ExportSecurity.Hash(normalizedEmail);
        RedisResult result = await Database.ScriptEvaluateAsync(ReserveScript,
            [Prefix + "cooldown:" + emailHash, Prefix + "email-rate:" + emailHash, Prefix + "send-rate:" + ExportSecurity.Hash(ip), Prefix + "active:" + emailHash, Prefix + "code:" + requestId],
            [requestId, codeHash, identity is null ? string.Empty : JsonSerializer.Serialize(identity), CodeLifetimeSeconds, Prefix + "code:"]).ConfigureAwait(false);
        return (int)result;
    }

    public async Task ActivateCodeAsync(string requestId)
    {
        await Database.ScriptEvaluateAsync(ActivateScript, [Prefix + "code:" + requestId]).ConfigureAwait(false);
    }

    public async Task CancelCodeAsync(string requestId)
    {
        await Database.ScriptEvaluateAsync(CancelScript, [Prefix + "code:" + requestId], [requestId]).ConfigureAwait(false);
    }

    public async Task<ExportIdentity?> ConsumeCodeAsync(string requestId, string codeHash, string ip)
    {
        string? result = (string?)await Database.ScriptEvaluateAsync(ConsumeScript,
            [Prefix + "code:" + requestId, Prefix + "verify-rate:" + ExportSecurity.Hash(ip)], [requestId, codeHash]).ConfigureAwait(false);
        if (result == "-rate-limited")
        {
            throw new WebExportException(429, ReturnCode.RequestTooFrequently, "验证请求过于频繁，请稍后重试。", 60);
        }

        return string.IsNullOrEmpty(result) ? null : JsonSerializer.Deserialize<ExportIdentity>(result);
    }

    public async Task SaveSessionAsync(string tokenHash, ExportIdentity identity)
    {
        await Database.StringSetAsync(Prefix + "session:" + tokenHash, JsonSerializer.Serialize(identity), TimeSpan.FromSeconds(SessionLifetimeSeconds)).ConfigureAwait(false);
    }

    public async Task<ExportIdentity?> GetSessionAsync(string tokenHash)
    {
        string? value = await Database.StringGetAsync(Prefix + "session:" + tokenHash).ConfigureAwait(false);
        return value is null ? null : JsonSerializer.Deserialize<ExportIdentity>(value);
    }

    public async Task DeleteSessionAsync(string tokenHash)
    {
        await Database.KeyDeleteAsync(Prefix + "session:" + tokenHash).ConfigureAwait(false);
    }

    public void Dispose()
    {
        if (connection.IsValueCreated)
        {
            connection.Value.Dispose();
        }
    }
}
