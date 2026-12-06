// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.GachaLog.WebExport;
using Snap.Hutao.Server.Option;
using Snap.Hutao.Server.Service.GachaLog.WebExport;
using StackExchange.Redis;
using Xunit;

namespace Snap.Hutao.Server.Tests;

public sealed class RedisExportTests
{
    [ExportIntegrationFact("HUTAO_EXPORT_TEST_REDIS")]
    public async Task ConcurrentSendsReserveOnceAndConcurrentVerificationsConsumeOnce()
    {
        using RedisExportVerificationStore store = CreateStore();
        string email = Unique();
        string ip = Unique();
        string requestId = Unique();
        int[] sends = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => store.ReserveSendAsync(email, ip, requestId, "synthetic-hash", Identity)));
        Assert.Single(sends, retry => retry == 0);
        Assert.All(sends.Where(retry => retry != 0), retry => Assert.InRange(retry, 1, 60));
        await store.ActivateCodeAsync(requestId);
        ExportIdentity?[] attempts = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => store.ConsumeCodeAsync(requestId, "synthetic-hash", ip)));
        Assert.Single(attempts.OfType<ExportIdentity>());
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_REDIS")]
    public async Task CodeExpiresAndFiveErrorsInvalidateIt()
    {
        using RedisExportVerificationStore store = CreateStore();
        using ConnectionMultiplexer connection = await ConnectAsync();
        string requestId = Unique();
        string ip = Unique();
        Assert.Equal(0, await store.ReserveSendAsync(Unique(), ip, requestId, "synthetic-hash", Identity));
        // A pending SMTP send cannot be verified.
        Assert.Null(await store.ConsumeCodeAsync(requestId, "synthetic-hash", ip));
        await store.ActivateCodeAsync(requestId);
        for (int index = 0; index < 5; index++) Assert.Null(await store.ConsumeCodeAsync(requestId, "wrong", ip));
        Assert.Null(await store.ConsumeCodeAsync(requestId, "synthetic-hash", ip));
        requestId = Unique();
        ip = Unique();
        Assert.Equal(0, await store.ReserveSendAsync(Unique(), ip, requestId, "synthetic-hash", Identity));
        await store.ActivateCodeAsync(requestId);
        await connection.GetDatabase(15).KeyExpireAsync("{gacha-web-export}:code:" + requestId, TimeSpan.FromMilliseconds(50));
        await Task.Delay(150);
        Assert.Null(await store.ConsumeCodeAsync(requestId, "synthetic-hash", ip));
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_REDIS")]
    public async Task ResendReplacesOldCodeAndOldCancellationCannotDeleteReplacement()
    {
        using RedisExportVerificationStore store = CreateStore();
        using ConnectionMultiplexer connection = await ConnectAsync();
        string email = Unique();
        string ip = Unique();
        string first = Unique();
        string second = Unique();
        Assert.Equal(0, await store.ReserveSendAsync(email, ip, first, "first", Identity));
        await store.ActivateCodeAsync(first);
        await DeleteCooldownAsync(connection, email);
        Assert.Equal(0, await store.ReserveSendAsync(email, ip, second, "second", Identity));
        await store.ActivateCodeAsync(second);
        await store.CancelCodeAsync(first);
        Assert.Null(await store.ConsumeCodeAsync(first, "first", ip));
        Assert.Equal(Identity, await store.ConsumeCodeAsync(second, "second", ip));
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_REDIS")]
    public async Task EmailAndIpSendLimitsAndIpVerificationLimitAreEnforced()
    {
        using RedisExportVerificationStore store = CreateStore();
        using ConnectionMultiplexer connection = await ConnectAsync();
        string email = Unique();
        string ip = Unique();
        for (int index = 0; index < 5; index++)
        {
            Assert.Equal(0, await store.ReserveSendAsync(email, ip, Unique(), "hash", Identity));
            await DeleteCooldownAsync(connection, email);
        }

        Assert.True(await store.ReserveSendAsync(email, ip, Unique(), "hash", Identity) > 60);
        ip = Unique();
        for (int index = 0; index < 20; index++) Assert.Equal(0, await store.ReserveSendAsync(Unique(), ip, Unique(), "hash", Identity));
        Assert.True(await store.ReserveSendAsync(Unique(), ip, Unique(), "hash", Identity) > 60);
        ip = Unique();
        for (int index = 0; index < 10; index++) Assert.Null(await store.ConsumeCodeAsync(Unique(), "wrong", ip));
        Assert.Equal(429, (await Assert.ThrowsAsync<WebExportException>(() => store.ConsumeCodeAsync(Unique(), "wrong", ip))).StatusCode);
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_REDIS")]
    public async Task SessionsExpireAndLogoutRevokesOnlyTheSelectedCredential()
    {
        using RedisExportVerificationStore store = CreateStore();
        using ConnectionMultiplexer connection = await ConnectAsync();
        string first = ExportSecurity.Hash(Unique());
        string second = ExportSecurity.Hash(Unique());
        await store.SaveSessionAsync(first, Identity);
        await store.SaveSessionAsync(second, Identity);
        Assert.Equal(Identity, await store.GetSessionAsync(first));
        await store.DeleteSessionAsync(first);
        Assert.Null(await store.GetSessionAsync(first));
        Assert.Equal(Identity, await store.GetSessionAsync(second));
        await connection.GetDatabase(15).KeyExpireAsync("{gacha-web-export}:session:" + second, TimeSpan.FromMilliseconds(50));
        await Task.Delay(150);
        Assert.Null(await store.GetSessionAsync(second));
    }

    private static ExportIdentity Identity => new(123, "TEST@EXAMPLE.COM");

    private static string Unique() => ExportSecurity.CreateToken();

    private static RedisExportVerificationStore CreateStore() => new(new AppOptions { RedisAddress = Environment.GetEnvironmentVariable("HUTAO_EXPORT_TEST_REDIS")! });

    private static Task<ConnectionMultiplexer> ConnectAsync() => ConnectionMultiplexer.ConnectAsync(Environment.GetEnvironmentVariable("HUTAO_EXPORT_TEST_REDIS")!);

    private static Task<bool> DeleteCooldownAsync(ConnectionMultiplexer connection, string email) => connection.GetDatabase(15).KeyDeleteAsync("{gacha-web-export}:cooldown:" + ExportSecurity.Hash(email));
}
