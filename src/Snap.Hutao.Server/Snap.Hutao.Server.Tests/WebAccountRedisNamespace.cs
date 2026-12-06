// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using StackExchange.Redis;

namespace Snap.Hutao.Server.Tests;

internal sealed class WebAccountRedisNamespace : IAsyncDisposable
{
    public string ConnectionString { get; } = Environment.GetEnvironmentVariable("HUTAO_EXPORT_TEST_REDIS")!;

    public string Prefix { get; } = $"{{hutao-web-account-test-{Guid.NewGuid():N}}}:";

    public async ValueTask DisposeAsync()
    {
        using ConnectionMultiplexer redis = await ConnectionMultiplexer.ConnectAsync(ConnectionString);
        IDatabase database = redis.GetDatabase(15);
        foreach (System.Net.EndPoint endpoint in redis.GetEndPoints())
        {
            IServer server = redis.GetServer(endpoint);
            await foreach (RedisKey key in server.KeysAsync(database.Database, Prefix + "*"))
            {
                await database.KeyDeleteAsync(key);
            }
        }
    }
}
