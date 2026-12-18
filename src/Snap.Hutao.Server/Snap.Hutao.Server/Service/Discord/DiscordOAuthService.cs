// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.WebUtilities;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Option;
using Snap.Hutao.Server.Service.OAuth;
using Snap.Hutao.Server.Service.WebPortal;
using System.Globalization;
using System.Net.Mail;

namespace Snap.Hutao.Server.Service.Discord;

internal sealed class DiscordOAuthService(HttpClient http, AppOptions options, WebOAuthAccounts accounts)
{
    internal const string Issuer = "https://discord.com";

    private readonly DiscordOAuthOptions config = options.DiscordOAuth;

    internal static string AuthorizationUrl(DiscordOAuthOptions config, string state, string challenge)
    {
        return QueryHelpers.AddQueryString(Issuer + "/oauth2/authorize", new Dictionary<string, string?>
        {
            ["client_id"] = config.ClientId,
            ["response_type"] = "code",
            ["redirect_uri"] = config.RedirectUri,
            ["scope"] = "identify email",
            ["state"] = state,
            ["code_challenge"] = challenge,
            ["code_challenge_method"] = "S256",
        });
    }

    internal async Task<(HutaoUser? User, WebOAuthPasswordLink? Link, string? Error, string? RequestEmailFor)> AuthenticateWebAsync(
        string code, string verifier, CancellationToken cancellationToken)
    {
        var remote = await GetVerifiedIdentityAsync(code, verifier, cancellationToken).ConfigureAwait(false);
        if (remote.Identity is null)
        {
            return (null, null, remote.Error, null);
        }

        var owner = await accounts.FindOwnerAsync(OAuthProviderKind.Discord, remote.Identity.ProviderId, remote.Identity.DisplayName).ConfigureAwait(false);
        if (owner.Found)
        {
            return (owner.User, null, owner.User is null ? "failed" : null, null);
        }

        var result = await accounts.RegisterOrLinkAsync(remote.Identity, remote.Email!).ConfigureAwait(false);
        return (result.User, result.Link, result.Error, null);
    }

    internal async Task<string> BindWebAsync(string code, string verifier, HutaoUser user, CancellationToken cancellationToken)
    {
        var remote = await GetVerifiedIdentityAsync(code, verifier, cancellationToken).ConfigureAwait(false);
        return remote.Identity is null ? remote.Error! : await accounts.BindDiscordAsync(user, remote.Identity).ConfigureAwait(false);
    }

    private async Task<(OAuthBindIdentity? Identity, string? Email, string? Error)> GetVerifiedIdentityAsync(
        string code, string verifier, CancellationToken cancellationToken)
    {
        if (!config.Configured)
        {
            return (null, null, "failed");
        }

        using FormUrlEncodedContent form = new(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["client_id"] = config.ClientId,
            ["client_secret"] = config.ClientSecret,
            ["redirect_uri"] = config.RedirectUri,
            ["code"] = code,
            ["code_verifier"] = verifier,
        });
        using var exchange = await http.PostAsync(Issuer + "/api/oauth2/token", form, cancellationToken).ConfigureAwait(false);
        exchange.EnsureSuccessStatusCode();
        var token = await exchange.Content.ReadFromJsonAsync<TokenResponse>(cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(token?.AccessToken) || !string.Equals(token.TokenType, "Bearer", StringComparison.OrdinalIgnoreCase))
        {
            return (null, null, "failed");
        }

        using HttpRequestMessage request = new(HttpMethod.Get, Issuer + "/api/v10/users/@me");
        request.Headers.Authorization = new("Bearer", token.AccessToken);
        using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var user = await response.Content.ReadFromJsonAsync<DiscordUser>(cancellationToken).ConfigureAwait(false);
        if (user is null || !ulong.TryParse(user.Id, NumberStyles.None, CultureInfo.InvariantCulture, out ulong id)
            || id == 0 || user.Id != id.ToString(CultureInfo.InvariantCulture) || string.IsNullOrWhiteSpace(user.Username))
        {
            return (null, null, "failed");
        }

        if (user.Verified is not true || string.IsNullOrWhiteSpace(user.Email) || user.Email.Length > 254
            || !new EmailAddressAttribute().IsValid(user.Email) || !MailAddress.TryCreate(user.Email, out var address)
            || address.Address != user.Email)
        {
            return (null, null, "emailRequired");
        }

        return (new OAuthBindIdentity
        {
            ProviderKind = OAuthProviderKind.Discord,
            ProviderId = user.Id,
            DisplayName = user.Username,
            CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            RefreshToken = string.Empty,
        }, user.Email, null);
    }

    private sealed class TokenResponse
    {
        [JsonPropertyName("access_token")]
        public string? AccessToken { get; init; }

        [JsonPropertyName("token_type")]
        public string? TokenType { get; init; }
    }

    private sealed class DiscordUser
    {
        public string? Id { get; init; }

        public string? Username { get; init; }

        public string? Email { get; init; }

        public bool? Verified { get; init; }
    }
}
