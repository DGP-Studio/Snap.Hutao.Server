// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.WebUtilities;
using Snap.Hutao.Server.Core;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Option;
using Snap.Hutao.Server.Service.Discord;
using Snap.Hutao.Server.Service.Github;
using Snap.Hutao.Server.Service.OAuth;
using Snap.Hutao.Server.Service.Turnstile;
using System.Security.Cryptography;

namespace Snap.Hutao.Server.Service.WebPortal;

public sealed class WebPortalSignIn
{
    internal const string GithubLinkState = "password-link-v2";
    internal const string DiscordLinkState = "discord.password-link-v2";

    private const string PasswordScope = "password";
    private const string ProfilePath = "/account/profile/";

    private static readonly PasswordHasher<HutaoUser> DummyHasher = new();
    private static readonly HutaoUser DummyUser = new();
    private static readonly string DummyHash = DummyHasher.HashPassword(DummyUser, RandomSecret());

    private readonly IWebPortalStore store;
    private readonly UserManager<HutaoUser> users;
    private readonly IServiceProvider services;
    private readonly AppOptions options;
    private readonly TurnstileService turnstile;

    public WebPortalSignIn(IWebPortalStore store, UserManager<HutaoUser> users, IServiceProvider services, AppOptions options, TurnstileService turnstile)
    {
        this.store = store;
        this.users = users;
        this.services = services;
        this.options = options;
        this.turnstile = turnstile;
    }

    internal bool DiscordConfigured => options.DiscordOAuth.Configured;

    internal bool GithubConfigured => !string.IsNullOrWhiteSpace(options.Github?.ClientId) && !string.IsNullOrWhiteSpace(options.Github.ClientSecret);

    public static bool IsGithubWebState(string? state)
    {
        return state?.StartsWith("web.", StringComparison.Ordinal) == true;
    }

    public async Task<int> SignInWithPasswordAsync(HttpContext context, string userName, string password, string? token, bool maintainerOnly)
    {
        string name = userName.Trim();
        if (await store.IsIpRateLimitedAsync(GetClientIp(context), PasswordScope).ConfigureAwait(false))
        {
            return StatusCodes.Status429TooManyRequests;
        }

        if (!await turnstile.VerifyAsync(token, TurnstileService.LoginAction, context.RequestAborted).ConfigureAwait(false))
        {
            return StatusCodes.Status400BadRequest;
        }

        if (await store.IsAccountRateLimitedAsync(users.NormalizeName(name) ?? string.Empty, PasswordScope).ConfigureAwait(false))
        {
            return StatusCodes.Status429TooManyRequests;
        }

        HutaoUser? user = await users.FindByNameAsync(name).ConfigureAwait(false);
        if (user?.PasswordHash is null)
        {
            _ = DummyHasher.VerifyHashedPassword(DummyUser, DummyHash, password);
            return StatusCodes.Status401Unauthorized;
        }

        if (!await users.CheckPasswordAsync(user, password).ConfigureAwait(false) || (maintainerOnly && !user.IsMaintainer))
        {
            return StatusCodes.Status401Unauthorized;
        }

        await WebPortalAuthentication.SignInAsync(context, user).ConfigureAwait(false);
        return StatusCodes.Status204NoContent;
    }

    public Task<(int Status, string? Url)> StartOAuthAsync(HttpContext context, OAuthProviderKind kind, string? returnTo)
    {
        return StartOAuthAsync(context, kind, WebPortalRoutes.GetDestination(returnTo), bindingSession: null);
    }

    public Task<(int Status, string? Url)> StartBindingAsync(HttpContext context, OAuthProviderKind kind)
    {
        return WebPortalAuthentication.GetSessionBinding(context.User) is { } bindingSession
            ? StartOAuthAsync(context, kind, ProfilePath, bindingSession)
            : Task.FromResult<(int Status, string? Url)>((StatusCodes.Status401Unauthorized, null));
    }

