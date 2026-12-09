// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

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
        using RedisWebPortalStore first = new(options);
        using RedisWebPortalStore second = new(options);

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

        string state = Guid.NewGuid().ToString("N");
        string browser = Guid.NewGuid().ToString("N");
        await first.StoreGithubChallengeAsync(state, browser, new()
        {
            Destination = "/account/",
            PasswordLink = new()
            {
                Email = "fixture@example.com",
                RequestId = "fixture-request",
                CredentialVersion = "fixture-version",
                Identity = new() { UserId = 1, ProviderId = "fixture-node", DisplayName = "fixture", RefreshToken = string.Empty },
            },
        });
        Assert.Null(await second.ReadGithubChallengeAsync(state, "wrong-browser"));
        var pending = await second.ReadGithubChallengeAsync(state, browser);
        Assert.Equal("fixture-node", pending?.PasswordLink?.Identity.ProviderId);
        Assert.Null(await second.ConsumeGithubChallengeAsync(state, "wrong-browser"));
        WebGithubChallenge?[] results = await Task.WhenAll(
            first.ConsumeGithubChallengeAsync(state, browser), second.ConsumeGithubChallengeAsync(state, browser));
        Assert.Equal("/account/", Assert.Single(results.OfType<WebGithubChallenge>()).Destination);
        Assert.Null(await first.ReadGithubChallengeAsync(state, browser));
    }
}
