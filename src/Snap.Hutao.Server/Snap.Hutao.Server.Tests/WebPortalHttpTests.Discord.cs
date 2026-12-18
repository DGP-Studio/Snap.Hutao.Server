// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Snap.Hutao.Server.Service.OAuth;
using Snap.Hutao.Server.Service.WebPortal;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Snap.Hutao.Server.Tests;

public sealed partial class WebPortalHttpTests
{
    private const string DiscordRedirect = "https://localhost/OAuth/Callback/Discord";
    private const string DiscordCallback = "/OAuth/Callback/Discord?iss=https%3A%2F%2Fdiscord.com&code=fixture&state=";
    private const string DiscordEndpoint = Auth + "/discord";
    private const string DiscordUnlink = "/api/web/account/profile/discord/";

    [Fact]
    public async Task DiscordStartRequiresConfigurationAndCsrf()
    {
        using ExportTestEnvironment environment = new();
        await using WebApplication app = await CreateServerAsync(environment);
        using Browser browser = new(app.GetTestServer());
        using var providers = await browser.SendAsync(HttpMethod.Get, Auth + "/providers");
        Assert.False((await providers.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("discord").GetBoolean());
        using var csrf = await browser.SendAsync(HttpMethod.Post, DiscordEndpoint, new { });
        Assert.Equal(HttpStatusCode.BadRequest, csrf.StatusCode);
        using var start = await browser.WriteAsync(HttpMethod.Post, DiscordEndpoint, new { });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, start.StatusCode);
        using var bind = await browser.WriteAsync(HttpMethod.Post, DiscordEndpoint + "/bind");
        Assert.Equal(HttpStatusCode.Unauthorized, bind.StatusCode);
    }

    [Fact]
    public async Task DiscordChallengeIsBoundToIssuerBrowserAndProvider()
    {
        using ExportTestEnvironment environment = new();
        using DiscordHandler discord = new();
        await using WebApplication app = await CreateServerAsync(environment, discord: discord);
        using Browser browser = new(app.GetTestServer());
        using Browser other = new(app.GetTestServer());
        string state = await StartDiscordAsync(browser, discord);
        string cookies = browser.CookieHeader;
        using var wrongBrowser = await other.SendAsync(HttpMethod.Get, DiscordCallback + state);
        Assert.Contains("oauth=expired", wrongBrowser.Headers.Location?.OriginalString);
        using var github = await browser.WriteAsync(HttpMethod.Post, Auth + "/github", new { });
        var query = await GetGithubQueryAsync(github);
        using var wrongProvider = await browser.SendAsync(HttpMethod.Get, DiscordCallback + query["state"]);
        Assert.Contains("oauth=expired", wrongProvider.Headers.Location?.OriginalString);
        using var wrongIssuer = await browser.SendAsync(HttpMethod.Get, "/OAuth/Callback/Discord?iss=https://example.org&code=x&state=" + state);
        Assert.Contains("oauth=failed", wrongIssuer.Headers.Location?.OriginalString);
        using var replay = await browser.SendAsync(HttpMethod.Get, DiscordCallback + state, cookieOverride: cookies);
        Assert.Contains("oauth=expired", replay.Headers.Location?.OriginalString);
        using var cancelled = await browser.SendAsync(HttpMethod.Get, "/OAuth/Callback/Discord?iss=https://discord.com&error=access_denied&state=" + await StartDiscordAsync(browser, discord));
        Assert.Contains("oauth=cancelled", cancelled.Headers.Location?.OriginalString);
        Assert.Equal(0, discord.Exchanges);
        discord.RejectToken = true;
        Assert.Contains("oauth=failed", await RunDiscordAsync(browser, discord));
        discord.RejectToken = false;
        Assert.Contains("oauth=registrationClosed", await RunDiscordAsync(browser, discord));
        Assert.Empty(environment.Context.OAuthBindIdentities);
        Assert.Equal(0, environment.Handler.Calls);
    }

