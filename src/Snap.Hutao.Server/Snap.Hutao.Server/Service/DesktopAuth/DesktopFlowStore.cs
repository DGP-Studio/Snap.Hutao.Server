// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Service.WebPortal;
using StackExchange.Redis;

namespace Snap.Hutao.Server.Service.DesktopAuth;

public sealed class DesktopFlowStore
{
    private const string Prefix = "{hutao-desktop-auth}:";
    private const string RateLimitScript = """
        local count = redis.call('INCR', KEYS[1])
        if count == 1 then redis.call('EXPIRE', KEYS[1], 60) end
        return count
        """;

    private readonly RedisWebPortalStore portalStore;
    private readonly string prefix;

    public DesktopFlowStore(RedisWebPortalStore portalStore)
        : this(portalStore, Prefix)
    {
    }

    internal DesktopFlowStore(RedisWebPortalStore portalStore, string prefix)
    {
        this.portalStore = portalStore;
        this.prefix = prefix;
    }

    internal static TimeSpan Lifetime { get; } = TimeSpan.FromMinutes(10);

    internal static CookieOptions BrowserCookie
    {
        get
        {
            return new() { HttpOnly = true, Secure = true, SameSite = SameSiteMode.Lax, Path = "/", Expires = DateTimeOffset.UtcNow.Add(Lifetime) };
        }
    }

    internal static string CookieName(string requestId)
    {
        return "__Host-HutaoDesktop-" + requestId;
    }

    internal async Task<bool> IsRateLimitedAsync(string operation, string ip)
    {
        IDatabase database = await portalStore.GetDatabaseAsync().ConfigureAwait(false);
        long count = (long)await database.ScriptEvaluateAsync(
            RateLimitScript, [prefix + operation + ":" + DesktopProtocol.Hash(ip)], []).ConfigureAwait(false);

        return count > 60;
    }

    internal async Task StoreAsync(string requestId, string browserSecret, DesktopChallenge challenge)
    {
        IDatabase database = await portalStore.GetDatabaseAsync().ConfigureAwait(false);
        await database.StringSetAsync(Key(requestId, browserSecret), JsonSerializer.Serialize(challenge), Lifetime).ConfigureAwait(false);
    }

    internal async Task<DesktopChallenge?> ReadAsync(string requestId, string browserSecret, bool consume = false)
    {
        IDatabase database = await portalStore.GetDatabaseAsync().ConfigureAwait(false);
        RedisKey key = Key(requestId, browserSecret);
        string? value = consume
            ? await database.StringGetDeleteAsync(key).ConfigureAwait(false)
            : await database.StringGetAsync(key).ConfigureAwait(false);

        return value is null ? null : JsonSerializer.Deserialize<DesktopChallenge>(value);
    }

    private string Key(string requestId, string browserSecret)
    {
        return prefix + "request:" + DesktopProtocol.Hash(requestId + "/" + browserSecret);
    }
}
