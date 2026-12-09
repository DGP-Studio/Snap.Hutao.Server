// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.WebUtilities;
using Snap.Hutao.Server.Option;
using StackExchange.Redis;
using System.Security.Cryptography;

namespace Snap.Hutao.Server.Service.WebPortal;

public sealed class RedisWebPortalStore : IWebPortalStore, IDisposable
{
    private const string Prefix = "hutao-web:";
    private const string CountAttempt = """
        local count = redis.call('INCR', KEYS[1])
        if count == 1 then redis.call('EXPIRE', KEYS[1], ARGV[1]) end
        return count
        """;

    private readonly Lazy<Task<ConnectionMultiplexer>> connection;

    public RedisWebPortalStore(AppOptions options)
    {
        connection = new(() =>
        {
            ConfigurationOptions redis = ConfigurationOptions.Parse(options.RedisAddress);
            redis.AbortOnConnectFail = false;
            return ConnectionMultiplexer.ConnectAsync(redis);
        });
    }

    public async Task<string> StoreAsync(AuthenticationTicket ticket)
    {
        string key = Prefix + "ticket:" + WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        IDatabase database = await GetDatabaseAsync().ConfigureAwait(false);
        await database.StringSetAsync(key, TicketSerializer.Default.Serialize(ticket), Expiry(ticket)).ConfigureAwait(false);
        return key;
    }

    public async Task<AuthenticationTicket?> RetrieveAsync(string key)
    {
        IDatabase database = await GetDatabaseAsync().ConfigureAwait(false);
        byte[]? value = await database.StringGetAsync(key).ConfigureAwait(false);
        return value is null ? null : TicketSerializer.Default.Deserialize(value);
    }

    public async Task RemoveAsync(string key)
    {
        IDatabase database = await GetDatabaseAsync().ConfigureAwait(false);
        await database.KeyDeleteAsync(key).ConfigureAwait(false);
    }

    public async Task<bool> IsIpRateLimitedAsync(string ip, bool github)
    {
        string scope = github ? "github" : "password";
        return await CountAsync(scope + ":ip:" + Hash(ip), 60).ConfigureAwait(false) > 30;
    }

    public async Task<bool> IsAccountRateLimitedAsync(string normalizedUserName)
    {
        return await CountAsync("password:account:" + Hash(normalizedUserName), 900).ConfigureAwait(false) > 15;
    }

    public async Task StoreGithubChallengeAsync(string state, string browserSecret, WebGithubChallenge challenge)
    {
        IDatabase database = await GetDatabaseAsync().ConfigureAwait(false);
        await database.StringSetAsync(GithubKey(state, browserSecret), JsonSerializer.Serialize(challenge), TimeSpan.FromMinutes(10)).ConfigureAwait(false);
    }

    public async Task<WebGithubChallenge?> ReadGithubChallengeAsync(string state, string browserSecret)
    {
        IDatabase database = await GetDatabaseAsync().ConfigureAwait(false);
        string? value = await database.StringGetAsync(GithubKey(state, browserSecret)).ConfigureAwait(false);
        return value is null ? null : JsonSerializer.Deserialize<WebGithubChallenge>(value);
    }

    public async Task<WebGithubChallenge?> ConsumeGithubChallengeAsync(string state, string browserSecret)
    {
        IDatabase database = await GetDatabaseAsync().ConfigureAwait(false);
        string? value = await database.StringGetDeleteAsync(GithubKey(state, browserSecret)).ConfigureAwait(false);
        return value is null ? null : JsonSerializer.Deserialize<WebGithubChallenge>(value);
    }

    public void Dispose()
    {
        if (connection.IsValueCreated)
        {
            _ = connection.Value.ContinueWith(
                static task =>
                {
                    if (task.IsCompletedSuccessfully)
                    {
                        task.Result.Dispose();
                    }
                },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }

    internal async Task<IDatabase> GetDatabaseAsync()
    {
        ConnectionMultiplexer redis = await connection.Value.ConfigureAwait(false);
        return redis.GetDatabase(15);
    }

    private static string GithubKey(string state, string browserSecret)
    {
        return Prefix + "github:" + Hash(state + "/" + browserSecret);
    }

    private static string Hash(string value)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }

    private static TimeSpan Expiry(AuthenticationTicket ticket)
    {
        return ticket.Properties.ExpiresUtc is { } expiry && expiry > DateTimeOffset.UtcNow
            ? expiry - DateTimeOffset.UtcNow
            : TimeSpan.FromSeconds(1);
    }

    private async Task<long> CountAsync(string key, int seconds)
    {
        IDatabase database = await GetDatabaseAsync().ConfigureAwait(false);
        return (long)await database.ScriptEvaluateAsync(CountAttempt, [Prefix + key], [seconds]).ConfigureAwait(false);
    }
}
