// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Authentication;

namespace Snap.Hutao.Server.Service.WebPortal;

public interface IWebPortalStore
{
    Task<string> StoreAsync(AuthenticationTicket ticket);

    Task<AuthenticationTicket?> RetrieveAsync(string key);

    Task RemoveAsync(string key);

    Task<bool> IsIpRateLimitedAsync(string ip, string scope);

    Task<bool> IsAccountRateLimitedAsync(string normalizedUserName, string scope);

    Task StoreOAuthChallengeAsync(string state, string browserSecret, WebOAuthChallenge challenge);

    Task<WebOAuthChallenge?> ReadOAuthChallengeAsync(string state, string browserSecret);

    Task<WebOAuthChallenge?> ConsumeOAuthChallengeAsync(string state, string browserSecret);
}
