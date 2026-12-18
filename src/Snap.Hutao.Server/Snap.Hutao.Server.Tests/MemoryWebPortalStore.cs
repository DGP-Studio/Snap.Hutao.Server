// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Authentication;
using Snap.Hutao.Server.Service.WebPortal;
using System.Collections.Concurrent;

namespace Snap.Hutao.Server.Tests;

internal sealed class MemoryWebPortalStore : IWebPortalStore
{
    private readonly ConcurrentDictionary<string, AuthenticationTicket> tickets = new();
    private readonly ConcurrentDictionary<(string State, string Browser), WebOAuthChallenge> challenges = new();

    public bool IpRateLimited { get; set; }

    public string? LimitedIpScope { get; set; }

    public string? LimitedAccountScope { get; set; }

    public int AccountAttempts { get; private set; }

    public Task<string> StoreAsync(AuthenticationTicket ticket)
    {
        string key = Guid.NewGuid().ToString("N");
        tickets[key] = ticket;
        return Task.FromResult(key);
    }

    public Task<AuthenticationTicket?> RetrieveAsync(string key)
    {
        return Task.FromResult(tickets.GetValueOrDefault(key));
    }

    public Task RemoveAsync(string key)
    {
        tickets.TryRemove(key, out _);
        return Task.CompletedTask;
    }

    public Task<bool> IsIpRateLimitedAsync(string ip, string scope)
    {
        return Task.FromResult(IpRateLimited || scope == LimitedIpScope);
    }

    public Task<bool> IsAccountRateLimitedAsync(string normalizedUserName, string scope)
    {
        AccountAttempts++;
        return Task.FromResult(scope == LimitedAccountScope);
    }

    public Task StoreOAuthChallengeAsync(string state, string browserSecret, WebOAuthChallenge challenge)
    {
        challenges[(state, browserSecret)] = challenge;
        return Task.CompletedTask;
    }

    public Task<WebOAuthChallenge?> ReadOAuthChallengeAsync(string state, string browserSecret)
    {
        return Task.FromResult(challenges.GetValueOrDefault((state, browserSecret)));
    }

    public Task<WebOAuthChallenge?> ConsumeOAuthChallengeAsync(string state, string browserSecret)
    {
        challenges.TryRemove((state, browserSecret), out WebOAuthChallenge? challenge);
        return Task.FromResult(challenge);
    }
}