    [Fact]
    public async Task DiscordRequiresVerifiedEmailEvenForExistingBindingsAndTracksOnlyTheId()
    {
        using ExportTestEnvironment environment = new();
        using DiscordHandler discord = new();
        await using WebApplication app = await CreateServerAsync(environment, discord: discord);
        environment.Options.DiscordOAuth.RegistrationEnabled = true;
        using Browser browser = new(app.GetTestServer());
        discord.Verified = false;
        Assert.Contains("oauth=emailRequired", await RunDiscordAsync(browser, discord));
        Assert.Empty(environment.Context.OAuthBindIdentities);
        discord.Verified = true;
        Assert.Equal("/account/profile/", await RunDiscordAsync(browser, discord));
        var binding = await environment.Context.OAuthBindIdentities.AsNoTracking().SingleAsync();
        Assert.Equal(OAuthProviderKind.Discord, binding.ProviderKind);
        Assert.Equal(discord.Id, binding.ProviderId);
        Assert.Empty(binding.RefreshToken);
        var owner = await environment.Context.Users.AsNoTracking().SingleAsync(user => user.Id == binding.UserId);
        Assert.True(owner.EmailConfirmed);
        Assert.Equal(discord.Email, owner.UserName);
        Assert.Null(owner.PasswordHash);
        using var unlink = await browser.WriteAsync(HttpMethod.Delete, DiscordUnlink + binding.Id);
        Assert.Equal(HttpStatusCode.Conflict, unlink.StatusCode);
        using Browser next = new(app.GetTestServer());
        foreach (var (email, verified) in new (string?, bool?)[] { (null, true), ("", true), ("invalid", true), (Owner, false), (Owner, null) })
        {
            discord.Email = email;
            discord.Verified = verified;
            Assert.Contains("oauth=emailRequired", await RunDiscordAsync(next, discord));
        }

        using var anonymous = await next.SendAsync(HttpMethod.Get, Auth + "/session");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        environment.Options.DiscordOAuth.RegistrationEnabled = false;
        discord.Email = Owner;
        discord.Verified = true;
        discord.Username = "renamed";
        Assert.Equal("/account/profile/", await RunDiscordAsync(next, discord));
        using var session = await next.SendAsync(HttpMethod.Get, Auth + "/session");
        Assert.Equal(owner.UserName, (await session.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("userName").GetString());
        Assert.Equal("renamed", (await environment.Context.OAuthBindIdentities.AsNoTracking().SingleAsync()).DisplayName);
        Assert.Empty(environment.Context.RefreshTokens);
        discord.Id = "12345";
        discord.Email = "other@example.com";
        Assert.Contains("oauth=signInToLink", await RunDiscordAsync(next, discord));
    }

    [Fact]
    public async Task DiscordEmailCollisionRequiresPasswordAndDoesNotReplaceGithub()
    {
        using ExportTestEnvironment environment = new();
        using DiscordHandler discord = new() { Email = Owner };
        environment.Handler.Payload = LoginCaptcha;
        environment.Context.OAuthBindIdentities.Add(new()
        {
            UserId = 1, ProviderKind = OAuthProviderKind.Github, ProviderId = discord.Id, DisplayName = "original", RefreshToken = string.Empty,
        });
        await environment.Context.SaveChangesAsync();
        await using WebApplication app = await CreateServerAsync(environment, discord: discord);
        using Browser browser = new(app.GetTestServer());
        const string link = DiscordEndpoint + "/link";
        Assert.StartsWith("/discord-link/", await RunDiscordAsync(browser, discord));
        using var wrongProvider = await browser.SendAsync(HttpMethod.Get, Auth + "/github/link");
        Assert.Equal(HttpStatusCode.Gone, wrongProvider.StatusCode);
        using var pending = await browser.SendAsync(HttpMethod.Get, link);
        var data = await pending.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(discord.Username, data.GetProperty("discord").GetString());
        string requestId = data.GetProperty("requestId").GetString()!;
        var store = Assert.IsType<MemoryWebPortalStore>(app.Services.GetRequiredService<IWebPortalStore>());
        var confirmation = new { requestId, Password, TurnstileToken };
        store.LimitedIpScope = "discord-link";
        using var ipBlocked = await browser.WriteAsync(HttpMethod.Post, link, confirmation);
        Assert.Equal(HttpStatusCode.TooManyRequests, ipBlocked.StatusCode);
        Assert.Equal(0, store.AccountAttempts);
        store.LimitedIpScope = "password";
        store.LimitedAccountScope = "discord-link";
        using var accountBlocked = await browser.WriteAsync(HttpMethod.Post, link, confirmation);
        Assert.Equal(HttpStatusCode.TooManyRequests, accountBlocked.StatusCode);
        Assert.Equal(1, store.AccountAttempts);
        store.LimitedAccountScope = "password";
        using var bad = await browser.WriteAsync(HttpMethod.Post, link, new { requestId, Password = "wrong", TurnstileToken });
        Assert.Equal(HttpStatusCode.Unauthorized, bad.StatusCode);
        Assert.Single(environment.Context.OAuthBindIdentities);
        using var ok = await browser.WriteAsync(HttpMethod.Post, link, confirmation);
        ok.EnsureSuccessStatusCode();
        using var replay = await browser.WriteAsync(HttpMethod.Post, link, confirmation);
        Assert.Equal(HttpStatusCode.Gone, replay.StatusCode);
        using var profile = await browser.SendAsync(HttpMethod.Get, "/api/web/account/profile");
        var view = await profile.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(view.GetProperty("githubLinked").GetBoolean());
        Assert.True(view.GetProperty("discordLinked").GetBoolean());
        string id = view.GetProperty("discordAccount").GetProperty("bindingId").GetString()!;
        using var unlink = await browser.WriteAsync(HttpMethod.Delete, DiscordUnlink + id);
        unlink.EnsureSuccessStatusCode();
        Assert.Equal(OAuthProviderKind.Github, (await environment.Context.OAuthBindIdentities.SingleAsync()).ProviderKind);
    }

    [Fact]
    public async Task DiscordBindingRequiresSameSessionAndAllowsDifferentVerifiedEmail()
    {
        using ExportTestEnvironment environment = new();
        using DiscordHandler discord = new();
        await using WebApplication app = await CreateServerAsync(environment, discord: discord);
        using Browser browser = new(app.GetTestServer());
        environment.Handler.Payload = LoginCaptcha;
        await SignInAsync(browser, Owner);
        string state = await StartDiscordAsync(browser, discord, true);
        using var logout = await browser.WriteAsync(HttpMethod.Post, Auth + "/logout");
        await SignInAsync(browser, Owner);
        using var expired = await browser.SendAsync(HttpMethod.Get, DiscordCallback + state);
        Assert.Contains("discord=expired", expired.Headers.Location?.OriginalString);
        Assert.Equal(0, discord.Exchanges);
        discord.Verified = false;
        Assert.Contains("discord=emailRequired", await RunDiscordAsync(browser, discord, true));
        discord.Verified = true;
        environment.Context.OAuthBindIdentities.Add(new()
        {
            ProviderKind = OAuthProviderKind.Discord, UserId = 2, ProviderId = "999999", DisplayName = "other", RefreshToken = string.Empty,
        });
        await environment.Context.SaveChangesAsync();
        string originalId = discord.Id;
        discord.Id = "999999";
        Assert.Contains("discord=conflict", await RunDiscordAsync(browser, discord, true));
        discord.Id = originalId;
        Assert.Contains("discord=linked", await RunDiscordAsync(browser, discord, true));
        discord.Id = "888888";
        Assert.Contains("discord=conflict", await RunDiscordAsync(browser, discord, true));
        var account = await environment.Context.Users.AsNoTracking().SingleAsync(user => user.Id == 1);
        Assert.Equal(Owner, account.UserName);
        Assert.False(account.EmailConfirmed);
        var binding = await environment.Context.OAuthBindIdentities.SingleAsync(row => row.UserId == 1);
        Assert.Equal(originalId, binding.ProviderId);
        discord.Id = binding.ProviderId;
        using Browser other = new(app.GetTestServer());
        discord.Email = "other@example.com";
        Assert.Equal("/account/profile/", await RunDiscordAsync(other, discord));
        using var original = await other.SendAsync(HttpMethod.Get, Auth + "/session");
        Assert.Equal(Owner, (await original.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("userName").GetString());
        using var unlinked = await browser.WriteAsync(HttpMethod.Delete, DiscordUnlink + binding.Id);
        unlinked.EnsureSuccessStatusCode();
        Assert.Contains("discord=linked", await RunDiscordAsync(browser, discord, true));
        using var staleDelete = await browser.WriteAsync(HttpMethod.Delete, DiscordUnlink + binding.Id);
        staleDelete.EnsureSuccessStatusCode();
        Assert.True((await staleDelete.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("discordLinked").GetBoolean());
    }

    [Fact]
    public async Task WebDiscordSettingsRequireMaintainerAndControlOnlyWebCreation()
    {
        const string path = "/api/web/maintenance/settings/discord";
        using ExportTestEnvironment environment = new();
        using DiscordHandler discord = new();
        await using WebApplication app = await CreateServerAsync(environment, discord: discord);
        using Browser admin = new(app.GetTestServer());
        using Browser visitor = new(app.GetTestServer());
        using HttpResponseMessage anonymous = await admin.SendAsync(HttpMethod.Get, path);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        environment.Handler.Payload = LoginCaptcha;
        using HttpResponseMessage login = await admin.WriteAsync(HttpMethod.Post, Auth + "/login", new { UserName = Owner, Password, TurnstileToken });
        login.EnsureSuccessStatusCode();
        using HttpResponseMessage forbidden = await admin.SendAsync(HttpMethod.Get, path);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        await environment.Context.Users.Where(user => user.Id == 1).ExecuteUpdateAsync(set => set.SetProperty(user => user.IsMaintainer, true));
        using HttpResponseMessage settings = await admin.SendAsync(HttpMethod.Get, path);
        var view = await settings.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(view.GetProperty("enabled").GetBoolean());
        Assert.True(view.GetProperty("configured").GetBoolean());
        var update = new { Enabled = true, Revision = view.GetProperty("revision").GetGuid() };
        using HttpResponseMessage missingCsrf = await admin.SendAsync(HttpMethod.Put, path, update);
        Assert.Equal(HttpStatusCode.BadRequest, missingCsrf.StatusCode);
        using HttpResponseMessage saved = await admin.WriteAsync(HttpMethod.Put, path, update);
        Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);
        using HttpResponseMessage stale = await admin.WriteAsync(HttpMethod.Put, path, update);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.False(environment.Options.DiscordOAuth.RegistrationEnabled);
        Assert.Null((await environment.Context.WebGithubSettings.AsNoTracking().SingleAsync()).Enabled);
        Assert.Equal("/account/profile/", await RunDiscordAsync(visitor, discord));
        Assert.True((await environment.Context.Users.AsNoTracking().SingleAsync(user => user.UserName == discord.Email)).EmailConfirmed);
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_MYSQL")]
    public async Task DisableCannotOvertakeAdmittedDiscordCreation()
    {
        using ExportTestEnvironment environment = new(mysql: true);
        using DiscordHandler discord = new();
        PauseAccountCreation gate = new();
        await using WebApplication app = await CreateServerAsync(environment, discord: discord, interceptor: gate);
        environment.Options.DiscordOAuth.RegistrationEnabled = true;
        using Browser browser = new(app.GetTestServer());
        Task<string> callback = RunDiscordAsync(browser, discord);
        try
        {
            await gate.Inserting.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await environment.Context.Database.OpenConnectionAsync();
            await environment.Context.Database.ExecuteSqlRawAsync("SET SESSION innodb_lock_wait_timeout = 1");
            var error = await Assert.ThrowsAsync<MySqlConnector.MySqlException>(() => environment.Context.WebDiscordSettings
                .Where(row => row.Id == 1).ExecuteUpdateAsync(set => set.SetProperty(row => row.Enabled, false)));
            Assert.Equal(1205, error.Number);
        }
        finally
        {
            gate.Resume.TrySetResult();
        }

        Assert.Equal("/account/profile/", await callback);
        Assert.Equal(1, await environment.Context.WebDiscordSettings.Where(row => row.Id == 1)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.Enabled, false)));
        Assert.Equal("/account/profile/", await RunDiscordAsync(browser, discord));
        discord.Email = "second@example.com";
        discord.Id = "222222";
        Assert.Contains("oauth=registrationClosed", await RunDiscordAsync(browser, discord));
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_MYSQL")]
    public async Task ConcurrentDiscordRegistrationsDoNotSignInTheLosingBrowser()
    {
        using ExportTestEnvironment environment = new(mysql: true);
        using DiscordHandler discord = new();
        PauseAccountCreation gate = new();
        await using WebApplication app = await CreateServerAsync(environment, discord: discord, interceptor: gate);
        environment.Options.DiscordOAuth.RegistrationEnabled = true;
        using Browser first = new(app.GetTestServer());
        using Browser second = new(app.GetTestServer());
        Task<string> other;
        Task<string> attempt = RunDiscordAsync(first, discord);
        try
        {
            await gate.Inserting.Task.WaitAsync(TimeSpan.FromSeconds(10));
            other = RunDiscordAsync(second, discord);
            await gate.SecondInsert.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            gate.Resume.TrySetResult();
        }

        string[] destinations = await Task.WhenAll(attempt, other);
        Assert.Single(destinations, value => value == "/account/profile/");
        Assert.Single(destinations, value => value.Contains("oauth=failed", StringComparison.Ordinal));
        using var anonymous = await (destinations[0] == "/account/profile/" ? second : first).SendAsync(HttpMethod.Get, Auth + "/session");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Single(await environment.Context.OAuthBindIdentities.ToListAsync());
        Assert.Equal(1, await environment.Context.Users.CountAsync(user => user.Email == discord.Email));
    }

    private static async Task<string> StartDiscordAsync(Browser browser, DiscordHandler discord, bool binding = false)
    {
        using var start = await browser.WriteAsync(HttpMethod.Post, DiscordEndpoint + (binding ? "/bind" : string.Empty), new { ReturnTo = "/account/profile/" });
        start.EnsureSuccessStatusCode();
        var uri = new Uri((await start.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("url").GetString()!);
        Assert.Equal("https://discord.com/oauth2/authorize", uri.GetLeftPart(UriPartial.Path));
        var query = QueryHelpers.ParseQuery(uri.Query);
        Assert.Equal("identify email", query["scope"].ToString());
        Assert.Equal(DiscordRedirect, query["redirect_uri"].ToString());
        Assert.Equal("S256", query["code_challenge_method"].ToString());
        discord.Challenge = query["code_challenge"].ToString();
        return query["state"].ToString();
    }

    private static async Task<string> RunDiscordAsync(Browser browser, DiscordHandler discord, bool binding = false)
    {
        string state = await StartDiscordAsync(browser, discord, binding);
        using var result = await browser.SendAsync(HttpMethod.Get, DiscordCallback + state);
        Assert.True(result.Headers.CacheControl?.NoStore);
        Assert.Equal(HttpStatusCode.Redirect, result.StatusCode);
        return result.Headers.Location!.OriginalString;
    }

    private sealed class DiscordHandler : HttpMessageHandler
    {
        public string Id { get; set; } = "123456789012345678";

        public string Username { get; set; } = "discord-fixture";

        public string? Email { get; set; } = "discord@example.com";

        public bool? Verified { get; set; } = true;

        public bool RejectToken { get; set; }

        public string? Challenge { get; set; }

        public int Exchanges { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.StartsWith("DiscordBot (", request.Headers.UserAgent.ToString());
            if (request.RequestUri!.AbsoluteUri == "https://discord.com/api/oauth2/token")
            {
                Exchanges++;
                Assert.Equal(HttpMethod.Post, request.Method);
                var form = QueryHelpers.ParseQuery("?" + await request.Content!.ReadAsStringAsync(cancellationToken));
                Assert.Equal(DiscordRedirect, form["redirect_uri"].ToString());
                Assert.Equal("fixture", form["client_secret"].ToString());
                string verifier = form["code_verifier"].ToString();
                Assert.Equal(Challenge, WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))));
                return new(RejectToken ? HttpStatusCode.BadRequest : HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new { token_type = "Bearer", access_token = "fixture", refresh_token = "must-not-persist" }),
                };
            }

            Assert.Equal("https://discord.com/api/v10/users/@me", request.RequestUri.AbsoluteUri);
            Assert.Equal("Bearer fixture", request.Headers.Authorization?.ToString());
            var user = new Dictionary<string, object?> { ["id"] = Id, ["username"] = Username, ["email"] = Email };
            if (Verified.HasValue)
            {
                user["verified"] = Verified.Value;
            }

            return new(HttpStatusCode.OK) { Content = JsonContent.Create(user) };
        }
    }
}
