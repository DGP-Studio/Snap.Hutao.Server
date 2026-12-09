// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging.Abstractions;
using Snap.Hutao.Server.Option;
using Snap.Hutao.Server.Service;
using Snap.Hutao.Server.Service.WebPortal;
using StackExchange.Redis;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace Snap.Hutao.Server.Tests;

public sealed class WebAccountCodeDeliveryTests
{
    [Fact]
    public void DedicatedSmtpAppliesOnlyToWebRegistration()
    {
        AppOptions options = new() { Smtp = new() { Server = "shared.example", UserName = "shared@example.org", Password = "fixture" } };
        MailService shared = new(null!, options, NullLogger<MailService>.Instance);
        Assert.Same(options.Smtp, shared.GetWebAccountSmtp(WebAccountCodePurpose.Register));

        options.WebRegistrationSmtp = new() { Server = "signup.example", UserName = "signup@example.org", Password = "fixture" };
        MailService isolated = new(null!, options, NullLogger<MailService>.Instance);
        foreach (WebAccountCodePurpose purpose in Enum.GetValues<WebAccountCodePurpose>())
        {
            Assert.Same(purpose == WebAccountCodePurpose.Register ? options.WebRegistrationSmtp : options.Smtp, isolated.GetWebAccountSmtp(purpose));
        }
    }

