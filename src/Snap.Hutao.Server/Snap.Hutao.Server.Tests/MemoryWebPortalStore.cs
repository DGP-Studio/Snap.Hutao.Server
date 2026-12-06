// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Authentication;
using Snap.Hutao.Server.Service.WebPortal;
using System.Collections.Concurrent;

namespace Snap.Hutao.Server.Tests;

internal sealed class MemoryWebPortalStore : IWebPortalStore
{
    private readonly ConcurrentDictionary<string, AuthenticationTicket> tickets = new();
    private readonly ConcurrentDictionary<(string State, string Browser), WebGithubChallenge> challenges = new();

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

    public Task<bool> IsRateLimitedAsync(string ip, string? normalizedUserName)
    {
        return Task.FromResult(false);
    }

    public Task StoreGithubChallengeAsync(string state, string browserSecret, WebGithubChallenge challenge)
    {
        challenges[(state, browserSecret)] = challenge;
        return Task.CompletedTask;
    }

    public Task<WebGithubChallenge?> ConsumeGithubChallengeAsync(string state, string browserSecret)
    {
        challenges.TryRemove((state, browserSecret), out WebGithubChallenge? challenge);
        return Task.FromResult(challenge);
    }
}
