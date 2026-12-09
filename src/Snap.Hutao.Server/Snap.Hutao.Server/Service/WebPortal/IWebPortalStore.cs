// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Authentication;

namespace Snap.Hutao.Server.Service.WebPortal;

public interface IWebPortalStore
{
    Task<string> StoreAsync(AuthenticationTicket ticket);

    Task<AuthenticationTicket?> RetrieveAsync(string key);

    Task RemoveAsync(string key);

    Task<bool> IsIpRateLimitedAsync(string ip, bool github);

    Task<bool> IsAccountRateLimitedAsync(string normalizedUserName);

    Task StoreGithubChallengeAsync(string state, string browserSecret, WebGithubChallenge challenge);

    Task<WebGithubChallenge?> ReadGithubChallengeAsync(string state, string browserSecret);

    Task<WebGithubChallenge?> ConsumeGithubChallengeAsync(string state, string browserSecret);
}
