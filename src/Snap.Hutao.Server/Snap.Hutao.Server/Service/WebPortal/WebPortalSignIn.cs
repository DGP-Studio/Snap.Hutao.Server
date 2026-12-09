// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.WebUtilities;
using Snap.Hutao.Server.Core;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Option;
using Snap.Hutao.Server.Service.Github;
using Snap.Hutao.Server.Service.Turnstile;
using System.Security.Cryptography;

namespace Snap.Hutao.Server.Service.WebPortal;

public sealed class WebPortalSignIn
{
    internal const string LinkState = "password-link-v2";

    private const string GithubStatePrefix = "web.";
    private const string LinkCookie = "__Host-HutaoGithubLink";
    private const string GithubBindingPrefix = GithubStatePrefix + "bind.";
    private const string GithubCookie = "__Host-HutaoGithub";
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

    public static bool IsWebState(string? state)
    {
        return state?.StartsWith(GithubStatePrefix, StringComparison.Ordinal) == true;
    }

    public async Task<int> SignInWithPasswordAsync(HttpContext context, string userName, string password, string? token, bool maintainerOnly)
    {
        string name = userName.Trim();
        if (await store.IsIpRateLimitedAsync(GetClientIp(context), github: false).ConfigureAwait(false))
        {
            return StatusCodes.Status429TooManyRequests;
        }

        if (!await turnstile.VerifyAsync(token, TurnstileService.LoginAction, context.RequestAborted).ConfigureAwait(false))
        {
            return StatusCodes.Status400BadRequest;
        }

        if (await store.IsAccountRateLimitedAsync(users.NormalizeName(name) ?? string.Empty).ConfigureAwait(false))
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

    public Task<(int Status, string? Url)> StartGithubAsync(HttpContext context, string? returnTo)
    {
        return StartGithubAsync(context, WebPortalRoutes.GetDestination(returnTo), bindingSession: null);
    }

    public Task<(int Status, string? Url)> StartGithubBindingAsync(HttpContext context)
    {
        return WebPortalAuthentication.GetSessionBinding(context.User) is { } bindingSession
            ? StartGithubAsync(context, ProfilePath, bindingSession)
            : Task.FromResult<(int Status, string? Url)>((StatusCodes.Status401Unauthorized, null));
    }

    public async Task<string> CompleteGithubAsync(HttpContext context, string state, string? code, string? error)
    {
        bool binding = state.StartsWith(GithubBindingPrefix, StringComparison.Ordinal);
        string prefix = binding ? GithubBindingPrefix : GithubStatePrefix;
        string? browserSecret = context.Request.Cookies[GithubCookie];
        if (state.Length != prefix.Length + 43 || browserSecret?.Length != 43
            || await store.ConsumeGithubChallengeAsync(state, browserSecret).ConfigureAwait(false) is not { } flow)
        {
            return binding ? GithubBindingResult("expired") : QueryHelpers.AddQueryString("/", "oauth", "expired");
        }

        context.Response.Cookies.Delete(GithubCookie, GithubCookieOptions());
        if (binding)
        {
            return await CompleteGithubBindingAsync(context, flow, code, error).ConfigureAwait(false);
        }

        string failurePage = QueryHelpers.AddQueryString("/", "returnTo", flow.Destination);
        if (error == "access_denied")
        {
            return QueryHelpers.AddQueryString(failurePage, "oauth", "cancelled");
        }

        if (error is not null || string.IsNullOrEmpty(code) || code.Length > 512)
        {
            return QueryHelpers.AddQueryString(failurePage, "oauth", "failed");
        }

        GithubService github = services.GetRequiredService<GithubService>();
        HutaoUser? user;
        try
        {
            var result = await github.AuthenticateWebAsync(code, flow.Verifier, flow.EmailScopeNodeId).ConfigureAwait(false);
            if (result.RequestEmailFor is { } nodeId)
            {
                var next = await StartGithubAsync(context, flow.Destination, bindingSession: null, emailScopeNodeId: nodeId).ConfigureAwait(false);
                return next.Url ?? QueryHelpers.AddQueryString(failurePage, "oauth", "failed");
            }

            if (result.Link is { } link)
            {
                string secret = RandomSecret();
                await store.StoreGithubChallengeAsync(LinkState, secret, new() { Destination = flow.Destination, PasswordLink = link }).ConfigureAwait(false);
                CookieOptions cookie = GithubCookieOptions();
                cookie.MaxAge = TimeSpan.FromMinutes(10);
                context.Response.Cookies.Append(LinkCookie, secret, cookie);
                return QueryHelpers.AddQueryString("/github-link/", "returnTo", flow.Destination);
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

    internal async Task<WebGithubPasswordLink?> ReadPasswordLinkAsync(HttpContext context)
    {
        return context.Request.Cookies[LinkCookie] is { Length: 43 } secret
            ? (await store.ReadGithubChallengeAsync(LinkState, secret).ConfigureAwait(false))?.PasswordLink
            : null;
    }

    internal async Task<(string? Url, int Status, string? Error)> ConfirmPasswordLinkAsync(HttpContext context, Model.WebPortal.WebGithubLinkConfirmation request)
    {
        if (context.Request.Cookies[LinkCookie] is not { Length: 43 } secret
            || await ReadPasswordLinkAsync(context).ConfigureAwait(false) is not { } link || link.RequestId != request.RequestId)
        {
            return (null, 410, "oauthExpired");
        }

        if (await store.IsIpRateLimitedAsync(GetClientIp(context), github: false).ConfigureAwait(false)
            || await store.IsAccountRateLimitedAsync(users.NormalizeName(link.Email)).ConfigureAwait(false))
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

        var flow = await store.ConsumeGithubChallengeAsync(LinkState, secret).ConfigureAwait(false);
        context.Response.Cookies.Delete(LinkCookie, GithubCookieOptions());
        if (flow?.PasswordLink is not { } confirmed || confirmed.RequestId != request.RequestId
            || await services.GetRequiredService<GithubService>().CompletePasswordLinkAsync(confirmed).ConfigureAwait(false) is not { } user)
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

    private static CookieOptions GithubCookieOptions()
    {
        return new()
        {
            Path = "/",
            Secure = true,
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
        };
    }

    private static string GithubBindingResult(string result)
    {
        return QueryHelpers.AddQueryString(ProfilePath, "github", result);
    }

    private async Task<(int Status, string? Url)> StartGithubAsync(HttpContext context, string destination, string? bindingSession, string? emailScopeNodeId = null)
    {
        if (string.IsNullOrWhiteSpace(options.Github?.ClientId) || string.IsNullOrWhiteSpace(options.Github.ClientSecret))
        {
            return (StatusCodes.Status503ServiceUnavailable, null);
        }

        if (await store.IsIpRateLimitedAsync(GetClientIp(context), github: true).ConfigureAwait(false))
        {
            return (StatusCodes.Status429TooManyRequests, null);
        }

        string state = (bindingSession is null ? GithubStatePrefix : GithubBindingPrefix) + RandomSecret();
        string browserSecret = RandomSecret();
        string verifier = RandomSecret();
        await store.StoreGithubChallengeAsync(state, browserSecret, new()
        {
            Verifier = verifier,
            Destination = destination,
            BindingSession = bindingSession,
            EmailScopeNodeId = emailScopeNodeId,
        }).ConfigureAwait(false);

        CookieOptions cookie = GithubCookieOptions();
        cookie.MaxAge = TimeSpan.FromMinutes(10);
        context.Response.Cookies.Append(GithubCookie, browserSecret, cookie);
        string challenge = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        GithubService github = services.GetRequiredService<GithubService>();
        return (StatusCodes.Status200OK, await github.RequestAuthUrlAsync(state, challenge, register: emailScopeNodeId is not null).ConfigureAwait(false));
    }

    private async Task<string> CompleteGithubBindingAsync(HttpContext context, WebGithubChallenge flow, string? code, string? error)
    {
        AuthenticateResult session = await context.AuthenticateAsync(WebPortalAuthentication.Scheme).ConfigureAwait(false);
        if (!session.Succeeded || flow.BindingSession is null
            || !string.Equals(flow.BindingSession, WebPortalAuthentication.GetSessionBinding(session.Principal), StringComparison.Ordinal))
        {
            return GithubBindingResult("expired");
        }

        if (error == "access_denied")
        {
            return GithubBindingResult("cancelled");
        }

        if (error is not null || string.IsNullOrEmpty(code) || code.Length > 512)
        {
            return GithubBindingResult("failed");
        }

        GithubService github = services.GetRequiredService<GithubService>();
        try
        {
            bool linked = await github.BindWebAsync(code, flow.Verifier, WebPortalAuthentication.CurrentUser(context)).ConfigureAwait(false);
            return GithubBindingResult(linked ? "linked" : "failed");
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or TaskCanceledException)
        {
            return GithubBindingResult("failed");
        }
    }

    private string GetClientIp(HttpContext context)
    {
        return ClientIpAddress.Resolve(context, options.WebPortal.TrustedProxies);
    }
}