    public async Task<string> CompleteOAuthAsync(HttpContext context, OAuthProviderKind kind, string state, string? code, string? error)
    {
        var provider = Provider.For(kind);
        bool binding = state.StartsWith(provider.BindingPrefix, StringComparison.Ordinal);
        string prefix = binding ? provider.BindingPrefix : provider.StatePrefix;
        string? browserSecret = context.Request.Cookies[provider.Cookie];
        if (!state.StartsWith(prefix, StringComparison.Ordinal) || state.Length != prefix.Length + 43 || browserSecret?.Length != 43
            || await store.ConsumeOAuthChallengeAsync(state, browserSecret).ConfigureAwait(false) is not { } flow)
        {
            return binding ? BindingResult(provider, "expired") : QueryHelpers.AddQueryString(provider.FailurePath, "oauth", "expired");
        }

        context.Response.Cookies.Delete(provider.Cookie, OAuthCookieOptions());
        if (binding)
        {
            return await CompleteBindingAsync(context, provider, flow, code, error).ConfigureAwait(false);
        }

        string failurePage = QueryHelpers.AddQueryString(provider.FailurePath, "returnTo", flow.Destination);
        if (error == "access_denied")
        {
            return QueryHelpers.AddQueryString(failurePage, "oauth", "cancelled");
        }

        if (error is not null || string.IsNullOrEmpty(code) || code.Length > 512)
        {
            return QueryHelpers.AddQueryString(failurePage, "oauth", "failed");
        }

        HutaoUser? user;
        try
        {
            var result = provider.IsDiscord
                ? await services.GetRequiredService<DiscordOAuthService>().AuthenticateWebAsync(code, flow.Verifier, context.RequestAborted).ConfigureAwait(false)
                : await services.GetRequiredService<GithubService>().AuthenticateWebAsync(code, flow.Verifier, flow.EmailScopeNodeId).ConfigureAwait(false);
            if (result.RequestEmailFor is { } nodeId)
            {
                var next = await StartOAuthAsync(context, kind, flow.Destination, bindingSession: null, emailScopeNodeId: nodeId).ConfigureAwait(false);
                return next.Url ?? QueryHelpers.AddQueryString(failurePage, "oauth", "failed");
            }

            if (result.Link is { } link)
            {
                string secret = RandomSecret();
                await store.StoreOAuthChallengeAsync(provider.LinkState, secret, new() { Destination = flow.Destination, PasswordLink = link }).ConfigureAwait(false);
                CookieOptions cookie = OAuthCookieOptions();
                cookie.MaxAge = TimeSpan.FromMinutes(10);
                context.Response.Cookies.Append(provider.LinkCookie, secret, cookie);
                return QueryHelpers.AddQueryString("/" + provider.Name + "-link/", "returnTo", flow.Destination);
            }

            if (result.Error is { } failure)
            {
                return QueryHelpers.AddQueryString(failurePage, "oauth", failure);
            }

            user = result.User;
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or TaskCanceledException)
        {
            return QueryHelpers.AddQueryString(failurePage, "oauth", "failed");
        }

        if (user is null)
        {
            return QueryHelpers.AddQueryString(failurePage, "oauth", "failed");
        }

        await WebPortalAuthentication.SignInAsync(context, user).ConfigureAwait(false);
        return flow.Destination;
    }

    internal async Task<WebOAuthPasswordLink?> ReadPasswordLinkAsync(HttpContext context, OAuthProviderKind kind)
    {
        var provider = Provider.For(kind);
        return context.Request.Cookies[provider.LinkCookie] is { Length: 43 } secret
            ? (await store.ReadOAuthChallengeAsync(provider.LinkState, secret).ConfigureAwait(false))?.PasswordLink
            : null;
    }

    internal async Task<(string? Url, int Status, string? Error)> ConfirmPasswordLinkAsync(HttpContext context, OAuthProviderKind kind, Model.WebPortal.WebOAuthLinkConfirmation request)
    {
        var provider = Provider.For(kind);
        if (context.Request.Cookies[provider.LinkCookie] is not { Length: 43 } secret
            || await ReadPasswordLinkAsync(context, kind).ConfigureAwait(false) is not { } link || link.Identity.ProviderKind != kind || link.RequestId != request.RequestId)
        {
            return (null, 410, "oauthExpired");
        }

        // Keep GitHub on the existing password counters, including attempts made before an upgrade.
        string scope = provider.IsDiscord ? "discord-link" : PasswordScope;
        if (await store.IsIpRateLimitedAsync(GetClientIp(context), scope).ConfigureAwait(false)
            || await store.IsAccountRateLimitedAsync(users.NormalizeName(link.Email), scope).ConfigureAwait(false))
        {
            return (null, 429, "rateLimited");
        }

        if (!await turnstile.VerifyAsync(request.TurnstileToken, TurnstileService.LoginAction, context.RequestAborted).ConfigureAwait(false))
        {
            return (null, 400, "captchaFailed");
        }

        HutaoUser? account = await users.FindByNameAsync(link.Email).ConfigureAwait(false);
        if (account?.Id != link.Identity.UserId || account.PasswordHash is null
            || users.PasswordHasher.VerifyHashedPassword(account, account.PasswordHash, request.Password) == PasswordVerificationResult.Failed)
        {
            return (null, 401, "invalidLogin");
        }

        var flow = await store.ConsumeOAuthChallengeAsync(provider.LinkState, secret).ConfigureAwait(false);
        context.Response.Cookies.Delete(provider.LinkCookie, OAuthCookieOptions());
        if (flow?.PasswordLink is not { } confirmed || confirmed.Identity.ProviderKind != kind || confirmed.RequestId != request.RequestId
            || await services.GetRequiredService<WebOAuthAccounts>().CompletePasswordLinkAsync(confirmed).ConfigureAwait(false) is not { } user)
        {
            return (null, 410, "oauthExpired");
        }

        await WebPortalAuthentication.SignInAsync(context, user).ConfigureAwait(false);
        return (flow.Destination, 200, null);
    }

