// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Authentication;
using Snap.Hutao.Server.Option;
using Snap.Hutao.Server.Service.WebPortal;
using System.Security.Claims;
using Xunit;

namespace Snap.Hutao.Server.Tests;

public sealed class RedisWebPortalTests
{
    [ExportIntegrationFact("HUTAO_EXPORT_TEST_REDIS")]
    public async Task SharedRedisRevokesTicketsAndConsumesEachBoundChallengeOnce()
    {
        AppOptions options = new() { RedisAddress = Environment.GetEnvironmentVariable("HUTAO_EXPORT_TEST_REDIS")! };
        var protection = new EphemeralDataProtectionProvider();
        using RedisWebPortalStore first = new(options, protection);
        using RedisWebPortalStore second = new(options, protection);

        AuthenticationTicket ticket = new(
            new ClaimsPrincipal(new ClaimsIdentity([new(ClaimTypes.NameIdentifier, "fixture-account")], WebPortalAuthentication.Scheme)),
            new() { ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(2) },
            WebPortalAuthentication.Scheme);
        string key = await first.StoreAsync(ticket);
        try
        {
            AuthenticationTicket loaded = Assert.IsType<AuthenticationTicket>(await second.RetrieveAsync(key));
            Assert.Equal("fixture-account", loaded.Principal.FindFirst(ClaimTypes.NameIdentifier)?.Value);
        }
        finally
        {
            await second.RemoveAsync(key);
        }

        Assert.Null(await first.RetrieveAsync(key));

        string source = Guid.NewGuid().ToString("N");
        for (int count = 0; count < 30; count++)
        {
            Assert.False(await first.IsIpRateLimitedAsync(source, "discord"));
        }

        Assert.True(await second.IsIpRateLimitedAsync(source, "discord"));
        Assert.False(await second.IsIpRateLimitedAsync(source, "github"));
        Assert.False(await second.IsIpRateLimitedAsync(source, "password"));
        await AssertProtectedLinkAsync(first, second, WebPortalSignIn.GithubLinkState, "github");
        await AssertProtectedLinkAsync(first, second, WebPortalSignIn.DiscordLinkState, "discord");
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_REDIS")]
    public async Task DiscordPasswordConfirmationHasIndependentIpAndAccountLimits()
    {
        AppOptions options = new() { RedisAddress = Environment.GetEnvironmentVariable("HUTAO_EXPORT_TEST_REDIS")! };
        using RedisWebPortalStore store = new(options, new EphemeralDataProtectionProvider());
        string source = Guid.NewGuid().ToString("N");
        foreach (string scope in new[] { "password", "discord-link" })
        {
            for (int i = 0; i < 30; i++)
            {
                Assert.False(await store.IsIpRateLimitedAsync(source, scope));
            }

            Assert.True(await store.IsIpRateLimitedAsync(source, scope));
            for (int i = 0; i < 15; i++)
            {
                Assert.False(await store.IsAccountRateLimitedAsync(source, scope));
            }

            Assert.True(await store.IsAccountRateLimitedAsync(source, scope));
        }

        Assert.False(await store.IsIpRateLimitedAsync(source, "discord"));
        Assert.False(await store.IsIpRateLimitedAsync(source, "github"));
    }

    private static async Task AssertProtectedLinkAsync(RedisWebPortalStore first, RedisWebPortalStore second, string state, string provider)
    {
        string browser = Guid.NewGuid().ToString("N");
        await first.StoreOAuthChallengeAsync(state, browser, new()
        {
            Destination = "/account/",
            PasswordLink = new()
            {
                Email = "fixture@example.com",
                RequestId = "fixture-request",
                CredentialVersion = "fixture-version",
                Identity = new() { UserId = 1, ProviderId = "fixture-node", DisplayName = "fixture", RefreshToken = "fixture-refresh-secret" },
            },
        });
        Assert.Null(await second.ReadOAuthChallengeAsync(state, "wrong-browser"));
        string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(state + "/" + browser)));
        var database = await first.GetDatabaseAsync();
        string? stored = await database.StringGetAsync("hutao-web:" + provider + ":" + hash);
        Assert.NotNull(stored);
        Assert.DoesNotContain("fixture-refresh-secret", stored);
        var pending = await second.ReadOAuthChallengeAsync(state, browser);
        Assert.Equal("fixture-refresh-secret", pending?.PasswordLink?.Identity.RefreshToken);
        Assert.Null(await second.ConsumeOAuthChallengeAsync(state, "wrong-browser"));
        WebOAuthChallenge?[] results = await Task.WhenAll(
            first.ConsumeOAuthChallengeAsync(state, browser), second.ConsumeOAuthChallengeAsync(state, browser));
        Assert.Equal("/account/", Assert.Single(results.OfType<WebOAuthChallenge>()).Destination);
        Assert.Null(await first.ReadOAuthChallengeAsync(state, browser));
    }
}
