// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.Github;
using Snap.Hutao.Server.Option;

namespace Snap.Hutao.Server.Service.Github;

// Transient
public class GithubApiService
{
    private readonly GithubOptions githubOptions;
    private readonly HttpClient httpClient;

    public GithubApiService(IServiceProvider serviceProvider)
    {
        githubOptions = serviceProvider.GetRequiredService<AppOptions>().Github;
        httpClient = serviceProvider.GetRequiredService<HttpClient>();
    }

    public async ValueTask<Artifacts?> GetArtifactsAsync(string artifactsUrl)
    {
        using (HttpRequestMessage requestMessage = new(HttpMethod.Get, artifactsUrl))
        {
            requestMessage.Headers.Add("Accept", "application/vnd.github.v3+json");
            requestMessage.Headers.UserAgent.ParseAdd("Snap Hutao Server/1.0");
            requestMessage.Headers.Authorization = new("Bearer", githubOptions.Token);

            using (HttpResponseMessage responseMessage = await httpClient.SendAsync(requestMessage).ConfigureAwait(false))
            {
                if (!responseMessage.IsSuccessStatusCode)
                {
                    return default;
                }

                return await responseMessage.Content.ReadFromJsonAsync<Artifacts>();
            }
        }
    }

    public async ValueTask<GithubUserResponse?> GetUserInfoByAccessTokenAsync(string accessToken)
    {
        using (HttpRequestMessage requestMessage = new(HttpMethod.Get, "https://api.github.com/user"))
        {
            requestMessage.Headers.Accept.Add(new("application/vnd.github+json"));
            requestMessage.Headers.UserAgent.ParseAdd("Snap Hutao Server/1.0");
            requestMessage.Headers.Authorization = new("Bearer", accessToken);

            using (HttpResponseMessage responseMessage = await httpClient.SendAsync(requestMessage).ConfigureAwait(false))
            {
                if (!responseMessage.IsSuccessStatusCode)
                {
                    return default;
                }

                return await responseMessage.Content.ReadFromJsonAsync<GithubUserResponse>().ConfigureAwait(false);
            }
        }
    }

    public async ValueTask<string?> GetVerifiedPrimaryEmailAsync(string accessToken)
    {
        for (int page = 1; ; page++)
        {
            using HttpRequestMessage requestMessage = new(HttpMethod.Get, $"https://api.github.com/user/emails?per_page=100&page={page}");
            requestMessage.Headers.Accept.Add(new("application/vnd.github+json"));
            requestMessage.Headers.UserAgent.ParseAdd("Snap Hutao Server/1.0");
            requestMessage.Headers.Authorization = new("Bearer", accessToken);

            using HttpResponseMessage responseMessage = await httpClient.SendAsync(requestMessage).ConfigureAwait(false);
            if (!responseMessage.IsSuccessStatusCode)
            {
                return null;
            }

            List<GithubEmailAddress>? emailAddresses = await responseMessage.Content.ReadFromJsonAsync<List<GithubEmailAddress>>().ConfigureAwait(false);
            if (emailAddresses?.Find(address => address.Primary) is { } primary)
            {
                return primary.Verified ? primary.Email : null;
            }

            if (emailAddresses?.Count is not 100)
            {
                return null;
            }
        }
    }

    public Task<GithubAccessTokenResponse?> GetAccessTokenByRefreshTokenAsync(string refreshToken)
    {
        return GetAccessTokenCoreAsync(new()
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken,
        });
    }

    public Task<GithubAccessTokenResponse?> GetAccessTokenByCodeAsync(string code, string codeVerifier)
    {
        return GetAccessTokenCoreAsync(new()
        {
            ["code"] = code,
            ["code_verifier"] = codeVerifier,
        });
    }

    private async Task<GithubAccessTokenResponse?> GetAccessTokenCoreAsync(Dictionary<string, string> parameters)
    {
        parameters["client_id"] = githubOptions.ClientId;
        parameters["client_secret"] = githubOptions.ClientSecret;

        using HttpRequestMessage requestMessage = new(HttpMethod.Post, "https://github.com/login/oauth/access_token");
        requestMessage.Headers.Accept.Add(new("application/json"));
        requestMessage.Content = new FormUrlEncodedContent(parameters);

        using HttpResponseMessage responseMessage = await httpClient.SendAsync(requestMessage).ConfigureAwait(false);
        if (!responseMessage.IsSuccessStatusCode)
        {
            return null;
        }

        return await responseMessage.Content.ReadFromJsonAsync<GithubAccessTokenResponse>().ConfigureAwait(false);
    }
}