    private static string RandomSecret()
    {
        return WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
    }

    private static CookieOptions OAuthCookieOptions()
    {
        return new()
        {
            Path = "/",
            Secure = true,
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
        };
    }

    private static string BindingResult(Provider provider, string result)
    {
        return QueryHelpers.AddQueryString(ProfilePath, provider.Name, result);
    }

    private async Task<(int Status, string? Url)> StartOAuthAsync(HttpContext context, OAuthProviderKind kind, string destination, string? bindingSession, string? emailScopeNodeId = null)
    {
        var provider = Provider.For(kind);
        if (provider.IsDiscord ? !DiscordConfigured : !GithubConfigured)
        {
            return (StatusCodes.Status503ServiceUnavailable, null);
        }

        if (await store.IsIpRateLimitedAsync(GetClientIp(context), provider.Name).ConfigureAwait(false))
        {
            return (StatusCodes.Status429TooManyRequests, null);
        }

        string state = (bindingSession is null ? provider.StatePrefix : provider.BindingPrefix) + RandomSecret();
        string browserSecret = RandomSecret();
        string verifier = RandomSecret();
        await store.StoreOAuthChallengeAsync(state, browserSecret, new()
        {
            Verifier = verifier,
            Destination = destination,
            BindingSession = bindingSession,
            EmailScopeNodeId = emailScopeNodeId,
        }).ConfigureAwait(false);

        CookieOptions cookie = OAuthCookieOptions();
        cookie.MaxAge = TimeSpan.FromMinutes(10);
        context.Response.Cookies.Append(provider.Cookie, browserSecret, cookie);
        string challenge = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        string url = provider.IsDiscord
            ? DiscordOAuthService.AuthorizationUrl(options.DiscordOAuth, state, challenge)
            : await services.GetRequiredService<GithubService>().RequestAuthUrlAsync(state, challenge, register: emailScopeNodeId is not null).ConfigureAwait(false);
        return (StatusCodes.Status200OK, url);
    }

    private async Task<string> CompleteBindingAsync(HttpContext context, Provider provider, WebOAuthChallenge flow, string? code, string? error)
    {
        AuthenticateResult session = await context.AuthenticateAsync(WebPortalAuthentication.Scheme).ConfigureAwait(false);
        if (!session.Succeeded || flow.BindingSession is null
            || !string.Equals(flow.BindingSession, WebPortalAuthentication.GetSessionBinding(session.Principal), StringComparison.Ordinal))
        {
            return BindingResult(provider, "expired");
        }

        if (error == "access_denied")
        {
            return BindingResult(provider, "cancelled");
        }

        if (error is not null || string.IsNullOrEmpty(code) || code.Length > 512)
        {
            return BindingResult(provider, "failed");
        }

        try
        {
            var user = WebPortalAuthentication.CurrentUser(context);
            if (provider.IsDiscord)
            {
                string status = await services.GetRequiredService<DiscordOAuthService>().BindWebAsync(code, flow.Verifier, user, context.RequestAborted).ConfigureAwait(false);
                return BindingResult(provider, status);
            }

            bool linked = await services.GetRequiredService<GithubService>().BindWebAsync(code, flow.Verifier, user).ConfigureAwait(false);
            return BindingResult(provider, linked ? "linked" : "failed");
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or TaskCanceledException)
        {
            return BindingResult(provider, "failed");
        }
    }

    private string GetClientIp(HttpContext context)
    {
        return ClientIpAddress.Resolve(context, options.WebPortal.TrustedProxies);
    }

    private sealed class Provider
    {
        private static readonly Provider Github = new();
        private static readonly Provider Discord = new() { IsDiscord = true };

        internal bool IsDiscord { get; init; }

        internal string Name => IsDiscord ? "discord" : "github";

        internal string StatePrefix => IsDiscord ? "discord.web." : "web.";

        internal string BindingPrefix => StatePrefix + "bind.";

        internal string Cookie => IsDiscord ? "__Host-HutaoDiscord" : "__Host-HutaoGithub";

        internal string LinkCookie => Cookie + "Link";

        internal string LinkState => IsDiscord ? DiscordLinkState : WebPortalSignIn.GithubLinkState;

        internal string FailurePath => IsDiscord ? "/?provider=discord" : "/";

        internal static Provider For(OAuthProviderKind kind)
        {
            return kind switch
            {
                OAuthProviderKind.Github => Github,
                OAuthProviderKind.Discord => Discord,
                _ => throw new ArgumentOutOfRangeException(nameof(kind)),
            };
        }
    }
}