    [Theory]
    [InlineData("", "signup@example.org", "fixture")]
    [InlineData("signup.example", " ", "fixture")]
    [InlineData("signup.example", "signup@example.org", "")]
    public async Task PartialRegistrationSmtpRefusesDeliveryWithoutUsingRecoveryCredentials(string server, string userName, string password)
    {
        AppOptions options = new()
        {
            Smtp = new(),
            WebRegistrationSmtp = new() { Server = server, UserName = userName, Password = password },
        };
        MailService mailer = new(null!, options, NullLogger<MailService>.Instance);
        await Assert.ThrowsAsync<InvalidOperationException>(() => mailer.SendWebAccountCodeAsync(
            "test@example.org", "12345678", WebAccountCodePurpose.Register, false, CancellationToken.None));
        Assert.Same(options.Smtp, mailer.GetWebAccountSmtp(WebAccountCodePurpose.ResetPassword));
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_REDIS")]
    public async Task ProfileAndRecoveryHaveIndependentDestinationAndIpQuotas()
    {
        await using WebAccountRedisNamespace cache = new();
        AppOptions options = Options(cache);
        using RedisWebPortalStore portalStore = new(options, new EphemeralDataProtectionProvider());
        WebAccountCodeStore codes = new(portalStore, options, cache.Prefix);
        IDatabase redis = await portalStore.GetDatabaseAsync();
        const string Email = "NEW-PROFILE@EXAMPLE.COM";
        const string Ip = "192.0.2.25";
        const string Scope = "profile-and-recovery-fixture";
        const string Code = "12345678";
        string cooldown = cache.Prefix + "cooldown:ChangeEmailNew:" + Hash(Email);
        for (int attempt = 0; attempt < 5; attempt++)
        {
            Assert.Equal(0, await codes.ReserveAsync(WebAccountCodePurpose.ChangeEmailNew, Email, Ip, Scope, Guid.NewGuid().ToString("N"), Code));
            await redis.KeyDeleteAsync(cooldown);
        }

        Assert.True(await codes.ReserveAsync(WebAccountCodePurpose.ChangeEmailNew, Email, Ip, Scope, Guid.NewGuid().ToString("N"), Code) > 0);
        await redis.StringSetAsync(cache.Prefix + "profile:send:" + Hash(Ip), 20, TimeSpan.FromHours(1));
        await redis.StringSetAsync(cache.Prefix + "profile:request:" + Hash(Ip), 30, TimeSpan.FromMinutes(1));
        Assert.True(await codes.IsRequestRateLimitedAsync(WebAccountCodePurpose.ChangeEmailNew, Ip));
        Assert.False(await codes.IsRequestRateLimitedAsync(WebAccountCodePurpose.ResetPassword, Ip));
        Assert.Equal(0, await codes.ReserveAsync(WebAccountCodePurpose.ResetPassword, Email, Ip, "recovery-fixture", Guid.NewGuid().ToString("N"), Code));
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_REDIS")]
    public async Task FullDeliveryQueueLeavesPreviousCodeAndResendAllowanceAvailable()
    {
        await using WebAccountRedisNamespace cache = new();
        AppOptions options = Options(cache);
        using RedisWebPortalStore portalStore = new(options, new EphemeralDataProtectionProvider());
        WebAccountCodeStore codes = new(portalStore, options, cache.Prefix);
        using WebAccountCodeDelivery delivery = new(codes, new UnusedMailer(), NullLogger<WebAccountCodeDelivery>.Instance);
        IDatabase redis = await portalStore.GetDatabaseAsync();

        const string Email = "OWNER@EXAMPLE.COM";
        const string Ip = "192.0.2.30";
        const string Scope = "recovery-fixture";
        const string Code = "12345678";
        string original = Guid.NewGuid().ToString("N");
        Assert.Equal(0, await codes.ReserveAsync(WebAccountCodePurpose.ResetPassword, Email, Ip, Scope, original, Code));
        string cooldown = cache.Prefix + "cooldown:ResetPassword:" + Hash(Email);
        await redis.KeyDeleteAsync(cooldown);

        // Keep the worker stopped so the pending queue stays full.
        for (int index = 0; index < WebAccountCodeDelivery.Capacity; index++)
        {
            string distinct = $"QUEUE-{index}@EXAMPLE.COM";
            Assert.Equal(0, await delivery.QueueAsync(WebAccountCodePurpose.VerifyEmail, distinct, $"queue-{index}",
                distinct, Code, distinct, Guid.NewGuid().ToString("N"), chinese: false));
        }

        string refused = Guid.NewGuid().ToString("N");
        Assert.Null(await delivery.QueueAsync(WebAccountCodePurpose.ResetPassword, Email, Ip, Email, Code, Scope, refused, chinese: false));
        Assert.True(await codes.IsCurrentAsync(Scope, original));
        Assert.False(await codes.IsCurrentAsync(Scope, refused));
        Assert.False(await redis.KeyExistsAsync(cooldown));
        Assert.Equal(1, (int)await redis.StringGetAsync(cache.Prefix + "recovery:mail:" + Hash(Email)));
        Assert.Equal(1, (int)await redis.StringGetAsync(cache.Prefix + "recovery:send:" + Hash(Ip)));
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_REDIS")]
    public async Task RegistrationQueueDoesNotUseRecoverySlots()
    {
        await using WebAccountRedisNamespace cache = new();
        AppOptions options = Options(cache);
        using RedisWebPortalStore portalStore = new(options, new EphemeralDataProtectionProvider());
        WebAccountCodeStore codes = new(portalStore, options, cache.Prefix);
        using WebAccountCodeDelivery delivery = new(codes, new UnusedMailer(), NullLogger<WebAccountCodeDelivery>.Instance);
        for (int index = 0; index < WebAccountCodeDelivery.RegistrationCapacity; index++)
        {
            string email = $"REGISTER-{index}@EXAMPLE.COM";
            Assert.Equal(0, await delivery.QueueAsync(WebAccountCodePurpose.Register, email, $"ip-{index}", email,
                "12345678", email, Guid.NewGuid().ToString("N"), false));
        }

        const string Address = "fixture@example.com";
        Assert.Null(await delivery.QueueAsync(WebAccountCodePurpose.Register, Address, "ip", Address, "12345678", Address, Guid.NewGuid().ToString("N"), false));
        Assert.Equal(0, await delivery.QueueAsync(WebAccountCodePurpose.ResetPassword, Address, "ip", Address, "12345678", Address, Guid.NewGuid().ToString("N"), false));
    }

    private static AppOptions Options(WebAccountRedisNamespace cache)
    {
        return new() { RedisAddress = cache.ConnectionString, JwtRaw = new string('X', 64) };
    }

    private static string Hash(string value)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }

    private sealed class UnusedMailer : IWebAccountCodeMailer
    {
        public Task SendWebAccountCodeAsync(string address, string code, WebAccountCodePurpose purpose, bool chinese, CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("The worker should not start in this test.");
        }
    }
}
