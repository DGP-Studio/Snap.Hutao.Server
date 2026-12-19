// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Snap.Hutao.Server.Controller;
using Snap.Hutao.Server.Controller.Filter;
using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.DesktopAuth;
using Snap.Hutao.Server.Model.Entity;
using Snap.Hutao.Server.Model.Entity.GachaLog;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Model.Entity.Redeem;
using Snap.Hutao.Server.Model.Metadata;
using Snap.Hutao.Server.Model.Redeem;
using Snap.Hutao.Server.Model.Response;
using Snap.Hutao.Server.Model.WebPortal;
using Snap.Hutao.Server.Service;
using Snap.Hutao.Server.Service.Afdian;
using Snap.Hutao.Server.Service.Authorization;
using Snap.Hutao.Server.Service.ClientUserAgent;
using Snap.Hutao.Server.Service.DesktopAuth;
using Snap.Hutao.Server.Service.GachaLog;
using Snap.Hutao.Server.Service.Expire;
using Snap.Hutao.Server.Service.Github;
using Snap.Hutao.Server.Service.Licensing;
using Snap.Hutao.Server.Service.OAuth;
using Snap.Hutao.Server.Service.Redeem;
using Snap.Hutao.Server.Service.Turnstile;
using Snap.Hutao.Server.Service.WebPortal;
using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using System.Threading.RateLimiting;
using Xunit;

namespace Snap.Hutao.Server.Tests;

public sealed partial class WebPortalHttpTests
{
    private const string Auth = "/api/web/auth";
    private const string Export = "/api/web/account/gacha-export";
    private const string Password = "FixturePassword1!";
    private const string Owner = "owner@example.com";
    private const string Callback = "/OAuth/Callback/GitHub";
    private const string TurnstileToken = "fixture-login-token";
    private const string LoginCaptcha = """{"success":true,"hostname":"export.example.com","action":"web_login"}""";

    [Fact]
    public async Task PasswordSessionRequiresCsrfAndLogoutRevokesTheCookie()
    {
        using ExportTestEnvironment environment = new();
        await using WebApplication app = await CreateServerAsync(environment);
        using Browser browser = new(app.GetTestServer());
        const string sessionPath = Auth + "/session";
        var credentials = new { UserName = Owner, Password, TurnstileToken };

        using HttpResponseMessage anonymous = await browser.SendAsync(HttpMethod.Get, sessionPath);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.True(anonymous.Headers.CacheControl?.NoStore);
        using HttpResponseMessage withoutCsrf = await browser.SendAsync(HttpMethod.Post, Auth + "/login", credentials);
        Assert.Equal(HttpStatusCode.BadRequest, withoutCsrf.StatusCode);
        using HttpResponseMessage withoutCaptcha = await browser.WriteAsync(HttpMethod.Post, Auth + "/login", new { UserName = Owner, Password });
        Assert.Equal("captchaFailed", (await withoutCaptcha.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
        using HttpResponseMessage wrongAction = await browser.WriteAsync(HttpMethod.Post, Auth + "/login", credentials);
        Assert.Equal(HttpStatusCode.BadRequest, wrongAction.StatusCode);

        environment.Handler.Payload = LoginCaptcha;
        using HttpResponseMessage wrong = await browser.WriteAsync(HttpMethod.Post, Auth + "/login", new { UserName = Owner, Password = "incorrect", TurnstileToken });
        using HttpResponseMessage missing = await browser.WriteAsync(HttpMethod.Post, Auth + "/login", new { UserName = "missing@example.com", Password = "incorrect", TurnstileToken });
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal(await wrong.Content.ReadAsStringAsync(), await missing.Content.ReadAsStringAsync());

        using HttpResponseMessage login = await browser.WriteAsync(HttpMethod.Post, Auth + "/login", credentials);
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        string setCookie = Assert.Single(login.Headers.GetValues("Set-Cookie"));
        Assert.StartsWith(WebPortalAuthentication.SessionCookie + "=", setCookie, StringComparison.Ordinal);
        Assert.Contains("secure", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", setCookie, StringComparison.OrdinalIgnoreCase);

        using HttpResponseMessage session = await browser.SendAsync(HttpMethod.Get, sessionPath);
        JsonElement profile = await session.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(Owner, profile.GetProperty("userName").GetString());
        Assert.False(profile.GetProperty("isMaintainer").GetBoolean());
        using HttpResponseMessage forbidden = await browser.SendAsync(HttpMethod.Get, ClientUserAgentAdminAuthentication.ApiPath);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        string savedCookie = browser.CookieHeader;
        using HttpResponseMessage logout = await browser.WriteAsync(HttpMethod.Post, Auth + "/logout");
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        using HttpResponseMessage replay = await browser.SendAsync(HttpMethod.Get, sessionPath, cookieOverride: savedCookie);
        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);

        using HttpResponseMessage secondLogin = await browser.WriteAsync(HttpMethod.Post, Auth + "/login", credentials);
        Assert.Equal(HttpStatusCode.NoContent, secondLogin.StatusCode);
        HutaoUser owner = await environment.Context.Users.SingleAsync(user => user.Id == 1);
        owner.SecurityStamp = Guid.NewGuid().ToString();
        await environment.Context.SaveChangesAsync();
        using HttpResponseMessage revoked = await browser.SendAsync(HttpMethod.Get, sessionPath);
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
    }

    [Theory]
    [InlineData(Auth + "/login")]
    [InlineData("/admin/user-agent/api/login")]
    public async Task PasswordLoginChecksIpBeforeTurnstileAndAccountQuotaAfterward(string route)
    {
        using ExportTestEnvironment environment = new();
        await using WebApplication app = await CreateServerAsync(environment);
        using Browser browser = new(app.GetTestServer());
        MemoryWebPortalStore store = Assert.IsType<MemoryWebPortalStore>(app.Services.GetRequiredService<IWebPortalStore>());
        var credentials = new { UserName = Owner, Password = "incorrect", TurnstileToken };

        store.IpRateLimited = true;
        using HttpResponseMessage throttled = await browser.WriteAsync(HttpMethod.Post, route, credentials);
        Assert.Equal(HttpStatusCode.TooManyRequests, throttled.StatusCode);
        Assert.Equal(0, environment.Handler.Calls);
        Assert.Equal(0, store.AccountAttempts);

        store.IpRateLimited = false;
        using HttpResponseMessage rejected = await browser.WriteAsync(HttpMethod.Post, route, credentials);
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.Equal(1, environment.Handler.Calls);
        Assert.Equal(0, store.AccountAttempts);

        environment.Handler.Payload = LoginCaptcha;
        using HttpResponseMessage verified = await browser.WriteAsync(HttpMethod.Post, route, credentials);
        Assert.Equal(HttpStatusCode.Unauthorized, verified.StatusCode);
        Assert.Equal(1, store.AccountAttempts);
    }

    [Theory]
    [InlineData("/index.html", "/account/developer-license/")]
    [InlineData("/bettergi-cloud.png", "/kirara-cloud.png")]
    public async Task LegacyUrlPreservesItsDestination(string path, string destination)
    {
        using ExportTestEnvironment environment = new();
        await using WebApplication app = await CreateServerAsync(environment);
        using Browser browser = new(app.GetTestServer());
        using HttpResponseMessage response = await browser.SendAsync(HttpMethod.Get, path);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(destination, response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task RedemptionExtendsTheLatestPersistedExpiry()
    {
        using ExportTestEnvironment environment = new();
        const string code = "11111111-2222-3333";
        environment.Context.RedeemCodes.Add(new()
        {
            Code = code, Creator = "fixture", Description = "fixture", ServiceType = RedeemCodeTargetServiceType.GachaLog,
            Value = 7, CreateTime = DateTimeOffset.UtcNow,
        });
        await environment.Context.SaveChangesAsync();
        await using WebApplication app = await CreateServerAsync(environment);
        using IServiceScope scope = app.Services.CreateScope();
        AppDbContext context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        HutaoUser tracked = await context.Users.SingleAsync(user => user.Id == 1);
        long updatedExpiry = DateTimeOffset.UtcNow.AddDays(30).ToUnixTimeSeconds();
        await environment.Context.Users.Where(user => user.Id == tracked.Id)
            .ExecuteUpdateAsync(users => users.SetProperty(user => user.GachaLogExpireAt, updatedExpiry));

        await scope.ServiceProvider.GetRequiredService<RedeemService>().UseRedeemCodeAsync(tracked.Id, code);

        Assert.Equal(updatedExpiry + (7 * 24 * 60 * 60),
            await environment.Context.Users.Where(user => user.Id == tracked.Id).Select(user => user.GachaLogExpireAt).SingleAsync());
        Assert.Equal(tracked.Id, await environment.Context.RedeemCodeUseItems.Select(item => item.UsedBy).SingleAsync());
    }

    [Fact]
    public async Task AccountActionsOnlyUseTheSignedInPassport()
    {
        using ExportTestEnvironment environment = new();
        string code = "11111111-2222-3333";
        environment.Context.RedeemCodes.Add(new()
        {
            Code = code, Creator = "fixture", Description = "fixture", ServiceType = RedeemCodeTargetServiceType.GachaLog,
            Value = 7, CreateTime = DateTimeOffset.UtcNow,
        });
        environment.Context.Licenses.Add(new LicenseApplicationRecord
        {
            UserId = 1, ProjectUrl = "https://example.com/fixture",
        });
        await environment.Context.SaveChangesAsync();
        await using WebApplication app = await CreateServerAsync(environment);
        using Browser browser = new(app.GetTestServer());

        environment.Handler.Payload = LoginCaptcha;
        using HttpResponseMessage login = await browser.WriteAsync(HttpMethod.Post, Auth + "/login", new { UserName = Owner, Password, TurnstileToken });
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        environment.Options.GachaWebExport.SecretKey = string.Empty;
        int loginChecks = environment.Handler.Calls;
        using HttpResponseMessage listing = await browser.SendAsync(HttpMethod.Get, Export);
        JsonElement entries = await listing.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(new[] { "100000001", "100000002" }, entries.EnumerateArray().Select(entry => entry.GetProperty("Uid").GetString()));

        using HttpResponseMessage mixed = await browser.WriteAsync(HttpMethod.Post, Export, new { Uids = new[] { "100000002", "100000003" } });
        Assert.Equal(HttpStatusCode.Forbidden, mixed.StatusCode);
        using HttpResponseMessage export = await browser.WriteAsync(HttpMethod.Post, Export, new { Uids = new[] { "100000002" } });
        Assert.Equal(HttpStatusCode.OK, export.StatusCode);
        Assert.Equal("attachment", export.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Contains("v4.1", await export.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(loginChecks, environment.Handler.Calls);

        using HttpResponseMessage redeem = await browser.WriteAsync(HttpMethod.Post, "/api/web/account/redeem", new { Code = code, UserName = "other@example.com" });
        Assert.Equal(HttpStatusCode.OK, redeem.StatusCode);
        Assert.Equal(1, await environment.Context.RedeemCodeUseItems.Select(item => item.UsedBy).SingleAsync());

        using HttpResponseMessage license = await browser.WriteAsync(HttpMethod.Post, "/api/web/account/developer-license", LicenseApplicationFixture());
        Assert.Equal(HttpStatusCode.Conflict, license.StatusCode);
        Assert.Equal("licensePending", (await license.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
        Assert.Equal(loginChecks, environment.Handler.Calls);

        environment.Options.GachaWebExport.Enabled = false;
        using HttpResponseMessage disabled = await browser.SendAsync(HttpMethod.Get, Export);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, disabled.StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WishRecordsArePrivateAndPageByExactIdForExpiredOwners(bool includeMetadata)
    {
        const string route = "/api/web/account/gacha-records/";
        const string uid = "100000005";
        const long firstId = 9007199254740993L;
        DateTimeOffset time = new(2025, 1, 1, 8, 30, 0, TimeSpan.FromHours(8));
        await using SqliteConnection metadataConnection = new("Data Source=:memory:");
        await metadataConnection.OpenAsync();
        await using MetadataDbContext metadata = new(new DbContextOptionsBuilder<MetadataDbContext>().UseSqlite(metadataConnection).Options);
        if (includeMetadata)
        {
            await metadata.Database.EnsureCreatedAsync();
            metadata.KnownItems.AddRange(new KnownItem { Id = 11301, Quality = 3 }, new KnownItem { Id = 10000016, Quality = 5 });
            metadata.GachaEvents.Add(new()
            {
                Version = "test", Name = "Second", Locale = "CHS", From = time.DateTime.AddDays(-1), To = time.DateTime.AddDays(1),
                Type = GachaConfigType.SpeicalActivityAvatar, UpOrangeList = "[10000002]",
            });
            await metadata.SaveChangesAsync();
        }

        using ExportTestEnvironment environment = new(metadata: includeMetadata ? metadata : null);
        environment.Context.GachaItems.AddRange(Enumerable.Range(0, 1001).Select(index => new EntityGachaItem
        {
            UserId = 1, Uid = uid, Id = firstId + index, ItemId = index == 0 ? 10000016 : 11301, Time = time,
            GachaType = GachaConfigType.SpeicalActivityAvatar, QueryType = GachaConfigType.ActivityAvatar,
        }));
        await environment.Context.SaveChangesAsync();
        await using WebApplication app = await CreateServerAsync(environment);
        using Browser browser = new(app.GetTestServer());

        using HttpResponseMessage anonymous = await browser.SendAsync(HttpMethod.Get, route + uid);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.True(anonymous.Headers.CacheControl?.NoStore);
        environment.Handler.Payload = LoginCaptcha;
        using HttpResponseMessage login = await browser.WriteAsync(HttpMethod.Post, Auth + "/login", new { UserName = Owner, Password, TurnstileToken });
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        using HttpResponseMessage other = await browser.SendAsync(HttpMethod.Get, route + "100000003");
        using HttpResponseMessage missing = await browser.SendAsync(HttpMethod.Get, route + "100000099");
        Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        using HttpResponseMessage excluded = await browser.SendAsync(HttpMethod.Get, route + "100000002");
        Assert.Equal(HttpStatusCode.OK, excluded.StatusCode);
        using HttpResponseMessage malformed = await browser.SendAsync(HttpMethod.Get, route + uid + "?beforeId=9e15");
        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);

        using HttpResponseMessage first = await browser.SendAsync(HttpMethod.Get, route + uid);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.True(first.Headers.CacheControl?.NoStore);
        JsonElement page = await first.Content.ReadFromJsonAsync<JsonElement>();
        JsonElement items = page.GetProperty("Items");
        Assert.Equal(1000, items.GetArrayLength());
        Assert.Equal("9007199254741993", items[0].GetProperty("Id").GetString());
        JsonElement estimate = page.GetProperty("CapturingRadiance");
        if (includeMetadata)
        {
            Assert.Equal("IncompleteHistory", estimate.GetProperty("Availability").GetString());
            Assert.Equal(1, estimate.GetProperty("Counter").GetInt32()); // The loss is only on the next records page.
            Assert.True(estimate.GetProperty("Guaranteed").GetBoolean());
            Assert.Equal(100, estimate.GetProperty("NextFiveStarFeaturedPercent").GetInt32());
        }
        else
        {
            Assert.Equal("MetadataUnavailable", estimate.GetProperty("Availability").GetString());
            Assert.False(estimate.TryGetProperty("Counter", out _));
        }
        Assert.Equal(400, items[0].GetProperty("GachaType").GetInt32());
        Assert.Equal(301, items[0].GetProperty("QueryType").GetInt32());
        Assert.Equal(11301, items[0].GetProperty("ItemId").GetInt32());
        Assert.Equal(time.ToUniversalTime(), items[0].GetProperty("Time").GetDateTimeOffset());
        Assert.Equal(TimeSpan.Zero, items[0].GetProperty("Time").GetDateTimeOffset().Offset);
        string? cursor = page.GetProperty("NextBeforeId").GetString();
        Assert.Equal("9007199254740994", cursor);
        using HttpResponseMessage next = await browser.SendAsync(HttpMethod.Get, route + uid + "?beforeId=" + cursor);
        JsonElement last = await next.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Null, last.GetProperty("NextBeforeId").ValueKind);
        Assert.Equal("9007199254740993", Assert.Single(last.GetProperty("Items").EnumerateArray()).GetProperty("Id").GetString());
        Assert.False(last.TryGetProperty("CapturingRadiance", out _));

        environment.Options.GachaWebExport.Enabled = false;
        using HttpResponseMessage disabled = await browser.SendAsync(HttpMethod.Get, route + uid);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, disabled.StatusCode);
    }

    [Fact]
    public async Task MaintainerCanConfigureAndDisableTurnstileWithoutExposingTheSecret()
    {
        const string route = "/api/web/maintenance/turnstile";
        const string replacement = "fixture-replacement-secret";
        using ExportTestEnvironment environment = new();
        await using WebApplication app = await CreateServerAsync(environment);
        using Browser browser = new(app.GetTestServer());

        using HttpResponseMessage unauthorized = await browser.SendAsync(HttpMethod.Get, route);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
        environment.Handler.Payload = LoginCaptcha;
        using HttpResponseMessage login = await browser.WriteAsync(HttpMethod.Post, Auth + "/login", new { UserName = Owner, Password, TurnstileToken });
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        int loginChecks = environment.Handler.Calls;
        using HttpResponseMessage forbidden = await browser.SendAsync(HttpMethod.Get, route);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        HutaoUser owner = await environment.Context.Users.SingleAsync(user => user.Id == 1);
        owner.IsMaintainer = true;
        await environment.Context.SaveChangesAsync();
        using HttpResponseMessage initial = await browser.SendAsync(HttpMethod.Get, route);
        JsonElement initialConfig = await initial.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(initialConfig.GetProperty("enabled").GetBoolean());
        Assert.True(initialConfig.GetProperty("hasSecret").GetBoolean());
        Assert.DoesNotContain("test-secret", initialConfig.GetRawText(), StringComparison.Ordinal);
        Guid revision = initialConfig.GetProperty("revision").GetGuid();
        var disabled = new { Revision = revision, Enabled = false, SiteKey = "replacement-site", SecretKey = replacement, AllowedHostnames = new[] { "NEW.EXAMPLE.COM" } };

        using HttpResponseMessage noCsrf = await browser.SendAsync(HttpMethod.Put, route, disabled);
        Assert.Equal(HttpStatusCode.BadRequest, noCsrf.StatusCode);
        using HttpResponseMessage disable = await browser.WriteAsync(HttpMethod.Put, route, disabled);
        Assert.Equal(HttpStatusCode.NoContent, disable.StatusCode);
        string ciphertext = (await environment.Context.TurnstileConfigurations.AsNoTracking().SingleAsync()).ProtectedSecretKey!;
        Assert.DoesNotContain(replacement, ciphertext, StringComparison.Ordinal);
        using HttpResponseMessage stale = await browser.WriteAsync(HttpMethod.Put, route, disabled);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        using HttpResponseMessage publicConfig = await browser.SendAsync(HttpMethod.Get, "/Turnstile/Config");
        JsonElement visible = (await publicConfig.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.False(visible.GetProperty("Required").GetBoolean());
        Assert.False(visible.GetProperty("Enabled").GetBoolean());
        Assert.False(visible.TryGetProperty("SecretKey", out _));
        using Browser captchaOff = new(app.GetTestServer());
        using HttpResponseMessage loginWithoutCaptcha = await captchaOff.WriteAsync(HttpMethod.Post, Auth + "/login", new { UserName = Owner, Password });
        Assert.Equal(HttpStatusCode.NoContent, loginWithoutCaptcha.StatusCode);
        string legacy = "/GachaLog/WebExport";
        using HttpResponseMessage exportConfig = await browser.SendAsync(HttpMethod.Get, legacy + "/Config");
        JsonElement exportOptions = (await exportConfig.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.True(exportOptions.GetProperty("Enabled").GetBoolean());
        Assert.False(exportOptions.GetProperty("CaptchaRequired").GetBoolean());
        using HttpResponseMessage send = await browser.SendAsync(HttpMethod.Post, legacy + "/SendCode", new { Email = Owner });
        string requestId = (await send.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("RequestId").GetString()!;
        Assert.Equal(loginChecks, environment.Handler.Calls);

        using HttpResponseMessage current = await browser.SendAsync(HttpMethod.Get, route);
        JsonElement active = await current.Content.ReadFromJsonAsync<JsonElement>();
        Assert.DoesNotContain(replacement, active.GetRawText(), StringComparison.Ordinal);
        Assert.Equal("new.example.com", active.GetProperty("allowedHostnames")[0].GetString());
        var enabled = new { Revision = active.GetProperty("revision").GetGuid(), Enabled = true, SiteKey = "replacement-site", AllowedHostnames = new[] { "new.example.com" } };
        using HttpResponseMessage restore = await browser.WriteAsync(HttpMethod.Put, route, enabled);
        Assert.Equal(HttpStatusCode.NoContent, restore.StatusCode);
        Assert.Equal(ciphertext, (await environment.Context.TurnstileConfigurations.AsNoTracking().SingleAsync()).ProtectedSecretKey);
        using HttpResponseMessage verify = await browser.SendAsync(HttpMethod.Post, legacy + "/VerifyCode", new { RequestId = requestId, Code = environment.Mailer.Code });
        Assert.Equal(HttpStatusCode.OK, verify.StatusCode);
        using HttpResponseMessage missingToken = await browser.SendAsync(HttpMethod.Post, legacy + "/SendCode", new { Email = Owner });
        Assert.Equal(HttpStatusCode.BadRequest, missingToken.StatusCode);
        Assert.Equal(loginChecks, environment.Handler.Calls);
    }

    [Fact]
    public async Task WebGithubSettingsRequireMaintainerAndControlOnlyWebCreation()
    {
        const string path = "/api/web/maintenance/settings/github";
        using ExportTestEnvironment environment = new();
        using GithubHandler github = new();
        await using WebApplication app = await CreateServerAsync(environment, github);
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
        var update = new { Enabled = true, Revision = view.GetProperty("revision").GetGuid() };
        using HttpResponseMessage missingCsrf = await admin.SendAsync(HttpMethod.Put, path, update);
        Assert.Equal(HttpStatusCode.BadRequest, missingCsrf.StatusCode);
        using HttpResponseMessage saved = await admin.WriteAsync(HttpMethod.Put, path, update);
        Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);
        using HttpResponseMessage stale = await admin.WriteAsync(HttpMethod.Put, path, update);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.False(environment.Options.Github.RegistrationEnabled);
        using HttpResponseMessage start = await visitor.WriteAsync(HttpMethod.Post, Auth + "/github", new { ReturnTo = "/account/profile/" });
        var query = await GetGithubQueryAsync(start);
        using HttpResponseMessage created = await visitor.SendAsync(HttpMethod.Get, Callback + "?code=test&state=" + query["state"]);
        Assert.Equal("/account/profile/", created.Headers.Location!.OriginalString);
        Assert.True((await environment.Context.Users.AsNoTracking().SingleAsync(user => user.UserName == GithubHandler.PrimaryEmail)).EmailConfirmed);
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_MYSQL")]
    public async Task DisableCannotOvertakeAdmittedGithubCreation()
    {
        using ExportTestEnvironment environment = new(mysql: true);
        using GithubHandler github = new();
        PauseAccountCreation gate = new();
        await using WebApplication app = await CreateServerAsync(environment, github, interceptor: gate);
        environment.Options.Github.RegistrationEnabled = true;
        using Browser browser = new(app.GetTestServer());
        using HttpResponseMessage start = await browser.WriteAsync(HttpMethod.Post, Auth + "/github", new { });
        var query = await GetGithubQueryAsync(start);
        Task<HttpResponseMessage> callback = browser.SendAsync(HttpMethod.Get, Callback + "?code=test&state=" + query["state"]);
        try
        {
            await gate.Inserting.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await environment.Context.Database.OpenConnectionAsync();
            await environment.Context.Database.ExecuteSqlRawAsync("SET SESSION innodb_lock_wait_timeout = 1");
            var error = await Assert.ThrowsAsync<MySqlConnector.MySqlException>(() => environment.Context.WebGithubSettings
                .Where(row => row.Id == 1).ExecuteUpdateAsync(set => set.SetProperty(row => row.Enabled, false)));
            Assert.Equal(1205, error.Number);
        }
        finally
        {
            gate.Resume.TrySetResult();
        }

        using HttpResponseMessage created = await callback;
        Assert.Equal("/account/", created.Headers.Location?.OriginalString);
        Assert.Equal(1, await environment.Context.WebGithubSettings.Where(row => row.Id == 1)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.Enabled, false)));
        github.Email = "second@example.com";
        github.NodeId = "second-node";
        using HttpResponseMessage next = await browser.WriteAsync(HttpMethod.Post, Auth + "/github", new { });
        var nextQuery = await GetGithubQueryAsync(next);
        using HttpResponseMessage refused = await browser.SendAsync(HttpMethod.Get, Callback + "?code=test&state=" + nextQuery["state"]);
        Assert.Contains("oauth=registrationClosed", refused.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task GithubChallengeIsBrowserBoundSingleUseAndRespectsRegistrationPolicy()
    {
        using ExportTestEnvironment environment = new();
        environment.Context.OAuthBindIdentities.Add(new()
        {
            UserId = 1, ProviderKind = OAuthProviderKind.Github, ProviderId = "node-fixture", DisplayName = "github-fixture", RefreshToken = string.Empty,
        });
        await environment.Context.SaveChangesAsync();
        using GithubHandler github = new();
        await using WebApplication app = await CreateServerAsync(environment, github);
        using Browser browser = new(app.GetTestServer());
        using Browser other = new(app.GetTestServer());
        var destination = new { Locale = "en", ReturnTo = "/account/gacha-export/" };
        string oldCookie;

        using (HttpResponseMessage start = await browser.WriteAsync(HttpMethod.Post, Auth + "/github", destination))
        {
            Assert.Equal(HttpStatusCode.OK, start.StatusCode);
            Assert.Equal(0, environment.Handler.Calls);
            var query = await GetGithubQueryAsync(start);
            string state = query["state"].ToString();
            oldCookie = browser.CookieHeader;
            using HttpResponseMessage mismatch = await other.SendAsync(HttpMethod.Get, Callback + "?code=test&state=" + state);
            Assert.Contains("oauth=expired", mismatch.Headers.Location?.OriginalString, StringComparison.Ordinal);
            Assert.Equal(0, github.ExchangeCount);

            using HttpResponseMessage completed = await browser.SendAsync(HttpMethod.Get, Callback + "?code=test&state=" + state);
            Assert.Equal(destination.ReturnTo, completed.Headers.Location?.OriginalString);
            Assert.Equal(query["code_challenge"].ToString(), github.Challenge);
            using HttpResponseMessage replay = await browser.SendAsync(HttpMethod.Get, Callback + "?code=test&state=" + state, cookieOverride: oldCookie);
            Assert.Contains("oauth=expired", replay.Headers.Location?.OriginalString, StringComparison.Ordinal);
            Assert.Equal(1, github.ExchangeCount);
        }

        using HttpResponseMessage session = await browser.SendAsync(HttpMethod.Get, Auth + "/session");
        Assert.Equal(Owner, (await session.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("userName").GetString());
        Assert.Empty(environment.Context.RefreshTokens);

        using HttpResponseMessage cancelledStart = await other.WriteAsync(HttpMethod.Post, Auth + "/github", destination);
        var cancelledAuth = await GetGithubQueryAsync(cancelledStart);
        using HttpResponseMessage cancelled = await other.SendAsync(HttpMethod.Get, Callback + "?error=access_denied&state=" + cancelledAuth["state"]);
        Assert.Contains("oauth=cancelled", cancelled.Headers.Location?.OriginalString, StringComparison.Ordinal);
        Assert.Equal(1, github.ExchangeCount);

        github.NodeId = "unlinked-node";
        using HttpResponseMessage unlinkedStart = await other.WriteAsync(HttpMethod.Post, Auth + "/github", new { Locale = "en", ReturnTo = "//example.net/" });
        var unlinkedAuth = await GetGithubQueryAsync(unlinkedStart);
        using HttpResponseMessage unlinked = await other.SendAsync(HttpMethod.Get, Callback + "?code=test&state=" + unlinkedAuth["state"]);
        Assert.Contains("oauth=registrationClosed", unlinked.Headers.Location?.OriginalString, StringComparison.Ordinal);
        Assert.DoesNotContain("example.net", unlinked.Headers.Location?.OriginalString, StringComparison.Ordinal);
        using HttpResponseMessage anonymous = await other.SendAsync(HttpMethod.Get, Auth + "/session");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    [Fact]
    public async Task GithubBindingRequiresSameSessionAndPreservesExistingOwner()
    {
        const string bind = Auth + "/github/bind";
        using ExportTestEnvironment environment = new();
        environment.Handler.Payload = LoginCaptcha;
        environment.Context.OAuthBindIdentities.Add(new()
        {
            UserId = 2, ProviderKind = OAuthProviderKind.Github, ProviderId = "owned-node", DisplayName = "other", RefreshToken = string.Empty,
        });
        await environment.Context.SaveChangesAsync();
        using GithubHandler github = new();
        await using WebApplication app = await CreateServerAsync(environment, github);
        using Browser browser = new(app.GetTestServer());
        var credentials = new { UserName = Owner, Password, TurnstileToken };

        using HttpResponseMessage anonymous = await browser.WriteAsync(HttpMethod.Post, bind);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using HttpResponseMessage login = await browser.WriteAsync(HttpMethod.Post, Auth + "/login", credentials);
        login.EnsureSuccessStatusCode();
        using HttpResponseMessage noCsrf = await browser.SendAsync(HttpMethod.Post, bind);
        Assert.Equal(HttpStatusCode.BadRequest, noCsrf.StatusCode);

        using HttpResponseMessage oldStart = await browser.WriteAsync(HttpMethod.Post, bind);
        var oldQuery = await GetGithubQueryAsync(oldStart);
        using HttpResponseMessage newLogin = await browser.WriteAsync(HttpMethod.Post, Auth + "/login", credentials);
        newLogin.EnsureSuccessStatusCode();
        using HttpResponseMessage expired = await browser.SendAsync(HttpMethod.Get, Callback + "?code=test&state=" + oldQuery["state"]);
        Assert.Equal("/account/profile/?github=expired", expired.Headers.Location?.OriginalString);
        Assert.Equal(0, github.ExchangeCount);

        github.NodeId = "owned-node";
        using HttpResponseMessage conflictStart = await browser.WriteAsync(HttpMethod.Post, bind);
        var conflictQuery = await GetGithubQueryAsync(conflictStart);
        using HttpResponseMessage conflict = await browser.SendAsync(HttpMethod.Get, Callback + "?code=test&state=" + conflictQuery["state"]);
        Assert.Equal("/account/profile/?github=failed", conflict.Headers.Location?.OriginalString);
        Assert.Equal(2, (await environment.Context.OAuthBindIdentities.AsNoTracking().SingleAsync()).UserId);

        github.NodeId = "new-node";
        using HttpResponseMessage start = await browser.WriteAsync(HttpMethod.Post, bind);
        var query = await GetGithubQueryAsync(start);
        string callback = Callback + "?code=test&state=" + query["state"];
        string cookie = browser.CookieHeader;
        using HttpResponseMessage linked = await browser.SendAsync(HttpMethod.Get, callback);
        Assert.Equal("/account/profile/?github=linked", linked.Headers.Location?.OriginalString);
        Assert.Equal(query["code_challenge"].ToString(), github.Challenge);
        Assert.Equal(1, (await environment.Context.OAuthBindIdentities.AsNoTracking().SingleAsync(binding => binding.ProviderId == "new-node")).UserId);

        using HttpResponseMessage replay = await browser.SendAsync(HttpMethod.Get, callback, cookieOverride: cookie);
        Assert.Equal("/account/profile/?github=expired", replay.Headers.Location?.OriginalString);
        Assert.Equal(2, github.ExchangeCount);
        using HttpResponseMessage session = await browser.SendAsync(HttpMethod.Get, Auth + "/session");
        Assert.Equal(Owner, (await session.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("userName").GetString());
        Assert.Empty(environment.Context.RefreshTokens);
    }

    [Fact]
    public async Task ProfileUnlinksOnlyTheSelectedBindingAndRequiresAPassword()
    {
        const string profile = "/api/web/account/profile";
        using ExportTestEnvironment environment = new();
        environment.Handler.Payload = LoginCaptcha;
        OAuthBindIdentity ownerBinding = new()
        {
            UserId = 1, ProviderKind = OAuthProviderKind.Github, ProviderId = "owner-node", DisplayName = "owner-github", RefreshToken = "fixture-refresh",
        };
        OAuthBindIdentity otherBinding = new()
        {
            UserId = 2, ProviderKind = OAuthProviderKind.Github, ProviderId = "node-fixture", DisplayName = "other-github", RefreshToken = string.Empty,
        };
        environment.Context.OAuthBindIdentities.AddRange(ownerBinding, otherBinding);
        await environment.Context.SaveChangesAsync();
        using GithubHandler github = new();
        await using WebApplication app = await CreateServerAsync(environment, github);
        using Browser owner = new(app.GetTestServer());
        using Browser passwordless = new(app.GetTestServer());
        string ownerUnlink = $"{profile}/github/{ownerBinding.Id}";
        string otherUnlink = $"{profile}/github/{otherBinding.Id}";

        using HttpResponseMessage anonymous = await owner.WriteAsync(HttpMethod.Delete, ownerUnlink);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using HttpResponseMessage login = await owner.WriteAsync(HttpMethod.Post, Auth + "/login", new { UserName = Owner, Password, TurnstileToken });
        login.EnsureSuccessStatusCode();
        using HttpResponseMessage loaded = await owner.SendAsync(HttpMethod.Get, profile);
        JsonElement account = (await loaded.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("githubAccount");
        Assert.Equal("owner-github", account.GetProperty("username").GetString());
        Assert.Equal(ownerBinding.Id.ToString(), account.GetProperty("bindingId").GetString());
        Assert.Equal(2, account.EnumerateObject().Count());

        using HttpResponseMessage noCsrf = await owner.SendAsync(HttpMethod.Delete, ownerUnlink);
        Assert.Equal(HttpStatusCode.BadRequest, noCsrf.StatusCode);
        using HttpResponseMessage wrongBinding = await owner.WriteAsync(HttpMethod.Delete, otherUnlink);
        Assert.True((await wrongBinding.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("githubLinked").GetBoolean());
        using HttpResponseMessage removed = await owner.WriteAsync(HttpMethod.Delete, ownerUnlink);
        Assert.False((await removed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("githubLinked").GetBoolean());

        using HttpResponseMessage start = await passwordless.WriteAsync(HttpMethod.Post, Auth + "/github", new { ReturnTo = "/account/profile/" });
        var query = await GetGithubQueryAsync(start);
        using HttpResponseMessage callback = await passwordless.SendAsync(HttpMethod.Get, Callback + "?code=test&state=" + query["state"]);
        Assert.Equal("/account/profile/", callback.Headers.Location?.OriginalString);
        using HttpResponseMessage rejected = await passwordless.WriteAsync(HttpMethod.Delete, otherUnlink);
        Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
        Assert.Equal("githubUnlinkPasswordRequired", (await rejected.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
        Assert.Equal(otherBinding.Id, (await environment.Context.OAuthBindIdentities.AsNoTracking().SingleAsync()).Id);
    }

    [Fact]
    public async Task AccountManagementFiltersMaintainersAndOnlyChangesDeveloperIdentity()
    {
        using ExportTestEnvironment environment = new();
        await environment.Context.Users.Where(user => user.Id == 1).ExecuteUpdateAsync(setters => setters.SetProperty(user => user.IsMaintainer, true));
        environment.Context.Licenses.Add(new() { UserId = 2, ProjectUrl = "https://example.com" });
        await environment.Context.SaveChangesAsync();
        environment.Handler.Payload = LoginCaptcha;
        await using WebApplication app = await CreateServerAsync(environment);
        using Browser browser = new(app.GetTestServer());
        const string route = "/api/web/maintenance/users";
        using HttpResponseMessage anonymous = await browser.WriteAsync(HttpMethod.Post, route + "/search", new { });
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using HttpResponseMessage login = await browser.WriteAsync(HttpMethod.Post, Auth + "/login", new { UserName = Owner, Password, TurnstileToken });
        login.EnsureSuccessStatusCode();

        using HttpResponseMessage search = await browser.WriteAsync(HttpMethod.Post, route + "/search", new { Maintainer = true, Email = "OWNER" });
        search.EnsureSuccessStatusCode();
        JsonElement results = await search.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, results.GetProperty("total").GetInt32());
        Assert.True(results.GetProperty("items")[0].GetProperty("isMaintainer").GetBoolean());
        using HttpResponseMessage secondPage = await browser.WriteAsync(HttpMethod.Post, route + "/search", new { Page = 2 });
        JsonElement page = await secondPage.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, page.GetProperty("total").GetInt32());
        Assert.Empty(page.GetProperty("items").EnumerateArray());

        using HttpResponseMessage detail = await browser.SendAsync(HttpMethod.Get, route + "/2");
        JsonElement before = await detail.Content.ReadFromJsonAsync<JsonElement>();
        string? revision = before.GetProperty("account").GetProperty("revision").GetString();
        var staleRevocation = new { Enabled = false, Revision = Guid.NewGuid().ToString(), Reason = "License withdrawn" };
        using HttpResponseMessage pendingRevocation = await browser.WriteAsync(HttpMethod.Put, route + "/2/developer", staleRevocation);
        Assert.Equal(HttpStatusCode.Conflict, pendingRevocation.StatusCode);
        Assert.Equal(ReviewStatus.Pending, await environment.Context.Licenses.Where(item => item.UserId == 2).Select(item => item.Status).SingleAsync());

        var change = new { Enabled = true, Revision = revision, Reason = "Review verified", IsMaintainer = true };
        using HttpResponseMessage withoutCsrf = await browser.SendAsync(HttpMethod.Put, route + "/2/developer", change);
        Assert.Equal(HttpStatusCode.BadRequest, withoutCsrf.StatusCode);
        using HttpResponseMessage grant = await browser.WriteAsync(HttpMethod.Put, route + "/2/developer", change);
        Assert.Equal(HttpStatusCode.NoContent, grant.StatusCode);
        using HttpResponseMessage granted = await browser.SendAsync(HttpMethod.Get, route + "/2");
        JsonElement after = await granted.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(after.GetProperty("account").GetProperty("isMaintainer").GetBoolean());
        Assert.True(after.GetProperty("account").GetProperty("isLicensedDeveloper").GetBoolean());
        Assert.Equal("developerGranted", after.GetProperty("history")[0].GetProperty("action").GetString());

        using HttpResponseMessage revoke = await browser.WriteAsync(HttpMethod.Put, route + "/2/developer", new
        {
            Enabled = false, Revision = after.GetProperty("account").GetProperty("revision").GetString(), Reason = "License withdrawn",
        });
        revoke.EnsureSuccessStatusCode();
        Assert.False(await environment.Context.Users.Where(user => user.Id == 2).Select(user => user.IsLicensedDeveloper).SingleAsync());
        Assert.Equal(ReviewStatus.Revoked, await environment.Context.Licenses.Where(item => item.UserId == 2).Select(item => item.Status).SingleAsync());
        using HttpResponseMessage repeatRevocation = await browser.WriteAsync(HttpMethod.Put, route + "/2/developer", staleRevocation);
        Assert.Equal(HttpStatusCode.NoContent, repeatRevocation.StatusCode);
        Assert.Equal(2, await environment.Context.AccountManagementAudits.CountAsync(item => item.UserId == 2));

        await environment.Context.Users.Where(user => user.Id == 1).ExecuteUpdateAsync(setters => setters.SetProperty(user => user.IsMaintainer, false));
        using HttpResponseMessage revoked = await browser.SendAsync(HttpMethod.Get, route + "/2");
        Assert.Equal(HttpStatusCode.Forbidden, revoked.StatusCode);
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_MYSQL")]
    public async Task DeveloperLicenseReviewAllowsRetryAndSerializesCompetingWrites()
    {
        const string license = "/api/web/account/developer-license";
        const string queue = "/api/web/maintenance/developer-licenses";
        using ExportTestEnvironment environment = new(mysql: true);
        environment.Handler.Payload = LoginCaptcha;
        await environment.Context.Users.Where(user => user.Id == 1).ExecuteUpdateAsync(setters => setters.SetProperty(user => user.IsMaintainer, true));
        environment.Context.OAuthBindIdentities.Add(new()
        {
            UserId = 2, ProviderKind = OAuthProviderKind.Github, ProviderId = "fixture-developer", DisplayName = "linked-developer", RefreshToken = string.Empty,
        });
        await environment.Context.SaveChangesAsync();
        await using WebApplication app = await CreateServerAsync(environment);
        using (IServiceScope scope = app.Services.CreateScope())
        {
            UserManager<HutaoUser> users = scope.ServiceProvider.GetRequiredService<UserManager<HutaoUser>>();
            Assert.True((await users.AddPasswordAsync((await users.FindByNameAsync("other@example.com"))!, Password)).Succeeded);
        }

        using Browser applicant = new(app.GetTestServer());
        using Browser applicantTab = new(app.GetTestServer());
        using Browser maintainer = new(app.GetTestServer());
        using Browser maintainerTab = new(app.GetTestServer());
        await SignInAsync(applicant, "other@example.com");
        await SignInAsync(applicantTab, "other@example.com");
        await SignInAsync(maintainer, Owner);
        await SignInAsync(maintainerTab, Owner);

        using HttpResponseMessage own = await applicant.SendAsync(HttpMethod.Get, license);
        Assert.Equal("linked-developer", (await own.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("githubUsername").GetString());
        using HttpResponseMessage forbidden = await applicant.SendAsync(HttpMethod.Get, queue);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        using HttpResponseMessage withoutCsrf = await applicant.SendAsync(HttpMethod.Post, license, LicenseApplicationFixture());
        Assert.Equal(HttpStatusCode.BadRequest, withoutCsrf.StatusCode);
        using HttpResponseMessage incomplete = await applicant.WriteAsync(HttpMethod.Post, license, new { ProjectUrl = "https://example.com/project" });
        Assert.Equal(HttpStatusCode.BadRequest, incomplete.StatusCode);
        using HttpResponseMessage missingDeclaration = await applicant.WriteAsync(HttpMethod.Post, license, LicenseApplicationFixture(declarations: false));
        Assert.Equal(HttpStatusCode.BadRequest, missingDeclaration.StatusCode);

        HttpResponseMessage[] submissions = await Task.WhenAll(
            applicant.WriteAsync(HttpMethod.Post, license, LicenseApplicationFixture()),
            applicantTab.WriteAsync(HttpMethod.Post, license, LicenseApplicationFixture()));
        using HttpResponseMessage first = submissions[0];
        using HttpResponseMessage second = submissions[1];
        Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.Conflict], submissions.Select(response => response.StatusCode).Order().ToArray());

        using HttpResponseMessage pending = await maintainer.SendAsync(HttpMethod.Get, queue);
        JsonElement application = Assert.Single((await pending.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items").EnumerateArray());
        Assert.False(application.GetProperty("legacy").GetBoolean());
        Assert.Equal("editable-developer", application.GetProperty("githubUsername").GetString());
        Assert.Equal("other", application.GetProperty("projectRole").GetString());
        string decision = queue + "/" + application.GetProperty("id").GetString() + "/review";
        using HttpResponseMessage noReason = await maintainer.WriteAsync(HttpMethod.Post, decision, new { Approve = false });
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);
        using HttpResponseMessage reject = await maintainer.WriteAsync(HttpMethod.Post, decision, new { Approve = false, Reason = "Please add attribution." });
        Assert.Equal(HttpStatusCode.NoContent, reject.StatusCode);
        using HttpResponseMessage rejected = await applicantTab.SendAsync(HttpMethod.Get, license);
        var rejectedApplication = (await rejected.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("application");
        Assert.Equal("rejected", rejectedApplication.GetProperty("status").GetString());
        Assert.Equal("Please add attribution.", rejectedApplication.GetProperty("rejectionReason").GetString());

        using HttpResponseMessage retry = await applicant.WriteAsync(HttpMethod.Post, license, LicenseApplicationFixture());
        Assert.Equal(HttpStatusCode.NoContent, retry.StatusCode);
        using HttpResponseMessage nextPending = await maintainer.SendAsync(HttpMethod.Get, queue);
        JsonElement next = Assert.Single((await nextPending.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items").EnumerateArray());
        string nextDecision = queue + "/" + next.GetProperty("id").GetString() + "/review";
        HttpResponseMessage[] reviews = await Task.WhenAll(
            maintainer.WriteAsync(HttpMethod.Post, nextDecision, new { Approve = true }),
            maintainerTab.WriteAsync(HttpMethod.Post, nextDecision, new { Approve = true }));
        using HttpResponseMessage firstReview = reviews[0];
        using HttpResponseMessage secondReview = reviews[1];
        Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.Conflict], reviews.Select(response => response.StatusCode).Order().ToArray());

        using HttpResponseMessage approved = await applicant.SendAsync(HttpMethod.Get, license);
        Assert.True((await approved.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("isLicensedDeveloper").GetBoolean());
        Assert.Equal(2, await environment.Context.Licenses.CountAsync());
    }

    [Fact]
    public async Task MaintainersCanGrantServiceTimeWithoutApplyingTheSameOperationTwice()
    {
        using ExportTestEnvironment environment = new();
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        long activeExpiry = now + (15 * 86_400);
        await environment.Context.Users.Where(user => user.Id == 2).ExecuteUpdateAsync(setters => setters
            .SetProperty(user => user.GachaLogExpireAt, activeExpiry)
            .SetProperty(user => user.CdnExpireAt, now - 86_400));
        environment.Context.Users.Add(new() { Id = 3, IsLicensedDeveloper = true, CdnExpireAt = activeExpiry });
        await environment.Context.SaveChangesAsync();
        environment.Handler.Payload = LoginCaptcha;
        await using WebApplication app = await CreateServerAsync(environment);
        using Browser browser = new(app.GetTestServer());
        const string Single = "/api/web/maintenance/users/2/benefit-grants";
        const string All = "/api/web/maintenance/user-activity/benefit-grants";
        var single = new { Service = "gachaLog", Days = 2, OperationId = Guid.NewGuid() };
        var all = new { Service = "cdn", Days = 3, OperationId = Guid.NewGuid() };

        using HttpResponseMessage anonymous = await browser.WriteAsync(HttpMethod.Post, Single, single);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using HttpResponseMessage login = await browser.WriteAsync(HttpMethod.Post, Auth + "/login", new { UserName = Owner, Password, TurnstileToken });
        login.EnsureSuccessStatusCode();

        using HttpResponseMessage ordinary = await browser.WriteAsync(HttpMethod.Post, All, all);
        Assert.Equal(HttpStatusCode.Forbidden, ordinary.StatusCode);
        await environment.Context.Users.Where(user => user.Id == 1).ExecuteUpdateAsync(setters => setters.SetProperty(user => user.IsMaintainer, true));
        using HttpResponseMessage withoutCsrf = await browser.SendAsync(HttpMethod.Post, All, all);
        Assert.Equal(HttpStatusCode.BadRequest, withoutCsrf.StatusCode);
        using HttpResponseMessage invalid = await browser.WriteAsync(HttpMethod.Post, All, new { all.OperationId, all.Service, Days = 0 });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using HttpResponseMessage unknownService = await browser.WriteAsync(HttpMethod.Post, All, new { all.OperationId, Service = "other", all.Days });
        Assert.Equal(HttpStatusCode.BadRequest, unknownService.StatusCode);
        using HttpResponseMessage missingOperation = await browser.WriteAsync(HttpMethod.Post, All, new { all.Service, all.Days });
        Assert.Equal(HttpStatusCode.BadRequest, missingOperation.StatusCode);
        using HttpResponseMessage missing = await browser.WriteAsync(HttpMethod.Post, "/api/web/maintenance/users/99/benefit-grants", single);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        using HttpResponseMessage granted = await browser.WriteAsync(HttpMethod.Post, Single, single);
        granted.EnsureSuccessStatusCode();
        Assert.True(granted.Headers.CacheControl?.NoStore);
        JsonElement receipt = await granted.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, receipt.GetProperty("affectedUsers").GetInt32());
        Assert.Equal(activeExpiry + (2 * 86_400), receipt.GetProperty("expiresAt").GetInt64());
        using HttpResponseMessage replay = await browser.WriteAsync(HttpMethod.Post, Single, single);
        Assert.Equal(receipt.GetRawText(), (await replay.Content.ReadFromJsonAsync<JsonElement>()).GetRawText());
        using HttpResponseMessage wrongScope = await browser.WriteAsync(HttpMethod.Post, All, single);
        Assert.Equal(HttpStatusCode.Conflict, wrongScope.StatusCode);

        using HttpResponseMessage bulk = await browser.WriteAsync(HttpMethod.Post, All, all);
        bulk.EnsureSuccessStatusCode();
        Assert.Equal(3, (await bulk.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("affectedUsers").GetInt32());
        environment.Context.Users.Add(new() { Id = 4 });
        await environment.Context.SaveChangesAsync();
        using HttpResponseMessage bulkReplay = await browser.WriteAsync(HttpMethod.Post, All, all);
        bulkReplay.EnsureSuccessStatusCode();
        Assert.Equal(3, (await bulkReplay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("affectedUsers").GetInt32());
        Assert.Equal(2, await environment.Context.BenefitGrants.CountAsync());
        BenefitGrant audit = await environment.Context.BenefitGrants.SingleAsync(grant => grant.Id == all.OperationId);
        Assert.Equal(1, audit.ActorId);
        Assert.Null(audit.UserId);
        Assert.Equal(RedeemCodeTargetServiceType.Cdn, audit.Service);
        Assert.Equal(3, audit.Days);
        var expiries = await environment.Context.Users.OrderBy(user => user.Id).Select(user => new { user.GachaLogExpireAt, user.CdnExpireAt }).ToListAsync();
        Assert.Equal([0L, activeExpiry + (2 * 86_400), 0L, 0L], expiries.Select(user => user.GachaLogExpireAt));
        Assert.Equal([audit.CreatedAt + (3 * 86_400), audit.CreatedAt + (3 * 86_400), activeExpiry + (3 * 86_400), 0L],
            expiries.Select(user => user.CdnExpireAt));

        using HttpResponseMessage history = await browser.SendAsync(HttpMethod.Get, All);
        JsonElement bulkEntry = Assert.Single((await history.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray());
        Assert.Equal(all.OperationId, bulkEntry.GetProperty("operationId").GetGuid());
        Assert.Equal(3, bulkEntry.GetProperty("affectedUsers").GetInt32());
        using HttpResponseMessage singleHistory = await browser.SendAsync(HttpMethod.Get, Single);
        Assert.Equal(single.OperationId, Assert.Single((await singleHistory.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray()).GetProperty("operationId").GetGuid());

        using IServiceScope otherScope = app.Services.CreateScope();
        UserManager<HutaoUser> users = otherScope.ServiceProvider.GetRequiredService<UserManager<HutaoUser>>();
        HutaoUser otherUser = (await users.FindByNameAsync("other@example.com"))!;
        otherUser.IsMaintainer = true;
        Assert.True((await users.AddPasswordAsync(otherUser, Password)).Succeeded);
        using Browser other = new(app.GetTestServer());
        using HttpResponseMessage otherLogin = await other.WriteAsync(HttpMethod.Post, Auth + "/login",
            new { UserName = otherUser.UserName, Password, TurnstileToken });
        otherLogin.EnsureSuccessStatusCode();
        using HttpResponseMessage otherHistory = await other.SendAsync(HttpMethod.Get, All);
        otherHistory.EnsureSuccessStatusCode();
        Assert.Empty((await otherHistory.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray());
        using HttpResponseMessage otherRetry = await other.WriteAsync(HttpMethod.Post, All, all);
        Assert.Equal(HttpStatusCode.Conflict, otherRetry.StatusCode);

        await environment.Context.Users.Where(user => user.Id == 1).ExecuteUpdateAsync(setters => setters.SetProperty(user => user.IsMaintainer, false));
        using HttpResponseMessage revoked = await browser.WriteAsync(HttpMethod.Post, All, all);
        Assert.Equal(HttpStatusCode.Forbidden, revoked.StatusCode);
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_MYSQL")]
    public async Task BenefitGrantsRollBackAsAUnitAndComposeWithConcurrentRedemptions()
    {
        using ExportTestEnvironment environment = new(mysql: true);
        long maxExpiry = DateTimeOffset.MaxValue.ToUnixTimeSeconds();
        long activeExpiry = DateTimeOffset.UtcNow.AddDays(10).ToUnixTimeSeconds();
        await environment.Context.Users.Where(user => user.Id == 1).ExecuteUpdateAsync(setters => setters.SetProperty(user => user.GachaLogExpireAt, maxExpiry));
        await environment.Context.Users.Where(user => user.Id == 2).ExecuteUpdateAsync(setters => setters.SetProperty(user => user.GachaLogExpireAt, activeExpiry));

        const string Code = "11111111-2222-3333";
        environment.Context.RedeemCodes.Add(new()
        {
            Code = Code, Creator = "fixture", Description = "fixture", ServiceType = RedeemCodeTargetServiceType.GachaLog,
            Value = 7, CreateTime = DateTimeOffset.UtcNow,
        });
        await environment.Context.SaveChangesAsync();
        await using WebApplication app = await CreateServerAsync(environment);
        BenefitGrantRequest all = new() { Service = "gachaLog", Days = 3, OperationId = Guid.NewGuid() };

        var rejected = await GrantAsync(null, all);
        Assert.Equal(AccountManagementResult.Invalid, rejected.Result);
        Assert.Empty(await environment.Context.BenefitGrants.ToListAsync());
        Assert.Equal([maxExpiry, activeExpiry], await environment.Context.Users.OrderBy(user => user.Id).Select(user => user.GachaLogExpireAt).ToListAsync());

        await environment.Context.Users.Where(user => user.Id == 1).ExecuteUpdateAsync(setters => setters.SetProperty(user => user.GachaLogExpireAt, 0));
        BenefitGrantRequest single = new() { Service = "gachaLog", Days = 2, OperationId = Guid.NewGuid() };
        using IServiceScope redemption = app.Services.CreateScope();
        Task<RedeemUseResponse> redeem = redemption.ServiceProvider.GetRequiredService<RedeemService>().UseRedeemCodeAsync(2, Code);
        var grants = await Task.WhenAll(GrantAsync(null, all), GrantAsync(null, all), GrantAsync(2, single));
        Assert.All(grants, result => Assert.Equal(AccountManagementResult.Success, result.Result));
        Assert.Equal(2, grants[0].Grant?.AffectedUsers);
        Assert.Equal(grants[0].Grant?.Id, grants[1].Grant?.Id);
        Assert.Equal(RedeemStatus.Ok, (await redeem).Status);
        Assert.Equal(2, await environment.Context.BenefitGrants.CountAsync());
        Assert.Equal(activeExpiry + (12 * 86_400), await environment.Context.Users.Where(user => user.Id == 2).Select(user => user.GachaLogExpireAt).SingleAsync());

        async Task<(AccountManagementResult Result, BenefitGrant? Grant)> GrantAsync(int? target, BenefitGrantRequest request)
        {
            using IServiceScope scope = app.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<BenefitGrantService>().GrantAsync(1, target, request, default);
        }
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_MYSQL")]
    public async Task PaidRenewalsReloadBothExpiriesAfterAConcurrentGrant()
    {
        using ExportTestEnvironment environment = new(mysql: true);
        long expiry = DateTimeOffset.UtcNow.AddDays(10).ToUnixTimeSeconds();
        await environment.Context.Users.Where(user => user.Id == 1).ExecuteUpdateAsync(setters => setters
            .SetProperty(user => user.GachaLogExpireAt, expiry)
            .SetProperty(user => user.CdnExpireAt, expiry)
            .SetProperty(user => user.SecurityStamp, "paid-renewal-fixture"));

        PaidRenewalGate gate = new();
        ServiceCollection services = new();
        string connection = environment.Context.Database.GetConnectionString()!;
        services.AddDbContext<AppDbContext>(options => options.UseMySql(connection, new MySqlServerVersion(new Version(8, 4, 0)))
            .AddInterceptors(gate));
        services.AddIdentityCore<HutaoUser>().AddEntityFrameworkStores<AppDbContext>();
        await using ServiceProvider provider = services.BuildServiceProvider();
        AfdianOrderInformation order = new() { UserName = Owner, OrderCount = 1 };
        Task<TermExtendResult> gacha = new GachaLogExpireService(provider).ExtendGachaLogTermForAfdianOrderAsync(order).AsTask();
        Task<TermExtendResult> cdn = new CdnExpireService(provider).ExtendCdnTermForAfdianOrderAsync(order).AsTask();
        try
        {
            await gate.BothPurchasesRead.Task.WaitAsync(TimeSpan.FromSeconds(10));
            BenefitGrantService grants = new(environment.Context);
            foreach (string service in new[] { "gachaLog", "cdn" })
            {
                var granted = await grants.GrantAsync(1, null, new() { Service = service, Days = 3, OperationId = Guid.NewGuid() }, default);
                Assert.Equal(AccountManagementResult.Success, granted.Result);
            }
        }
        finally
        {
            gate.Resume.TrySetResult();
        }

        var purchases = await Task.WhenAll(gacha, cdn);
        Assert.All(purchases, result =>
        {
            Assert.Equal(TermExtendResultKind.Ok, result.Kind);
            Assert.Equal(expiry + (33 * 86_400), result.ExpiredAt.ToUnixTimeSeconds());
        });
        var user = await environment.Context.Users.Where(user => user.Id == 1)
            .Select(user => new { user.GachaLogExpireAt, user.CdnExpireAt }).SingleAsync();
        Assert.Equal(expiry + (33 * 86_400), user.GachaLogExpireAt);
        Assert.Equal(expiry + (33 * 86_400), user.CdnExpireAt);
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_REDIS")]
    public Task AccountEmailRecoveryReplacesCredentialsOnlyAfterMailboxConfirmation()
    {
        return VerifyAccountEmailRecoveryAsync(mysql: false);
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_MYSQL", "HUTAO_EXPORT_TEST_REDIS")]
    public Task AccountEmailRecoveryUsesMySqlAndRedis()
    {
        return VerifyAccountEmailRecoveryAsync(mysql: true);
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_MYSQL", "HUTAO_EXPORT_TEST_REDIS")]
    public async Task ProfileChangesAndMailboxRecoveryPreserveGithubAndRotateCredentials()
    {
        const string profile = "/api/web/account/profile";
        const string reset = Auth + "/password-reset";
        const string changedEmail = "new-profile@example.com";
        const string recoveredPassword = "RecoveredPassword!2";
        const string changedPassword = "UpdatedPassword!3";
        await using WebAccountRedisNamespace redis = new();
        using ExportTestEnvironment environment = new(mysql: true);
        environment.Options.RedisAddress = redis.ConnectionString;
        environment.Handler.Payload = LoginCaptcha;
        environment.Context.OAuthBindIdentities.Add(new()
        {
            UserId = 1, ProviderKind = OAuthProviderKind.Github, ProviderId = "node-fixture", DisplayName = "fixture", RefreshToken = string.Empty,
        });
        environment.Context.RefreshTokens.Add(new() { UserId = 1, Token = "profile-refresh", DeviceId = "device", ExpiresAt = DateTime.UtcNow.AddDays(1) });
        await environment.Context.SaveChangesAsync();
        ProfileMailer mailer = new();
        using GithubHandler github = new();
        await using WebApplication app = await CreateServerAsync(environment, github, profile: (mailer, redis));
        using Browser browser = new(app.GetTestServer());
        using Browser anonymous = new(app.GetTestServer());

        using HttpResponseMessage anonymousProfile = await anonymous.SendAsync(HttpMethod.Get, profile);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousProfile.StatusCode);
        using HttpResponseMessage login = await browser.WriteAsync(HttpMethod.Post, Auth + "/login", new { UserName = Owner, Password, TurnstileToken });
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        using HttpResponseMessage original = await browser.SendAsync(HttpMethod.Get, profile);
        var originalData = await original.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(originalData.GetProperty("emailVerified").GetBoolean());
        Assert.True(originalData.GetProperty("githubLinked").GetBoolean());

        using HttpResponseMessage missingCsrf = await browser.SendAsync(HttpMethod.Post, profile + "/code", new { Purpose = "verifyEmail" });
        Assert.Equal(HttpStatusCode.BadRequest, missingCsrf.StatusCode);
        var verification = await SendProfileCodeAsync(browser, mailer, profile + "/code", new { Purpose = "verifyEmail" }, Owner, WebAccountCodePurpose.VerifyEmail);
        using HttpResponseMessage confirmed = await browser.WriteAsync(HttpMethod.Post, profile + "/verify-email", verification);
        Assert.Equal(HttpStatusCode.NoContent, confirmed.StatusCode);
        using HttpResponseMessage repeated = await browser.WriteAsync(HttpMethod.Post, profile + "/verify-email", verification);
        Assert.Equal(HttpStatusCode.BadRequest, repeated.StatusCode);

        using HttpResponseMessage wrongAction = await anonymous.WriteAsync(HttpMethod.Post, reset + "/code", new { Email = Owner, TurnstileToken });
        Assert.Equal(HttpStatusCode.BadRequest, wrongAction.StatusCode);
        environment.Handler.Payload = """{"success":true,"hostname":"export.example.com","action":"web_password_reset"}""";
        using HttpResponseMessage missing = await anonymous.WriteAsync(HttpMethod.Post, reset + "/code", new { Email = "unknown-profile@example.com", TurnstileToken });
        Assert.Equal(HttpStatusCode.Accepted, missing.StatusCode);
        var missingData = await missing.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Matches("^[a-f0-9]{32}$", missingData.GetProperty("requestId").GetString()!);
        Assert.Equal(60, missingData.GetProperty("retryAfter").GetInt32());
        var staleReset = await SendProfileCodeAsync(anonymous, mailer, reset + "/code", new { Email = Owner, TurnstileToken }, Owner, WebAccountCodePurpose.ResetPassword);
        using HttpResponseMessage limited = await anonymous.WriteAsync(HttpMethod.Post, reset + "/code", new { Email = Owner, TurnstileToken });
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.NotNull(limited.Headers.RetryAfter);

        using HttpResponseMessage duplicate = await browser.WriteAsync(HttpMethod.Post, profile + "/code", new { Purpose = "changeEmailNew", Email = "other@example.com" });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        var current = await SendProfileCodeAsync(browser, mailer, profile + "/code", new { Purpose = "changeEmailCurrent" }, Owner, WebAccountCodePurpose.ChangeEmailCurrent);
        var next = await SendProfileCodeAsync(browser, mailer, profile + "/code", new { Purpose = "changeEmailNew", Email = changedEmail }, changedEmail, WebAccountCodePurpose.ChangeEmailNew);
        using HttpResponseMessage swappedCodes = await browser.WriteAsync(HttpMethod.Post, profile + "/change-email",
            new { Email = changedEmail, CurrentEmail = next, NewEmail = current });
        Assert.Equal(HttpStatusCode.BadRequest, swappedCodes.StatusCode);
        string oldCookie = browser.CookieHeader;
        using HttpResponseMessage changed = await browser.WriteAsync(HttpMethod.Post, profile + "/change-email",
            new { Email = changedEmail, CurrentEmail = current, NewEmail = next });
        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);
        using HttpResponseMessage staleSession = await browser.SendAsync(HttpMethod.Get, profile, cookieOverride: oldCookie);
        Assert.Equal(HttpStatusCode.Unauthorized, staleSession.StatusCode);
        Assert.Empty(await environment.Context.RefreshTokens.AsNoTracking().ToArrayAsync());

        using HttpResponseMessage staleCode = await anonymous.WriteAsync(HttpMethod.Post, reset, new { Email = Owner, Password = recoveredPassword, Verification = staleReset });
        Assert.Equal(HttpStatusCode.BadRequest, staleCode.StatusCode);
        var mailed = await SendProfileCodeAsync(anonymous, mailer, reset + "/code", new { Email = changedEmail, TurnstileToken }, changedEmail, WebAccountCodePurpose.ResetPassword);
        var recovery = new { Email = changedEmail, Password = recoveredPassword, Verification = mailed };
        HttpResponseMessage[] contenders = await Task.WhenAll(
            anonymous.WriteAsync(HttpMethod.Post, reset, recovery),
            browser.WriteAsync(HttpMethod.Post, reset, recovery));
        Assert.Single(contenders, result => result.StatusCode == HttpStatusCode.NoContent);
        Assert.Single(contenders, result => result.StatusCode == HttpStatusCode.BadRequest);
        foreach (HttpResponseMessage contender in contenders)
        {
            contender.Dispose();
        }

        using HttpResponseMessage noSession = await anonymous.SendAsync(HttpMethod.Get, Auth + "/session");
        Assert.Equal(HttpStatusCode.Unauthorized, noSession.StatusCode);
        using HttpResponseMessage start = await browser.WriteAsync(HttpMethod.Post, Auth + "/github", new { ReturnTo = profile.Replace("/api/web", string.Empty) + "/" });
        var query = await GetGithubQueryAsync(start);
        using HttpResponseMessage completed = await browser.SendAsync(HttpMethod.Get, Callback + "?code=test&state=" + query["state"]);
        Assert.Equal("/account/profile/", completed.Headers.Location?.OriginalString);
        using HttpResponseMessage currentProfile = await browser.SendAsync(HttpMethod.Get, profile);
        var data = await currentProfile.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(changedEmail, data.GetProperty("email").GetString());
        Assert.True(data.GetProperty("emailVerified").GetBoolean());
        Assert.True(data.GetProperty("githubLinked").GetBoolean());

        using HttpResponseMessage wrongPassword = await browser.WriteAsync(HttpMethod.Post, profile + "/password", new { CurrentPassword = Password, Password = changedPassword });
        Assert.Equal(HttpStatusCode.BadRequest, wrongPassword.StatusCode);
        using HttpResponseMessage updated = await browser.WriteAsync(HttpMethod.Post, profile + "/password", new { CurrentPassword = recoveredPassword, Password = changedPassword });
        Assert.Equal(HttpStatusCode.NoContent, updated.StatusCode);
        environment.Handler.Payload = LoginCaptcha;
        using HttpResponseMessage signedBackIn = await browser.WriteAsync(HttpMethod.Post, Auth + "/login", new { UserName = changedEmail, Password = changedPassword, TurnstileToken });
        Assert.Equal(HttpStatusCode.NoContent, signedBackIn.StatusCode);
        Assert.Equal(1, (await environment.Context.OAuthBindIdentities.AsNoTracking().SingleAsync()).UserId);
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_MYSQL", "HUTAO_EXPORT_TEST_REDIS")]
    public async Task WebRegistrationVerifiesMailboxCreatesSessionAndPreservesConsent()
    {
        const string register = Auth + "/register";
        const string email = "new-password@example.com";
        string destination = "/desktop-authorize/?request=" + new string('a', 43);
        await using WebAccountRedisNamespace redis = new();
        using ExportTestEnvironment environment = new(mysql: true);
        environment.Options.RedisAddress = redis.ConnectionString;
        ProfileMailer mailer = new();
        using GithubHandler github = new();
        await using WebApplication app = await CreateServerAsync(environment, github, profile: (mailer, redis));
        using Browser browser = new(app.GetTestServer());
        using Browser other = new(app.GetTestServer());
        environment.Options.Github.RegistrationEnabled = true;
        environment.Options.Github.RequestEmailScope = true;

        using HttpResponseMessage csrf = await browser.SendAsync(HttpMethod.Post, register + "/code", new { Email = email, TurnstileToken });
        Assert.Equal(HttpStatusCode.BadRequest, csrf.StatusCode);
        environment.Handler.Payload = LoginCaptcha;
        using HttpResponseMessage wrongAction = await browser.WriteAsync(HttpMethod.Post, register + "/code", new { Email = email, TurnstileToken });
        Assert.Equal(HttpStatusCode.BadRequest, wrongAction.StatusCode);
        environment.Handler.Payload = """{"success":true,"hostname":"export.example.com","action":"web_register"}""";
        using HttpResponseMessage existing = await browser.WriteAsync(HttpMethod.Post, register + "/code", new { Email = Owner, TurnstileToken });
        Assert.Equal(HttpStatusCode.Accepted, existing.StatusCode);
        var existingData = await existing.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Matches("^[0-9a-f]{32}$", existingData.GetProperty("requestId").GetString()!);
        Assert.Equal(60, existingData.GetProperty("retryAfter").GetInt32());

        async Task<WebEmailCode> RequestCodeAsync(string address)
        {
            return await SendProfileCodeAsync(browser, mailer, register + "/code", new { Email = address, TurnstileToken }, address, WebAccountCodePurpose.Register);
        }

        const string expiredEmail = "expired@example.com";
        WebEmailCode expiredProof = await RequestCodeAsync(expiredEmail);
        using (var connection = await StackExchange.Redis.ConnectionMultiplexer.ConnectAsync(redis.ConnectionString))
        {
            var database = connection.GetDatabase(15);
            string key = redis.Prefix + "code:" + expiredProof.RequestId;
            var lifetime = await database.KeyTimeToLiveAsync(key);
            Assert.InRange(lifetime!.Value, TimeSpan.FromMinutes(9), TimeSpan.FromMinutes(10));
            Assert.True(await database.KeyExpireAsync(key, TimeSpan.Zero));
        }

        using HttpResponseMessage expired = await browser.WriteAsync(HttpMethod.Post, register + "/password",
            new { Email = expiredEmail, Password, Verification = expiredProof });
        Assert.Equal(HttpStatusCode.BadRequest, expired.StatusCode);
        Assert.False(await environment.Context.Users.AnyAsync(user => user.UserName == expiredEmail));

        var proof = await RequestCodeAsync(email);
        using HttpResponseMessage limited = await browser.WriteAsync(HttpMethod.Post, register + "/code", new { Email = email, TurnstileToken });
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        var passwordRequest = new { Email = email, Password, Verification = proof };
        HttpResponseMessage[] attempts = await Task.WhenAll(browser.WriteAsync(HttpMethod.Post, register + "/password", passwordRequest),
            other.WriteAsync(HttpMethod.Post, register + "/password", passwordRequest));
        Assert.Single(attempts, response => response.StatusCode == HttpStatusCode.NoContent);
        Assert.Single(attempts, response => response.StatusCode == HttpStatusCode.BadRequest);
        using HttpResponseMessage session = await (attempts[0].IsSuccessStatusCode ? browser : other).SendAsync(HttpMethod.Get, Auth + "/session");
        Assert.Equal(email, (await session.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("userName").GetString());
        foreach (HttpResponseMessage response in attempts)
        {
            response.Dispose();
        }

        async Task<string> StartGithubAsync(bool needsEmail = true)
        {
            using HttpResponseMessage start = await browser.WriteAsync(HttpMethod.Post, Auth + "/github", new { ReturnTo = destination });
            var query = await GetGithubQueryAsync(start);
            Assert.False(query.ContainsKey("scope"));
            string callback = Callback + "?code=test&state=" + query["state"];
            if (!needsEmail)
            {
                return callback;
            }

            using HttpResponseMessage more = await browser.SendAsync(HttpMethod.Get, callback);
            var consent = more.Headers.Location!;
            Assert.Equal("github.com", consent.Host);
            var next = QueryHelpers.ParseQuery(consent.Query);
            Assert.Equal("user:email", next["scope"].ToString());
            Assert.NotEqual(query["state"], next["state"]);
            return Callback + "?code=test&state=" + next["state"];
        }

        string switched = await StartGithubAsync();
        github.NodeId = "different-identity";
        using HttpResponseMessage rejectedSwitch = await browser.SendAsync(HttpMethod.Get, switched);
        Assert.Contains("oauth=failed", rejectedSwitch.Headers.Location!.OriginalString);
        github.NodeId = "node-fixture";
        string disabled = await StartGithubAsync();
        environment.Options.Github.RegistrationEnabled = false;
        using HttpResponseMessage stopped = await browser.SendAsync(HttpMethod.Get, disabled);
        Assert.Contains("oauth=registrationClosed", stopped.Headers.Location!.OriginalString);
        github.EmailVerified = false;
        environment.Options.Github.RegistrationEnabled = true;
        using HttpResponseMessage unverified = await browser.SendAsync(HttpMethod.Get, await StartGithubAsync());
        Assert.Contains("oauth=emailRequired", unverified.Headers.Location!.OriginalString);
        github.EmailVerified = true;
        string callback = await StartGithubAsync();
        using HttpResponseMessage foreignBrowser = await other.SendAsync(HttpMethod.Get, callback);
        Assert.Contains("oauth=expired", foreignBrowser.Headers.Location!.OriginalString);
        using HttpResponseMessage registered = await browser.SendAsync(HttpMethod.Get, callback);
        Assert.Equal(destination, registered.Headers.Location!.OriginalString);
        using HttpResponseMessage reused = await browser.SendAsync(HttpMethod.Get, callback);
        Assert.Contains("oauth=expired", reused.Headers.Location!.OriginalString);
        using HttpResponseMessage githubSession = await browser.SendAsync(HttpMethod.Get, Auth + "/session");
        Assert.Equal(GithubHandler.PrimaryEmail, (await githubSession.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("userName").GetString());
        Assert.Empty(await environment.Context.RefreshTokens.ToArrayAsync());
        foreach (string address in new[] { email, GithubHandler.PrimaryEmail })
        {
            var user = await environment.Context.Users.AsNoTracking().SingleAsync(user => user.UserName == address);
            Assert.True(user.EmailConfirmed);
            Assert.True(user.GachaLogExpireAt > DateTimeOffset.UtcNow.AddDays(2).ToUnixTimeSeconds());
            Assert.Equal(1, await environment.Context.RegistrationRecords.CountAsync(record => record.UserName == address));
        }

        github.NodeId = "another-node";
        github.Email = email;
        environment.Options.Github.RegistrationEnabled = false;
        var legacyHasher = new PasswordHasher<HutaoUser>(Microsoft.Extensions.Options.Options.Create(
            new PasswordHasherOptions { CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV2 }));
        var existingUser = await environment.Context.Users.AsNoTracking().SingleAsync(user => user.UserName == email);
        string legacyHash = legacyHasher.HashPassword(existingUser, Password);
        Assert.Equal(PasswordVerificationResult.SuccessRehashNeeded, new PasswordHasher<HutaoUser>().VerifyHashedPassword(existingUser, legacyHash, Password));
        await environment.Context.Users.Where(user => user.Id == existingUser.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(user => user.PasswordHash, legacyHash));
        const string linkPath = Auth + "/github/link";
        using HttpResponseMessage staleMatch = await browser.SendAsync(HttpMethod.Get, await StartGithubAsync());
        Assert.StartsWith("/github-link/?", staleMatch.Headers.Location!.OriginalString);
        using HttpResponseMessage staleDetails = await browser.SendAsync(HttpMethod.Get, linkPath);
        var oldRequest = await staleDetails.Content.ReadFromJsonAsync<JsonElement>();
        string newStamp = Guid.NewGuid().ToString("N");
        await environment.Context.Users.Where(user => user.Id == existingUser.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(user => user.SecurityStamp, newStamp));
        environment.Handler.Payload = LoginCaptcha;
        using HttpResponseMessage staleProof = await browser.WriteAsync(HttpMethod.Post, linkPath,
            new { RequestId = oldRequest.GetProperty("requestId").GetString(), Password, TurnstileToken });
        Assert.Equal(HttpStatusCode.Gone, staleProof.StatusCode);
        Assert.False(await environment.Context.OAuthBindIdentities.AnyAsync(binding => binding.ProviderId == github.NodeId));

        using HttpResponseMessage matched = await browser.SendAsync(HttpMethod.Get, await StartGithubAsync());
        Assert.StartsWith("/github-link/?", matched.Headers.Location!.OriginalString);
        using HttpResponseMessage missingLink = await other.SendAsync(HttpMethod.Get, linkPath);
        Assert.Equal(HttpStatusCode.Gone, missingLink.StatusCode);
        using HttpResponseMessage details = await browser.SendAsync(HttpMethod.Get, linkPath);
        var pending = await details.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(email, pending.GetProperty("email").GetString());
        string requestId = pending.GetProperty("requestId").GetString()!;
        var confirmation = new { RequestId = requestId, Password, TurnstileToken };
        using HttpResponseMessage noCsrf = await browser.SendAsync(HttpMethod.Post, linkPath, confirmation);
        Assert.Equal(HttpStatusCode.BadRequest, noCsrf.StatusCode);
        environment.Handler.Payload = LoginCaptcha;
        var limits = Assert.IsType<MemoryWebPortalStore>(app.Services.GetRequiredService<IWebPortalStore>());
        limits.LimitedIpScope = "discord-link";
        limits.LimitedAccountScope = "discord-link";
        using HttpResponseMessage wrong = await browser.WriteAsync(HttpMethod.Post, linkPath, new { RequestId = requestId, Password = "wrong", TurnstileToken });
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.False(await environment.Context.OAuthBindIdentities.AnyAsync(binding => binding.ProviderId == github.NodeId));
        using HttpResponseMessage linked = await browser.WriteAsync(HttpMethod.Post, linkPath, confirmation);
        Assert.Equal(destination, (await linked.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("url").GetString());
        using HttpResponseMessage replay = await browser.WriteAsync(HttpMethod.Post, linkPath, confirmation);
        Assert.Equal(HttpStatusCode.Gone, replay.StatusCode);
        var unchanged = await environment.Context.Users.AsNoTracking().SingleAsync(user => user.Id == existingUser.Id);
        Assert.Equal(newStamp, unchanged.SecurityStamp);
        Assert.Equal(legacyHash, unchanged.PasswordHash);
        using HttpResponseMessage afterLink = await browser.SendAsync(HttpMethod.Get, Auth + "/session");
        Assert.Equal(email, (await afterLink.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("userName").GetString());
        github.EmailVerified = false;
        using HttpResponseMessage returning = await browser.SendAsync(HttpMethod.Get, await StartGithubAsync(needsEmail: false));
        Assert.Equal(destination, returning.Headers.Location!.OriginalString);
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_REDIS")]
    public async Task PasswordlessProfileCanSetPasswordOnlyWithCurrentMailboxProof()
    {
        const string profile = "/api/web/account/profile";
        const string email = "other@example.com";
        await using WebAccountRedisNamespace redis = new();
        using ExportTestEnvironment environment = new();
        environment.Options.RedisAddress = redis.ConnectionString;
        environment.Handler.Payload = LoginCaptcha;
        environment.Context.OAuthBindIdentities.Add(new()
        {
            UserId = 2, ProviderKind = OAuthProviderKind.Github, ProviderId = "node-fixture", DisplayName = "fixture", RefreshToken = string.Empty,
        });
        await environment.Context.SaveChangesAsync();
        ProfileMailer mailer = new();
        using GithubHandler github = new();
        await using WebApplication app = await CreateServerAsync(environment, github, profile: (mailer, redis));
        using Browser browser = new(app.GetTestServer());

        using HttpResponseMessage start = await browser.WriteAsync(HttpMethod.Post, Auth + "/github", new { ReturnTo = "/account/profile/" });
        var query = await GetGithubQueryAsync(start);
        using HttpResponseMessage completed = await browser.SendAsync(HttpMethod.Get, Callback + "?code=test&state=" + query["state"]);
        Assert.Equal("/account/profile/", completed.Headers.Location?.OriginalString);
        using HttpResponseMessage missing = await browser.WriteAsync(HttpMethod.Post, profile + "/password", new { Password });
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);

        var proof = await SendProfileCodeAsync(browser, mailer, profile + "/code", new { Purpose = "setPassword" }, email, WebAccountCodePurpose.SetPassword);
        using HttpResponseMessage set = await browser.WriteAsync(HttpMethod.Post, profile + "/password", new { Password, Verification = proof });
        Assert.Equal(HttpStatusCode.NoContent, set.StatusCode);
        using HttpResponseMessage signin = await browser.WriteAsync(HttpMethod.Post, Auth + "/login", new { UserName = email, Password, TurnstileToken });
        Assert.Equal(HttpStatusCode.NoContent, signin.StatusCode);
        using HttpResponseMessage current = await browser.SendAsync(HttpMethod.Get, profile);
        var data = await current.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(data.GetProperty("hasPassword").GetBoolean());
        Assert.True(data.GetProperty("emailVerified").GetBoolean());
        Assert.True(data.GetProperty("githubLinked").GetBoolean());
    }

    private static async Task<WebEmailCode> SendProfileCodeAsync(Browser browser, ProfileMailer mailer, string path, object request, string address, WebAccountCodePurpose purpose)
    {
        using HttpResponseMessage response = await browser.WriteAsync(HttpMethod.Post, path, request);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var data = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(60, data.GetProperty("retryAfter").GetInt32());
        var message = await mailer.Deliveries.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(address, message.Address);
        Assert.Equal(purpose, message.Purpose);
        return new() { RequestId = data.GetProperty("requestId").GetString()!, Code = message.Code };
    }

    private static async Task VerifyAccountEmailRecoveryAsync(bool mysql)
    {
        using ExportTestEnvironment environment = new(mysql);
        environment.Options.RedisAddress = Environment.GetEnvironmentVariable("HUTAO_EXPORT_TEST_REDIS")!;
        environment.Handler.Payload = LoginCaptcha;
        await environment.Context.Users.Where(user => user.Id == 1).ExecuteUpdateAsync(setters => setters.SetProperty(user => user.IsMaintainer, true));
        environment.Context.OAuthBindIdentities.Add(new()
        {
            UserId = 2, ProviderKind = OAuthProviderKind.Github, ProviderId = "recovery-test", DisplayName = "fixture", RefreshToken = string.Empty,
        });
        environment.Context.RefreshTokens.Add(new()
        {
            UserId = 2, Token = "fixture-refresh-token", DeviceId = "fixture-device", ExpiresAt = DateTimeOffset.UtcNow.AddDays(1),
        });
        await environment.Context.SaveChangesAsync();
        RecoveryMailer mailer = new() { Fail = true };
        await using WebApplication app = await CreateServerAsync(environment, recoveryMailer: mailer);
        const string usersPath = "/api/web/maintenance/users/";
        const string recoveryPath = usersPath + "2/email-recovery";
        const string confirmation = "/api/web/email-recovery/confirm";
        const string oldAddress = "other@example.com";
        const string newAddress = "recovered@example.com";
        using (IServiceScope scope = app.Services.CreateScope())
        {
            UserManager<HutaoUser> manager = scope.ServiceProvider.GetRequiredService<UserManager<HutaoUser>>();
            Assert.True((await manager.AddPasswordAsync((await manager.FindByNameAsync(oldAddress))!, Password)).Succeeded);
        }

        using Browser admin = new(app.GetTestServer());
        using Browser user = new(app.GetTestServer());
        using HttpResponseMessage adminLogin = await admin.WriteAsync(HttpMethod.Post, Auth + "/login", new { UserName = Owner, Password, TurnstileToken });
        using HttpResponseMessage oldSession = await user.WriteAsync(HttpMethod.Post, Auth + "/login", new { UserName = oldAddress, Password, TurnstileToken });
        adminLogin.EnsureSuccessStatusCode();
        oldSession.EnsureSuccessStatusCode();

        using HttpResponseMessage protectedAccount = await admin.WriteAsync(HttpMethod.Post, usersPath + "1/email-recovery", new
        {
            Address = newAddress, CurrentAddress = Owner, Reason = "Verified support case",
        });
        Assert.Equal(HttpStatusCode.Forbidden, protectedAccount.StatusCode);
        using HttpResponseMessage unsupportedAddress = await admin.WriteAsync(HttpMethod.Post, recoveryPath, new
        {
            Address = "o'connor@example.com", CurrentAddress = oldAddress, Reason = "Verified support case",
        });
        Assert.Equal(HttpStatusCode.BadRequest, unsupportedAddress.StatusCode);
        Assert.Equal("invalidRequest", (await unsupportedAddress.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
        Assert.Null(mailer.Code);
        Assert.Empty(await environment.Context.AccountEmailRecoveries.ToListAsync());

        using HttpResponseMessage failedMail = await admin.WriteAsync(HttpMethod.Post, recoveryPath, new
        {
            Address = newAddress, CurrentAddress = oldAddress, Reason = "Verified support case",
        });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failedMail.StatusCode);
        Assert.Equal(oldAddress, (await environment.Context.Users.AsNoTracking().SingleAsync(account => account.Id == 2)).UserName);
        Guid revision = await environment.Context.AccountEmailRecoveries.Select(item => item.Revision).SingleAsync();

        mailer.Fail = false;
        using HttpResponseMessage retry = await admin.WriteAsync(HttpMethod.Post, recoveryPath + "/resend", new { Revision = revision });
        retry.EnsureSuccessStatusCode();
        string expiredCode = mailer.Code!;
        Assert.Equal("https://localhost/email-recovery/", new Uri(mailer.Url!).GetLeftPart(UriPartial.Path));
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        await environment.Context.AccountEmailRecoveries.ExecuteUpdateAsync(setters => setters.SetProperty(item => item.ExpiresAt, now - 1));
        revision = await environment.Context.AccountEmailRecoveries.Select(item => item.Revision).SingleAsync();
        using HttpResponseMessage expired = await user.WriteAsync(HttpMethod.Post, confirmation, new { Code = expiredCode });
        Assert.Equal(HttpStatusCode.BadRequest, expired.StatusCode);
        using HttpResponseMessage resend = await admin.WriteAsync(HttpMethod.Post, recoveryPath + "/resend", new { Revision = revision });
        resend.EnsureSuccessStatusCode();
        Assert.NotEqual(expiredCode, mailer.Code);
        using HttpResponseMessage noCsrf = await user.SendAsync(HttpMethod.Post, confirmation, new { Code = mailer.Code });
        Assert.Equal(HttpStatusCode.BadRequest, noCsrf.StatusCode);
        if (mysql)
        {
            using Browser second = new(app.GetTestServer());
            Task<HttpResponseMessage> firstAttempt = user.WriteAsync(HttpMethod.Post, confirmation, new { Code = mailer.Code });
            Task<HttpResponseMessage> secondAttempt = second.WriteAsync(HttpMethod.Post, confirmation, new { Code = mailer.Code });
            using HttpResponseMessage first = await firstAttempt;
            using HttpResponseMessage other = await secondAttempt;
            Assert.Equal(new[] { HttpStatusCode.NoContent, HttpStatusCode.BadRequest }, new[] { first.StatusCode, other.StatusCode }.Order());
        }
        else
        {
            using HttpResponseMessage confirmed = await user.WriteAsync(HttpMethod.Post, confirmation, new { Code = mailer.Code });
            Assert.Equal(HttpStatusCode.NoContent, confirmed.StatusCode);
        }
        using HttpResponseMessage reused = await user.WriteAsync(HttpMethod.Post, confirmation, new { Code = mailer.Code });
        Assert.Equal(HttpStatusCode.BadRequest, reused.StatusCode);
        using HttpResponseMessage revoked = await user.SendAsync(HttpMethod.Get, Auth + "/session");
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
        using HttpResponseMessage newLogin = await user.WriteAsync(HttpMethod.Post, Auth + "/login", new { UserName = newAddress, Password, TurnstileToken });
        newLogin.EnsureSuccessStatusCode();
        Assert.Empty(await environment.Context.RefreshTokens.Where(item => item.UserId == 2).ToListAsync());
        Assert.True(await environment.Context.OAuthBindIdentities.AnyAsync(item => item.UserId == 2 && item.ProviderId == "recovery-test"));
        Assert.Equal(oldAddress, mailer.NoticeAddress);
        Assert.True(await environment.Context.AccountManagementAudits.AnyAsync(item => item.UserId == 2 && item.Action == "emailCompleted"));
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_MYSQL", "HUTAO_EXPORT_TEST_REDIS")]
    public async Task DesktopAuthorizationLimitsAccessAndRevokesCredentialsImmediately()
    {
        await using WebAccountRedisNamespace redis = new();
        using ExportTestEnvironment environment = new(mysql: true);
        environment.Options.RedisAddress = redis.ConnectionString;
        environment.Handler.Payload = LoginCaptcha;
        await environment.Context.Users.Where(user => user.Id == 1)
            .ExecuteUpdateAsync(setters => setters.SetProperty(user => user.IsMaintainer, true).SetProperty(user => user.IsLicensedDeveloper, true));
        await environment.Context.Users.Where(user => user.Id == 2)
            .ExecuteUpdateAsync(setters => setters.SetProperty(user => user.GachaLogExpireAt, DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeSeconds()));
        await using WebApplication app = await CreateServerAsync(environment, desktopRedisPrefix: redis.Prefix);
        using (IServiceScope scope = app.Services.CreateScope())
        {
            UserManager<HutaoUser> manager = scope.ServiceProvider.GetRequiredService<UserManager<HutaoUser>>();
            Assert.True((await manager.AddPasswordAsync((await manager.FindByNameAsync("other@example.com"))!, Password)).Succeeded);
        }

        using Browser admin = new(app.GetTestServer());
        using Browser user = new(app.GetTestServer());
        using HttpClient desktop = app.GetTestClient();
        using HttpResponseMessage adminLogin = await admin.WriteAsync(HttpMethod.Post, Auth + "/login", new { UserName = Owner, Password, TurnstileToken });
        using HttpResponseMessage userLogin = await user.WriteAsync(HttpMethod.Post, Auth + "/login", new { UserName = "other@example.com", Password, TurnstileToken });
        adminLogin.EnsureSuccessStatusCode();
        userLogin.EnsureSuccessStatusCode();

        const string management = "/api/web/maintenance/desktop-applications";
        const string grants = "/api/web/account/desktop-applications";
        const string developer = "/api/web/account/developer-applications";
        const string api = "/api/desktop-auth/";
        const string redirectUri = "http://127.0.0.1:49152/hutao/callback";
        const string allScopes = "identity profile gacha.read gacha.upload";
        var registration = new
        {
            Name = "Wish Fixture", Publisher = "Test Publisher", ProjectUrl = "https://example.com/wish",
            RedirectUri = "http://127.0.0.1/hutao/callback", Scope = allScopes,
        };
        using HttpResponseMessage denied = await user.WriteAsync(HttpMethod.Post, management, registration);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using HttpResponseMessage missingCsrf = await admin.SendAsync(HttpMethod.Post, management, registration);
        Assert.Equal(HttpStatusCode.BadRequest, missingCsrf.StatusCode);
        const string legacyScopes = "identity gacha.read gacha.upload gacha.delete";
        using HttpResponseMessage registered = await admin.WriteAsync(HttpMethod.Post, management, registration with { Scope = legacyScopes });
        Assert.Equal(HttpStatusCode.Created, registered.StatusCode);
        string registeredId = (await registered.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("clientId").GetString()!;
        using HttpResponseMessage ownerless = await admin.WriteAsync(HttpMethod.Post, developer + "/" + registeredId + "/disable");
        Assert.Equal(HttpStatusCode.NotFound, ownerless.StatusCode);

        var submission = new { SubmissionId = Guid.NewGuid(), Application = registration };
        using HttpResponseMessage unlicensed = await user.WriteAsync(HttpMethod.Post, developer, submission);
        Assert.Equal(HttpStatusCode.Forbidden, unlicensed.StatusCode);
        using HttpResponseMessage submitted = await admin.WriteAsync(HttpMethod.Post, developer, submission);
        Assert.Equal(HttpStatusCode.Created, submitted.StatusCode);
        string requestId = (await submitted.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        using HttpResponseMessage duplicate = await admin.WriteAsync(HttpMethod.Post, developer, submission);
        Assert.Equal(HttpStatusCode.OK, duplicate.StatusCode);
        Assert.Equal(requestId, (await duplicate.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString());
        using HttpResponseMessage pendingApps = await admin.SendAsync(HttpMethod.Get, management + "/requests");
        JsonElement draft = Assert.Single((await pendingApps.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items").EnumerateArray());
        Assert.Equal("pending", draft.GetProperty("status").GetString());
        Assert.False(draft.TryGetProperty("clientId", out _));
        // The old approval handler accepts only ReviewStatus.Pending.
        Assert.False(await environment.Context.DesktopApplicationRequests.AnyAsync(item => item.Id == Guid.Parse(requestId) && item.Status == ReviewStatus.Pending));
        Assert.Equal(1, await environment.Context.DesktopApplications.CountAsync());
        string clientId = requestId;

        string state = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        string verifier = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        string challenge = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

        string AuthorizePath(string scope, string redirect)
        {
            return QueryHelpers.AddQueryString(api + "authorize", new Dictionary<string, string?>
            {
                ["response_type"] = "code", ["client_id"] = clientId, ["redirect_uri"] = redirect, ["scope"] = scope,
                ["state"] = state, ["code_challenge"] = challenge, ["code_challenge_method"] = "S256",
            });
        }

        using HttpResponseMessage portless = await user.SendAsync(HttpMethod.Get, AuthorizePath("identity", "http://127.0.0.1/hutao/callback"));
        Assert.Equal(HttpStatusCode.BadRequest, portless.StatusCode);
        Assert.Equal("invalid_request", (await portless.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());

        using HttpResponseMessage unavailable = await user.SendAsync(HttpMethod.Get, AuthorizePath("identity", redirectUri));
        Assert.Equal(HttpStatusCode.BadRequest, unavailable.StatusCode);
        string reviewPath = management + "/requests/" + requestId + "/review";
        using HttpResponseMessage legacyReview = await admin.WriteAsync(HttpMethod.Post, reviewPath, new { Approve = true, ReviewedScope = allScopes });
        Assert.Equal(HttpStatusCode.Conflict, legacyReview.StatusCode);
        using HttpResponseMessage partialReview = await admin.WriteAsync(HttpMethod.Post, reviewPath, new { Approve = true, DisplayedScope = "identity gacha.read gacha.upload" });
        Assert.Equal(HttpStatusCode.Conflict, partialReview.StatusCode);
        using HttpResponseMessage approvedApp = await admin.WriteAsync(HttpMethod.Post, reviewPath, new { Approve = true, DisplayedScope = allScopes });
        Assert.Equal(HttpStatusCode.NoContent, approvedApp.StatusCode);
        using HttpResponseMessage staleReview = await admin.WriteAsync(HttpMethod.Post, reviewPath, new { Approve = false, Reason = "Outdated" });
        Assert.Equal(HttpStatusCode.Conflict, staleReview.StatusCode);
        using HttpResponseMessage ownApps = await admin.SendAsync(HttpMethod.Get, developer);
        JsonElement owned = Assert.Single((await ownApps.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray());
        Assert.Equal("approved", owned.GetProperty("status").GetString());
        clientId = owned.GetProperty("clientId").GetString()!;
        Assert.NotEqual(requestId, clientId);

        using HttpResponseMessage secondApplication = await admin.WriteAsync(HttpMethod.Post, developer, new { SubmissionId = Guid.NewGuid(), Application = registration });
        Assert.Equal(HttpStatusCode.Created, secondApplication.StatusCode);
        string secondId = (await secondApplication.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        string secondReview = management + "/requests/" + secondId + "/review";
        using HttpResponseMessage missingReason = await admin.WriteAsync(HttpMethod.Post, secondReview, new { Approve = false });
        Assert.Equal(HttpStatusCode.BadRequest, missingReason.StatusCode);
        using HttpResponseMessage rejectedApp = await admin.WriteAsync(HttpMethod.Post, secondReview, new { Approve = false, Reason = "Please document the requested scopes." });
        Assert.Equal(HttpStatusCode.NoContent, rejectedApp.StatusCode);
        using HttpResponseMessage afterRejection = await admin.SendAsync(HttpMethod.Get, developer);
        JsonElement rejected = (await afterRejection.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray()
            .Single(item => item.GetProperty("id").GetString() == secondId);
        Assert.Equal("rejected", rejected.GetProperty("status").GetString());
        Assert.Equal("Please document the requested scopes.", rejected.GetProperty("rejectionReason").GetString());
        Assert.False(rejected.TryGetProperty("clientId", out _));

        await environment.Context.Users.Where(candidate => candidate.Id == 2)
            .ExecuteUpdateAsync(setters => setters.SetProperty(candidate => candidate.IsLicensedDeveloper, true));
        using HttpResponseMessage otherApps = await user.SendAsync(HttpMethod.Get, developer);
        Assert.Empty((await otherApps.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray());
        using HttpResponseMessage otherDisable = await user.WriteAsync(HttpMethod.Post, developer + "/" + clientId + "/disable");
        Assert.Equal(HttpStatusCode.NotFound, otherDisable.StatusCode);
        await environment.Context.Users.Where(candidate => candidate.Id == 2)
            .ExecuteUpdateAsync(setters => setters.SetProperty(candidate => candidate.IsLicensedDeveloper, false));

        async Task<string> StartConsentAsync(string scope)
        {
            using HttpResponseMessage start = await user.SendAsync(HttpMethod.Get, AuthorizePath(scope, redirectUri));
            Assert.Equal(HttpStatusCode.Redirect, start.StatusCode);
            Assert.True(start.Headers.CacheControl?.NoStore);
            Uri page = new(new Uri("https://localhost"), Assert.IsType<Uri>(start.Headers.Location, exactMatch: false));
            Assert.Equal(page.PathAndQuery, WebPortalRoutes.GetDestination(page.PathAndQuery));
            string handle = QueryHelpers.ParseQuery(page.Query)["request"].ToString();
            string prefix = scope.Contains("profile", StringComparison.Ordinal) ? "v3_" : scope.Contains("gacha.delete", StringComparison.Ordinal) ? "v2_" : string.Empty;
            Assert.StartsWith(prefix, handle);
            Assert.Equal(43 + prefix.Length, handle.Length);
            return "/api/web/desktop-authorization/" + handle;
        }

        async Task<string> ApproveAsync(string scope)
        {
            string path = await StartConsentAsync(scope);
            using HttpResponseMessage unbound = await admin.SendAsync(HttpMethod.Get, path);
            Assert.Equal(HttpStatusCode.NotFound, unbound.StatusCode);
            using HttpResponseMessage displayed = await user.SendAsync(HttpMethod.Get, path);
            JsonElement details = await displayed.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("Wish Fixture", details.GetProperty("name").GetString());
            Assert.Equal("other@example.com", details.GetProperty("userName").GetString());
            Assert.Equal(scope, details.GetProperty("scope").GetString());
            using HttpResponseMessage changed = await user.WriteAsync(HttpMethod.Post, path, new { UserId = 1, Approve = true });
            Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
            using HttpResponseMessage approved = await user.WriteAsync(HttpMethod.Post, path, new { UserId = 2, Approve = true, DisplayedScope = scope });
            approved.EnsureSuccessStatusCode();
            JsonElement result = await approved.Content.ReadFromJsonAsync<JsonElement>();
            Assert.False(result.GetProperty("openApp").GetBoolean());
            Uri callback = new(result.GetProperty("callback").GetString()!);
            Assert.Equal(redirectUri, callback.GetLeftPart(UriPartial.Path));
            var query = QueryHelpers.ParseQuery(callback.Query);
            Assert.Equal(state, query["state"].ToString());
            Assert.Equal(2, query.Count);
            return query["code"].ToString();
        }

        async Task<HttpResponseMessage> ExchangeAsync(string code, string suppliedVerifier)
        {
            using FormUrlEncodedContent form = new(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code", ["client_id"] = clientId, ["redirect_uri"] = redirectUri,
                ["code"] = code, ["code_verifier"] = suppliedVerifier,
            });
            return await desktop.PostAsync(api + "token", form);
        }

        async Task<HttpResponseMessage> RefreshAsync(string refreshToken)
        {
            using FormUrlEncodedContent form = new(new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token", ["client_id"] = clientId, ["refresh_token"] = refreshToken,
            });
            return await desktop.PostAsync(api + "token", form);
        }

        async Task<HttpResponseMessage> ResourceAsync(string token, string path, object? body = null, HttpMethod? method = null)
        {
            using HttpRequestMessage request = new(method ?? (body is null ? HttpMethod.Get : HttpMethod.Post), path);
            request.Headers.Authorization = new("Bearer", token);
            request.Content = body is null ? null : JsonContent.Create(body);
            return await desktop.SendAsync(request);
        }

        using HttpResponseMessage badRedirect = await desktop.GetAsync(AuthorizePath(allScopes, "http://127.0.0.1:49152/other"));
        using HttpResponseMessage externalRedirect = await desktop.GetAsync(AuthorizePath(allScopes, "https://example.com/hutao/callback"));
        Assert.Equal(HttpStatusCode.BadRequest, badRedirect.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, externalRedirect.StatusCode);
        Assert.Null(externalRedirect.Headers.Location);

        string missingPath = await StartConsentAsync(allScopes);
        using HttpResponseMessage missingScope = await user.WriteAsync(HttpMethod.Post, missingPath, new { UserId = 2, Approve = true });
        Assert.Equal(HttpStatusCode.Conflict, missingScope.StatusCode);
        string partialPath = await StartConsentAsync(allScopes);
        using HttpResponseMessage partialScope = await user.WriteAsync(HttpMethod.Post, partialPath, new { UserId = 2, Approve = true, DisplayedScope = "identity gacha.read gacha.upload" });
        Assert.Equal(HttpStatusCode.Conflict, partialScope.StatusCode);
        using HttpResponseMessage spent = await user.SendAsync(HttpMethod.Get, partialPath);
        Assert.Equal(HttpStatusCode.NotFound, spent.StatusCode);

        string cancelledPath = await StartConsentAsync(allScopes);
        using HttpResponseMessage cancelled = await user.WriteAsync(HttpMethod.Post, cancelledPath, new { UserId = 2, Approve = false });
        Uri cancelledCallback = new((await cancelled.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("callback").GetString()!);
        Assert.Equal("access_denied", QueryHelpers.ParseQuery(cancelledCallback.Query)["error"].ToString());

        // An older server looks up plain SHA-256 digests and must not consume profile credentials.
        static string LegacyHash(string credential)
        {
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(credential)));
        }

        string code = await ApproveAsync(allScopes);
        string legacyCodeHash = LegacyHash(code);
        Assert.False(await environment.Context.DesktopGrants.AnyAsync(grant => grant.CodeHash == legacyCodeHash));
        using HttpResponseMessage wrongVerifier = await ExchangeAsync(code, new string('A', 43));
        Assert.Equal(HttpStatusCode.BadRequest, wrongVerifier.StatusCode);
        HttpResponseMessage[] exchanges = await Task.WhenAll(ExchangeAsync(code, verifier), ExchangeAsync(code, verifier));
        using HttpResponseMessage issued = Assert.Single(exchanges, response => response.StatusCode == HttpStatusCode.OK);
        using HttpResponseMessage consumed = Assert.Single(exchanges, response => response.StatusCode == HttpStatusCode.BadRequest);
        var first = (await issued.Content.ReadFromJsonAsync<DesktopTokenResponse>())!;
        Assert.True(issued.Headers.CacheControl?.NoStore);
        Assert.Equal(allScopes, first.Scope);
        string legacyRefreshHash = LegacyHash(first.RefreshToken);
        Assert.False(await environment.Context.DesktopTokens.AnyAsync(token => token.Hash == legacyRefreshHash));

        using HttpResponseMessage account = await ResourceAsync(first.AccessToken, api + "me");
        JsonElement subject = await account.Content.ReadFromJsonAsync<JsonElement>();
        Assert.NotEmpty(subject.GetProperty("sub").GetString()!);
        Assert.Single(subject.EnumerateObject());
        using HttpResponseMessage profile = await ResourceAsync(first.AccessToken, api + "profile");
        profile.EnsureSuccessStatusCode();
        JsonElement accountProfile = await profile.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("other@example.com", accountProfile.GetProperty("email").GetString());
        Assert.False(accountProfile.GetProperty("emailVerified").GetBoolean());
        Assert.False(accountProfile.GetProperty("githubLinked").GetBoolean());
        Assert.Equal(JsonValueKind.Null, accountProfile.GetProperty("githubAccount").ValueKind);
        Assert.False(accountProfile.TryGetProperty("hasPassword", out _));
        environment.Context.OAuthBindIdentities.Add(new()
        {
            UserId = 2, ProviderKind = OAuthProviderKind.Github, ProviderId = "desktop-profile", DisplayName = "octocat", RefreshToken = string.Empty,
        });
        await environment.Context.SaveChangesAsync();
        using HttpResponseMessage linkedProfile = await ResourceAsync(first.AccessToken, api + "profile");
        linkedProfile.EnsureSuccessStatusCode();
        JsonElement linked = await linkedProfile.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(linked.GetProperty("githubLinked").GetBoolean());
        Assert.Equal(4, linked.EnumerateObject().Count());
        Assert.Single(linked.GetProperty("githubAccount").EnumerateObject());
        Assert.Equal("octocat", linked.GetProperty("githubAccount").GetProperty("username").GetString());
        using HttpResponseMessage legacy = await ResourceAsync(first.AccessToken, "/GachaLog/Entries");
        Assert.Equal((int)ReturnCode.LoginFail, (await legacy.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("retcode").GetInt32());
        using HttpResponseMessage crossAccount = await ResourceAsync(first.AccessToken, api + "gacha/records/100000001");
        Assert.Equal(HttpStatusCode.NotFound, crossAccount.StatusCode);

        DateTimeOffset storedAt = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
        var upload = new
        {
            Uid = "100000003",
            Items = new[] { new { Id = "9007199254740997", ItemId = 10000002, GachaType = 400, QueryType = 301, Time = storedAt } },
        };
        var invalidUpload = upload with { Items = [upload.Items[0], upload.Items[0] with { Id = "9007199254740998", QueryType = 400 }] };
        using HttpResponseMessage incompatible = await ResourceAsync(first.AccessToken, api + "gacha/records", invalidUpload);
        Assert.Equal(HttpStatusCode.BadRequest, incompatible.StatusCode);
        Assert.Equal("invalid_records", (await incompatible.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
        Assert.False(await environment.Context.DesktopGachaItems.AnyAsync(item => item.UserId == 2 && item.Uid == upload.Uid));
        using HttpResponseMessage saved = await ResourceAsync(first.AccessToken, api + "gacha/records", upload);
        saved.EnsureSuccessStatusCode();
        Assert.Equal(1, (await saved.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("saveCount").GetInt32());
        var differentTime = upload with { Items = [upload.Items[0] with { Time = storedAt.AddHours(1) }] };
        using HttpResponseMessage retry = await ResourceAsync(first.AccessToken, api + "gacha/records", differentTime);
        Assert.Equal(0, (await retry.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("saveCount").GetInt32());
        using HttpResponseMessage archive = await ResourceAsync(first.AccessToken, api + "gacha/records/100000003");
        JsonElement record = (await archive.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("Items")[0];
        Assert.Equal("9007199254740997", record.GetProperty("Id").GetString());
        Assert.Equal(storedAt, record.GetProperty("Time").GetDateTimeOffset());
        var exported = await environment.Service.ExportAsync(new(2, "OTHER@EXAMPLE.COM"), [upload.Uid], default);
        var exportedRecords = Assert.Single(exported.Entries).Items;
        Assert.Equal(2, exportedRecords.Count);
        var exportedRecord = Assert.Single(exportedRecords, item => item.Id == "9007199254740997");
        Assert.Equal("400", exportedRecord.GachaType);
        Assert.Equal("301", exportedRecord.QueryType);

        string deletePath = api + "gacha/records/" + upload.Uid;
        using HttpResponseMessage legacyDelete = await ResourceAsync(first.AccessToken, "/GachaLog/Delete?Uid=" + upload.Uid);
        Assert.Equal((int)ReturnCode.LoginFail, (await legacyDelete.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("retcode").GetInt32());
        using HttpResponseMessage beforeUpgrade = await user.SendAsync(HttpMethod.Get, AuthorizePath("gacha.delete", redirectUri));
        Assert.Equal(HttpStatusCode.BadRequest, beforeUpgrade.StatusCode);
        var expansion = new { SubmissionId = Guid.NewGuid(), Scope = "gacha.delete" };
        string changePath = developer + "/" + clientId + "/scope-requests";
        using HttpResponseMessage submittedChange = await admin.WriteAsync(HttpMethod.Post, changePath, expansion);
        Assert.Equal(HttpStatusCode.Created, submittedChange.StatusCode);
        string changeId = (await submittedChange.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        using HttpResponseMessage retriedChange = await admin.WriteAsync(HttpMethod.Post, changePath, expansion);
        Assert.Equal(HttpStatusCode.OK, retriedChange.StatusCode);
        using HttpResponseMessage overlapping = await admin.WriteAsync(HttpMethod.Post, changePath, expansion with { SubmissionId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.Conflict, overlapping.StatusCode);
        string changeReview = management + "/requests/" + changeId + "/review";
        using HttpResponseMessage outdatedUi = await admin.WriteAsync(HttpMethod.Post, changeReview, new { Approve = true });
        Assert.Equal(HttpStatusCode.Conflict, outdatedUi.StatusCode);
        HttpResponseMessage[] reviews = await Task.WhenAll(
            admin.WriteAsync(HttpMethod.Post, changeReview, new { Approve = true, ReviewedScope = expansion.Scope }),
            admin.WriteAsync(HttpMethod.Post, changeReview, new { Approve = true, ReviewedScope = expansion.Scope }));
        using HttpResponseMessage approvedExpansion = Assert.Single(reviews, response => response.StatusCode == HttpStatusCode.NoContent);
        using HttpResponseMessage staleExpansion = Assert.Single(reviews, response => response.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(2, await environment.Context.DesktopApplications.CountAsync());
        using HttpResponseMessage oldGrant = await ResourceAsync(first.AccessToken, deletePath, method: HttpMethod.Delete);
        Assert.Equal(HttpStatusCode.Forbidden, oldGrant.StatusCode);

        using HttpResponseMessage rotated = await RefreshAsync(first.RefreshToken);
        rotated.EnsureSuccessStatusCode();
        var refreshed = (await rotated.Content.ReadFromJsonAsync<DesktopTokenResponse>())!;
        Assert.NotEqual(first.RefreshToken, refreshed.RefreshToken);
        Assert.Equal(allScopes, refreshed.Scope);
        string legacyRotatedHash = LegacyHash(refreshed.RefreshToken);
        Assert.False(await environment.Context.DesktopTokens.AnyAsync(token => token.Hash == legacyRotatedHash));
        using HttpResponseMessage oldRefresh = await ResourceAsync(refreshed.AccessToken, deletePath, method: HttpMethod.Delete);
        Assert.Equal(HttpStatusCode.Forbidden, oldRefresh.StatusCode);
        using HttpResponseMessage refreshedAccount = await ResourceAsync(refreshed.AccessToken, api + "me");
        Assert.Equal(subject.GetProperty("sub").GetString(), (await refreshedAccount.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("sub").GetString());
        using HttpResponseMessage replay = await RefreshAsync(first.RefreshToken);
        Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
        using HttpResponseMessage replayRevoked = await ResourceAsync(refreshed.AccessToken, api + "me");
        Assert.Equal(HttpStatusCode.Unauthorized, replayRevoked.StatusCode);

        using HttpResponseMessage expanded = await ExchangeAsync(await ApproveAsync(allScopes + " gacha.delete"), verifier);
        expanded.EnsureSuccessStatusCode();
        var elevated = (await expanded.Content.ReadFromJsonAsync<DesktopTokenResponse>())!;
        using HttpResponseMessage eligible = await ResourceAsync(elevated.AccessToken, api + "gacha/upload-status");
        Assert.True((await eligible.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("canUpload").GetBoolean());
        await environment.Context.Users.Where(candidate => candidate.Id == 2)
            .ExecuteUpdateAsync(setters => setters.SetProperty(candidate => candidate.GachaLogExpireAt, 0));
        using HttpResponseMessage expired = await ResourceAsync(elevated.AccessToken, api + "gacha/upload-status");
        Assert.False((await expired.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("canUpload").GetBoolean());
        using HttpResponseMessage expiredDelete = await ResourceAsync(elevated.AccessToken, deletePath, method: HttpMethod.Delete);
        Assert.Equal("gacha_delete_unavailable", (await expiredDelete.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
        ConcurrencyLimiter exportLimiter = app.Services.GetRequiredKeyedService<ConcurrencyLimiter>(DesktopResourcesController.ExportLimiterKey);
        using (RateLimitLease busy = exportLimiter.AttemptAcquire(2))
        {
            Assert.True(busy.IsAcquired);
            using HttpResponseMessage throttled = await ResourceAsync(elevated.AccessToken, api + "gacha/export", new { Uids = new[] { upload.Uid } });
            Assert.Equal(HttpStatusCode.TooManyRequests, throttled.StatusCode);
            Assert.NotNull(throttled.Headers.RetryAfter);
        }

        using HttpResponseMessage file = await ResourceAsync(elevated.AccessToken, api + "gacha/export", new { Uids = new[] { upload.Uid } });
        file.EnsureSuccessStatusCode();
        Assert.Equal("attachment", file.Content.Headers.ContentDisposition?.DispositionType);
        JsonElement entries = (await file.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("hk4e")[0].GetProperty("list");
        Assert.Equal(2, entries.GetArrayLength());
        Assert.Contains(entries.EnumerateArray(), item => item.GetProperty("id").GetString() == upload.Items[0].Id);
        using HttpResponseMessage mixedExport = await ResourceAsync(elevated.AccessToken, api + "gacha/export", new { Uids = new[] { upload.Uid, "100000001" } });
        Assert.Equal(HttpStatusCode.Forbidden, mixedExport.StatusCode);
        await environment.Context.Users.Where(candidate => candidate.Id == 2)
            .ExecuteUpdateAsync(setters => setters.SetProperty(candidate => candidate.GachaLogExpireAt, DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeSeconds()));
        // Two accounts hold distinct trusted legacy records under the same UID.
        await environment.Context.GachaItems.Where(item => item.UserId == 2 && item.Uid == upload.Uid)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.IsTrusted, true));
        environment.Context.GachaItems.Add(new()
        {
            UserId = 1, Uid = upload.Uid, Id = 42, ItemId = 10000002, IsTrusted = true, Time = storedAt,
            GachaType = GachaConfigType.ActivityAvatar, QueryType = GachaConfigType.ActivityAvatar,
        });
        environment.Context.InvalidGachaUids.Add(new() { Uid = upload.Uid });
        await environment.Context.SaveChangesAsync();
        using HttpResponseMessage otherUid = await ResourceAsync(elevated.AccessToken, api + "gacha/records/100000001", method: HttpMethod.Delete);
        Assert.Equal(HttpStatusCode.NoContent, otherUid.StatusCode);
        using HttpResponseMessage invalidUid = await ResourceAsync(elevated.AccessToken, api + "gacha/records/invalid", method: HttpMethod.Delete);
        Assert.Equal(HttpStatusCode.BadRequest, invalidUid.StatusCode);
        using HttpResponseMessage deleted = await ResourceAsync(elevated.AccessToken, deletePath, method: HttpMethod.Delete);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.True(await environment.Context.InvalidGachaUids.AnyAsync(item => item.Uid == upload.Uid));
        Assert.True(await environment.Context.GachaItems.AnyAsync(item => item.Uid == upload.Uid && item.UserId == 1));
        var secondUid = upload with { Uid = "100000004" };
        using HttpResponseMessage otherBackup = await ResourceAsync(elevated.AccessToken, api + "gacha/records", secondUid);
        otherBackup.EnsureSuccessStatusCode();
        // A concurrent batch either survives in full or is removed in full under the account lock.
        var batch = upload with { Items = new[] { upload.Items[0], upload.Items[0] with { Id = "9007199254740998" } } };
        var writes = await Task.WhenAll(
            ResourceAsync(elevated.AccessToken, api + "gacha/records", batch),
            ResourceAsync(elevated.AccessToken, deletePath, method: HttpMethod.Delete));
        using HttpResponseMessage racedUpload = writes[0];
        using HttpResponseMessage racedDelete = writes[1];
        racedUpload.EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NoContent, racedDelete.StatusCode);
        Assert.Contains(await environment.Context.DesktopGachaItems.CountAsync(item => item.UserId == 2 && item.Uid == upload.Uid), new[] { 0, 2 });
        using HttpResponseMessage repeated = await ResourceAsync(elevated.AccessToken, deletePath, method: HttpMethod.Delete);
        Assert.Equal(HttpStatusCode.NoContent, repeated.StatusCode);
        Assert.False(await environment.Context.GachaItems.AnyAsync(item => item.UserId == 2 && item.Uid == upload.Uid));
        Assert.False(await environment.Context.DesktopGachaItems.AnyAsync(item => item.UserId == 2 && item.Uid == upload.Uid));
        Assert.True(await environment.Context.GachaItems.AnyAsync(item => item.UserId == 1 && item.Uid == "100000001"));
        Assert.True(await environment.Context.DesktopGachaItems.AnyAsync(item => item.UserId == 2 && item.Uid == secondUid.Uid));

        const string largeUid = "100000009";
        await environment.Context.Database.ExecuteSqlAsync($"""
            INSERT INTO desktop_gacha_items (UserId, Uid, Id, ItemId, GachaType, QueryType, Time)
            WITH RECURSIVE digits(n) AS (SELECT 0 UNION ALL SELECT n + 1 FROM digits WHERE n < 249)
            SELECT 2, {largeUid}, 1 + a.n * 250 + b.n, 10000002, 301, 301, UTC_TIMESTAMP()
            FROM digits a CROSS JOIN digits b WHERE a.n * 250 + b.n <= {DesktopResourcesController.ExportRecordLimit}
            """);
        using HttpResponseMessage tooLarge = await ResourceAsync(elevated.AccessToken, api + "gacha/export", new { Uids = new[] { largeUid } });
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooLarge.StatusCode);
        Assert.Equal("export_too_large", (await tooLarge.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
        using HttpResponseMessage largeMixed = await ResourceAsync(elevated.AccessToken, api + "gacha/export", new { Uids = new[] { largeUid, "100000001" } });
        Assert.Equal(HttpStatusCode.Forbidden, largeMixed.StatusCode);
        await environment.Context.DesktopGachaItems.Where(item => item.Uid == largeUid && item.Id == 1).ExecuteDeleteAsync();
        using HttpResponseMessage atLimit = await ResourceAsync(elevated.AccessToken, api + "gacha/export", new { Uids = new[] { largeUid } });
        atLimit.EnsureSuccessStatusCode();
        Assert.Equal(DesktopResourcesController.ExportRecordLimit,
            (await atLimit.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("hk4e")[0].GetProperty("list").GetArrayLength());

        using HttpResponseMessage profileOnly = await ExchangeAsync(await ApproveAsync("profile"), verifier);
        profileOnly.EnsureSuccessStatusCode();
        var profileTokens = (await profileOnly.Content.ReadFromJsonAsync<DesktopTokenResponse>())!;
        using HttpResponseMessage identityDenied = await ResourceAsync(profileTokens.AccessToken, api + "me");
        Assert.Equal(HttpStatusCode.Forbidden, identityDenied.StatusCode);
        using HttpResponseMessage renewedProfile = await RefreshAsync(profileTokens.RefreshToken);
        renewedProfile.EnsureSuccessStatusCode();
        Assert.Equal("profile", (await renewedProfile.Content.ReadFromJsonAsync<DesktopTokenResponse>())!.Scope);

        string identityCode = await ApproveAsync("identity");
        string identityCodeHash = LegacyHash(identityCode);
        Assert.True(await environment.Context.DesktopGrants.AnyAsync(grant => grant.CodeHash == identityCodeHash));
        using HttpResponseMessage scoped = await ExchangeAsync(identityCode, verifier);
        scoped.EnsureSuccessStatusCode();
        var limited = (await scoped.Content.ReadFromJsonAsync<DesktopTokenResponse>())!;
        string identityRefreshHash = LegacyHash(limited.RefreshToken);
        Assert.True(await environment.Context.DesktopTokens.AnyAsync(token => token.Hash == identityRefreshHash));
        using HttpResponseMessage scopeDenied = await ResourceAsync(limited.AccessToken, api + "gacha/records", upload);
        Assert.Equal(HttpStatusCode.Forbidden, scopeDenied.StatusCode);
        using HttpResponseMessage profileDenied = await ResourceAsync(limited.AccessToken, api + "profile");
        Assert.Equal(HttpStatusCode.Forbidden, profileDenied.StatusCode);
        using HttpResponseMessage listed = await user.SendAsync(HttpMethod.Get, grants);
        Assert.Equal(clientId, Assert.Single((await listed.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray()).GetProperty("clientId").GetString());
        string pending = await ApproveAsync(allScopes);
        using HttpResponseMessage revoked = await user.WriteAsync(HttpMethod.Delete, grants + "/" + clientId);
        Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
        using HttpResponseMessage revokedDelete = await ResourceAsync(elevated.AccessToken, api + "gacha/records/" + secondUid.Uid, method: HttpMethod.Delete);
        Assert.Equal(HttpStatusCode.Unauthorized, revokedDelete.StatusCode);
        using HttpResponseMessage revokedAccess = await ResourceAsync(limited.AccessToken, api + "me");
        using HttpResponseMessage revokedRefresh = await RefreshAsync(limited.RefreshToken);
        using HttpResponseMessage revokedCode = await ExchangeAsync(pending, verifier);
        Assert.Equal(HttpStatusCode.Unauthorized, revokedAccess.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, revokedRefresh.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, revokedCode.StatusCode);

        using HttpResponseMessage issuedBeforeDisable = await ExchangeAsync(await ApproveAsync("identity gacha.delete"), verifier);
        issuedBeforeDisable.EnsureSuccessStatusCode();
        var disabledCredential = (await issuedBeforeDisable.Content.ReadFromJsonAsync<DesktopTokenResponse>())!;
        using HttpResponseMessage anotherApp = await admin.WriteAsync(HttpMethod.Post, developer, new { SubmissionId = Guid.NewGuid(), Application = registration });
        Assert.Equal(HttpStatusCode.Created, anotherApp.StatusCode);
        string pendingId = (await anotherApp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        const string accountPath = "/api/web/maintenance/users/1";
        using HttpResponseMessage ownerBefore = await admin.SendAsync(HttpMethod.Get, accountPath);
        string? ownerRevision = (await ownerBefore.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("account").GetProperty("revision").GetString();
        using HttpResponseMessage revokeLicense = await admin.WriteAsync(HttpMethod.Put, accountPath + "/developer",
            new { Enabled = false, Revision = ownerRevision, Reason = "Fixture revocation" });
        Assert.Equal(HttpStatusCode.NoContent, revokeLicense.StatusCode);
        using HttpResponseMessage stopWithoutLicense = await admin.WriteAsync(HttpMethod.Post, developer + "/" + clientId + "/disable");
        Assert.Equal(HttpStatusCode.Forbidden, stopWithoutLicense.StatusCode);
        using HttpResponseMessage reviewClosed = await admin.WriteAsync(HttpMethod.Post, management + "/requests/" + pendingId + "/review", new { Approve = true });
        Assert.Equal(HttpStatusCode.Conflict, reviewClosed.StatusCode);
        Assert.Equal(ReviewStatus.Revoked, await environment.Context.DesktopApplicationRequests.Where(item => item.Id == Guid.Parse(pendingId)).Select(item => item.Status).SingleAsync());
        using HttpResponseMessage afterLicenseRevocation = await ResourceAsync(disabledCredential.AccessToken, api + "me");
        Assert.Equal(HttpStatusCode.OK, afterLicenseRevocation.StatusCode);
        using HttpResponseMessage ownerAfter = await admin.SendAsync(HttpMethod.Get, accountPath);
        string? nextRevision = (await ownerAfter.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("account").GetProperty("revision").GetString();
        using HttpResponseMessage restoredLicense = await admin.WriteAsync(HttpMethod.Put, accountPath + "/developer",
            new { Enabled = true, Revision = nextRevision, Reason = "Fixture grant" });
        Assert.Equal(HttpStatusCode.NoContent, restoredLicense.StatusCode);

        using HttpResponseMessage disabled = await admin.WriteAsync(HttpMethod.Post, developer + "/" + clientId + "/disable");
        Assert.Equal(HttpStatusCode.NoContent, disabled.StatusCode);
        using HttpResponseMessage disabledDelete = await ResourceAsync(disabledCredential.AccessToken, api + "gacha/records/" + secondUid.Uid, method: HttpMethod.Delete);
        Assert.Equal(HttpStatusCode.Unauthorized, disabledDelete.StatusCode);
        Assert.True(await environment.Context.DesktopGachaItems.AnyAsync(item => item.UserId == 2 && item.Uid == secondUid.Uid));
        using HttpResponseMessage disabledAccess = await ResourceAsync(disabledCredential.AccessToken, api + "me");
        using HttpResponseMessage disabledRefresh = await RefreshAsync(disabledCredential.RefreshToken);
        using HttpResponseMessage disabledStart = await desktop.GetAsync(AuthorizePath("identity", redirectUri));
        Assert.Equal(HttpStatusCode.Unauthorized, disabledAccess.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, disabledRefresh.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, disabledStart.StatusCode);

        // A directly registered application already has users and all permissions predating profile.
        clientId = registeredId;
        using HttpResponseMessage original = await ExchangeAsync(await ApproveAsync(legacyScopes), verifier);
        original.EnsureSuccessStatusCode();
        var existing = (await original.Content.ReadFromJsonAsync<DesktopTokenResponse>())!;
        using HttpResponseMessage oldIdentity = await ResourceAsync(existing.AccessToken, api + "me");
        string? originalSubject = (await oldIdentity.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("sub").GetString();
        using HttpResponseMessage assignedOwner = await admin.WriteAsync(HttpMethod.Put, $"{management}/{clientId}/owner",
            new { UserId = 1, UserName = Owner, OwnerRevision = await ReadOwnerRevisionAsync(admin, Guid.Parse(clientId)) });
        Assert.Equal(HttpStatusCode.NoContent, assignedOwner.StatusCode);
        using HttpResponseMessage extension = await admin.WriteAsync(HttpMethod.Post, $"{developer}/{clientId}/scope-requests",
            new { SubmissionId = Guid.NewGuid(), Scope = "profile" });
        Assert.Equal(HttpStatusCode.Created, extension.StatusCode);
        string extensionId = (await extension.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        string approveProfile = $"{management}/requests/{extensionId}/review";
        using HttpResponseMessage oldReview = await admin.WriteAsync(HttpMethod.Post, approveProfile, new { Approve = true, ReviewedScope = "profile" });
        Assert.Equal(HttpStatusCode.Conflict, oldReview.StatusCode);
        using HttpResponseMessage approvedProfile = await admin.WriteAsync(HttpMethod.Post, approveProfile, new { Approve = true, DisplayedScope = "profile" });
        Assert.Equal(HttpStatusCode.NoContent, approvedProfile.StatusCode);
        using HttpResponseMessage beforeConsent = await ResourceAsync(existing.AccessToken, api + "profile");
        Assert.Equal(HttpStatusCode.Forbidden, beforeConsent.StatusCode);
        using HttpResponseMessage renewed = await RefreshAsync(existing.RefreshToken);
        renewed.EnsureSuccessStatusCode();
        var unchanged = (await renewed.Content.ReadFromJsonAsync<DesktopTokenResponse>())!;
        Assert.Equal(legacyScopes, unchanged.Scope);
        using HttpResponseMessage stillDenied = await ResourceAsync(unchanged.AccessToken, api + "profile");
        Assert.Equal(HttpStatusCode.Forbidden, stillDenied.StatusCode);
        using HttpResponseMessage consent = await ExchangeAsync(await ApproveAsync(allScopes + " gacha.delete"), verifier);
        consent.EnsureSuccessStatusCode();
        var consented = (await consent.Content.ReadFromJsonAsync<DesktopTokenResponse>())!;
        using HttpResponseMessage newIdentity = await ResourceAsync(consented.AccessToken, api + "me");
        Assert.Equal(originalSubject, (await newIdentity.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("sub").GetString());
        using HttpResponseMessage accessible = await ResourceAsync(consented.AccessToken, api + "profile");
        Assert.Equal(HttpStatusCode.OK, accessible.StatusCode);
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_MYSQL", "HUTAO_EXPORT_TEST_REDIS")]
    public async Task DesktopCustomSchemeUsesTheExactRegisteredCallbackForConsentAndExchange()
    {
        const string registeredUri = "teyvatguide://oauth/hutao/callback";
        const string otherUri = "teyvatguide://oauth/another/callback";
        const string api = "/api/desktop-auth/";
        const string developer = "/api/web/account/developer-applications";
        const string maintenance = "/api/web/maintenance/desktop-applications";
        await using WebAccountRedisNamespace redis = new();
        using ExportTestEnvironment environment = new(mysql: true);
        environment.Options.RedisAddress = redis.ConnectionString;
        environment.Handler.Payload = LoginCaptcha;
        await environment.Context.Users.Where(user => user.Id == 1)
            .ExecuteUpdateAsync(setters => setters.SetProperty(user => user.IsMaintainer, true).SetProperty(user => user.IsLicensedDeveloper, true));

        await using WebApplication app = await CreateServerAsync(environment, desktopRedisPrefix: redis.Prefix);
        using Browser browser = new(app.GetTestServer());
        using HttpClient desktop = app.GetTestClient();
        await SignInAsync(browser, Owner);

        using HttpResponseMessage submission = await browser.WriteAsync(HttpMethod.Post, developer, new
        {
            SubmissionId = Guid.NewGuid(),
            Application = new
            {
                Name = "Custom callback fixture", Publisher = "Fixture publisher", ProjectUrl = "https://example.com/project",
                RedirectUri = registeredUri, Scope = "identity",
            },
        });
        Assert.Equal(HttpStatusCode.Created, submission.StatusCode);
        string requestId = (await submission.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        using HttpResponseMessage review = await browser.WriteAsync(HttpMethod.Post, maintenance + "/requests/" + requestId + "/review", new { Approve = true });
        Assert.Equal(HttpStatusCode.NoContent, review.StatusCode);
        DesktopApplication application = await environment.Context.DesktopApplications.AsNoTracking().SingleAsync();
        Assert.Equal(registeredUri, application.RedirectUri);

        string state = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        string verifier = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        string challenge = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        string AuthorizePath(string redirectUri)
        {
            return QueryHelpers.AddQueryString(api + "authorize", new Dictionary<string, string?>
            {
                ["response_type"] = "code", ["client_id"] = application.Id.ToString(), ["redirect_uri"] = redirectUri, ["scope"] = "identity",
                ["state"] = state, ["code_challenge"] = challenge, ["code_challenge_method"] = "S256",
            });
        }

        using HttpResponseMessage mismatch = await browser.SendAsync(HttpMethod.Get, AuthorizePath(otherUri));
        Assert.Equal(HttpStatusCode.BadRequest, mismatch.StatusCode);
        Assert.Equal("invalid_client", (await mismatch.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());

        var denied = await DecideAsync(approve: false);
        Assert.Equal("access_denied", denied["error"].ToString());
        Assert.False(denied.ContainsKey("code"));
        var accepted = await DecideAsync(approve: true);
        string code = accepted["code"].ToString();
        Assert.NotEmpty(code);

        using HttpResponseMessage wrongExchange = await ExchangeAsync(otherUri, verifier);
        Assert.Equal(HttpStatusCode.BadRequest, wrongExchange.StatusCode);
        using HttpResponseMessage wrongVerifier = await ExchangeAsync(registeredUri, WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32)));
        Assert.Equal(HttpStatusCode.BadRequest, wrongVerifier.StatusCode);
        using HttpResponseMessage exchanged = await ExchangeAsync(registeredUri, verifier);
        exchanged.EnsureSuccessStatusCode();
        var token = (await exchanged.Content.ReadFromJsonAsync<DesktopTokenResponse>())!;
        Assert.Equal("identity", token.Scope);
        using HttpResponseMessage replay = await ExchangeAsync(registeredUri, verifier);
        Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);

        async Task<Dictionary<string, Microsoft.Extensions.Primitives.StringValues>> DecideAsync(bool approve)
        {
            using HttpResponseMessage started = await browser.SendAsync(HttpMethod.Get, AuthorizePath(registeredUri));
            Assert.Equal(HttpStatusCode.Redirect, started.StatusCode);
            Uri consent = new(new Uri("https://localhost"), started.Headers.Location!);
            string decisionPath = "/api/web/desktop-authorization/" + QueryHelpers.ParseQuery(consent.Query)["request"];
            using HttpResponseMessage response = await browser.WriteAsync(HttpMethod.Post, decisionPath, new { UserId = 1, Approve = approve });
            response.EnsureSuccessStatusCode();
            JsonElement data = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.True(data.GetProperty("openApp").GetBoolean());
            Uri callback = new(data.GetProperty("callback").GetString()!);
            Assert.Equal(registeredUri, callback.GetLeftPart(UriPartial.Path));
            var fields = QueryHelpers.ParseQuery(callback.Query);
            Assert.Equal(state, fields["state"].ToString());
            return fields;
        }

        async Task<HttpResponseMessage> ExchangeAsync(string redirectUri, string suppliedVerifier)
        {
            using FormUrlEncodedContent body = new(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code", ["client_id"] = application.Id.ToString(), ["redirect_uri"] = redirectUri,
                ["code"] = code, ["code_verifier"] = suppliedVerifier,
            });
            return await desktop.PostAsync(api + "token", body);
        }
    }

    [Fact]
    public async Task DesktopApplicationRegistrationNormalizesLoopbackPortsAndExplainsInvalidCallbacks()
    {
        const string developer = "/api/web/account/developer-applications";
        const string maintenance = "/api/web/maintenance/desktop-applications";
        using ExportTestEnvironment environment = new();
        environment.Handler.Payload = LoginCaptcha;
        await environment.Context.Users.Where(user => user.Id == 1)
            .ExecuteUpdateAsync(setters => setters.SetProperty(user => user.IsMaintainer, true).SetProperty(user => user.IsLicensedDeveloper, true));

        await using WebApplication app = await CreateServerAsync(environment);
        using Browser browser = new(app.GetTestServer());
        await SignInAsync(browser, Owner);
        Guid submissionId = Guid.NewGuid();
        var registration = new
        {
            Name = "Fixture application", Publisher = "Fixture publisher", ProjectUrl = "https://example.com/project",
            RedirectUri = "http://127.0.0.1:4500/callback", Scope = "identity gacha.read gacha.upload",
        };
        using HttpResponseMessage submitted = await browser.WriteAsync(HttpMethod.Post, developer, new { SubmissionId = submissionId, Application = registration });
        string submissionBody = await submitted.Content.ReadAsStringAsync();
        Assert.True(submitted.StatusCode == HttpStatusCode.Created, submissionBody);
        using JsonDocument accepted = JsonDocument.Parse(submissionBody);
        Guid requestId = accepted.RootElement.GetProperty("id").GetGuid();

        using HttpResponseMessage retry = await browser.WriteAsync(HttpMethod.Post, developer, new
        {
            SubmissionId = submissionId, Application = registration with { RedirectUri = "http://127.0.0.1/callback" },
        });
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal(requestId, (await retry.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid());
        Assert.Equal("http://127.0.0.1/callback", await environment.Context.DesktopApplicationRequests.Select(item => item.RedirectUri).SingleAsync());

        using HttpResponseMessage registered = await browser.WriteAsync(HttpMethod.Post, maintenance,
            registration with { RedirectUri = "http://[::1]:4500/callback" });
        Assert.Equal(HttpStatusCode.Created, registered.StatusCode);
        Assert.Equal("http://[::1]/callback", await environment.Context.DesktopApplications.Select(item => item.RedirectUri).SingleAsync());

        using HttpResponseMessage invalidDeveloper = await browser.WriteAsync(HttpMethod.Post, developer, new
        {
            SubmissionId = Guid.NewGuid(), Application = registration with { RedirectUri = "http://127.0.0.1:65536/callback" },
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalidDeveloper.StatusCode);
        Assert.Equal("desktopInvalidRedirect", (await invalidDeveloper.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());

        const string privateUri = "org.example.fixture:/callback";
        using HttpResponseMessage privateApp = await browser.WriteAsync(HttpMethod.Post, maintenance, registration with { RedirectUri = privateUri });
        Assert.Equal(HttpStatusCode.Created, privateApp.StatusCode);
        Assert.Contains(privateUri, await environment.Context.DesktopApplications.Select(item => item.RedirectUri).ToListAsync());

        string[] invalidCallbacks =
        [
            "https://example.com/callback",
            "javascript://fixture/callback",
            "file:///callback",
            "ms-settings:/callback",
            "chrome-extension://fixture/callback",
            "teyvatguide://oauth/hutao/callback?existing=1",
            "teyvatguide://oauth/hutao/callback#fragment",
            "teyvatguide://oauth:4500/hutao/callback",
            "teyvatguide://oauth/hutao/../callback",
        ];
        foreach (string invalid in invalidCallbacks)
        {
            using HttpResponseMessage rejected = await browser.WriteAsync(HttpMethod.Post, maintenance, registration with { RedirectUri = invalid });
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            Assert.Equal("desktopInvalidRedirect", (await rejected.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
        }
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_MYSQL")]
    public async Task DesktopReviewPagesAndPendingLimitRemainConsistentAcrossSubmissions()
    {
        const string developer = "/api/web/account/developer-applications";
        const string queue = "/api/web/maintenance/desktop-applications/requests";
        using ExportTestEnvironment environment = new(mysql: true);
        environment.Handler.Payload = LoginCaptcha;
        await environment.Context.Users.Where(user => user.Id == 1)
            .ExecuteUpdateAsync(setters => setters.SetProperty(user => user.IsMaintainer, true).SetProperty(user => user.IsLicensedDeveloper, true));

        RegisterDesktopApplication details = new()
        {
            Name = "Fixture application",
            Publisher = "Fixture publisher",
            ProjectUrl = "https://example.com/project",
            RedirectUri = "http://127.0.0.1/hutao/callback",
            Scope = "identity",
        };
        DateTime created = DateTime.UtcNow.AddHours(-1);
        DesktopApplicationRequest MakeRequest(int ownerId, ReviewStatus status)
        {
            return new()
            {
                Id = Guid.NewGuid(), SubmissionId = Guid.NewGuid(), UserId = ownerId, CreatedAt = created, Status = status,
                Name = details.Name, Publisher = details.Publisher, ProjectUrl = details.ProjectUrl, RedirectUri = details.RedirectUri,
                Scopes = DesktopScope.Identity,
            };
        }

        DesktopApplicationRequest[] ownPending = Enumerable.Range(0, 4).Select(_ => MakeRequest(1, ReviewStatus.Pending)).ToArray();
        ownPending[0].Status = ReviewStatus.PendingProfileRegistration;
        ownPending[0].Scopes |= DesktopScope.Profile;
        environment.Context.DesktopApplicationRequests.AddRange(ownPending);
        environment.Context.DesktopApplicationRequests.AddRange(Enumerable.Range(0, 22).Select(_ => MakeRequest(2, ReviewStatus.Pending)));
        environment.Context.DesktopApplicationRequests.AddRange(Enumerable.Range(0, 26).Select(_ => MakeRequest(1, ReviewStatus.Rejected)));
        await environment.Context.SaveChangesAsync();

        await using WebApplication app = await CreateServerAsync(environment);
        using Browser owner = new(app.GetTestServer());
        using Browser ownerTab = new(app.GetTestServer());
        await SignInAsync(owner, Owner);
        await SignInAsync(ownerTab, Owner);
        SubmitDesktopApplication first = new() { SubmissionId = Guid.NewGuid(), Application = details };
        SubmitDesktopApplication second = new() { SubmissionId = Guid.NewGuid(), Application = details };
        HttpResponseMessage[] responses = await Task.WhenAll(owner.WriteAsync(HttpMethod.Post, developer, first), ownerTab.WriteAsync(HttpMethod.Post, developer, second));
        using HttpResponseMessage firstResponse = responses[0];
        using HttpResponseMessage secondResponse = responses[1];
        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], responses.Select(response => response.StatusCode).Order().ToArray());
        int accepted = firstResponse.StatusCode == HttpStatusCode.Created ? 0 : 1;
        var acceptedBody = await responses[accepted].Content.ReadFromJsonAsync<JsonElement>();
        var conflictBody = await responses[1 - accepted].Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("desktopPendingLimit", conflictBody.GetProperty("error").GetString());
        using HttpResponseMessage retry = await owner.WriteAsync(HttpMethod.Post, developer, accepted == 0 ? first : second);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal(acceptedBody.GetProperty("id").GetString(), (await retry.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString());

        await CheckPagesAsync(processed: false, lastPageSize: 2, status: "pending");
        await CheckPagesAsync(processed: true, lastPageSize: 1, status: "rejected");
        using HttpResponseMessage invalid = await owner.SendAsync(HttpMethod.Get, queue + "?page=0");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        using HttpResponseMessage reviewed = await owner.WriteAsync(HttpMethod.Post, queue + "/" + ownPending[0].Id + "/review",
            new { Approve = false, Reason = "Fixture review" });
        Assert.Equal(HttpStatusCode.NoContent, reviewed.StatusCode);
        using HttpResponseMessage freed = await owner.WriteAsync(HttpMethod.Post, developer, accepted == 0 ? second : first);
        Assert.Equal(HttpStatusCode.Created, freed.StatusCode);

        foreach (bool maintainer in new[] { true, false })
        {
            // Approving a registration frees a slot for its expansion.
            Guid pendingId = await environment.Context.DesktopApplicationRequests.Where(item => item.UserId == 1 && item.Status == ReviewStatus.Pending)
                .Select(item => item.Id).FirstAsync();
            using HttpResponseMessage approve = await owner.WriteAsync(HttpMethod.Post, queue + "/" + pendingId + "/review", new { Approve = true });
            Assert.Equal(HttpStatusCode.NoContent, approve.StatusCode);
            Guid? clientId = await environment.Context.DesktopApplicationRequests.Where(item => item.Id == pendingId).Select(item => item.ApplicationId).SingleAsync();
            Assert.NotNull(clientId);
            string change = developer + "/" + clientId + "/scope-requests";
            var expansion = new { SubmissionId = Guid.NewGuid(), Scope = "gacha.delete" };
            using HttpResponseMessage submit = await owner.WriteAsync(HttpMethod.Post, change, expansion);
            Assert.Equal(HttpStatusCode.Created, submit.StatusCode);
            string disable = (maintainer ? "/api/web/maintenance/desktop-applications" : developer) + "/" + clientId + "/disable";
            HttpResponseMessage[] race = await Task.WhenAll(owner.WriteAsync(HttpMethod.Post, disable),
                ownerTab.WriteAsync(HttpMethod.Post, change, expansion with { SubmissionId = Guid.NewGuid() }));
            using HttpResponseMessage disabled = race[0];
            using HttpResponseMessage conflicting = race[1];
            Assert.Equal(HttpStatusCode.NoContent, disabled.StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, conflicting.StatusCode);
            var closed = await environment.Context.DesktopApplicationRequests.AsNoTracking().SingleAsync(item => item.TargetClientId == clientId);
            Assert.Equal(ReviewStatus.Revoked, closed.Status);
            Assert.NotNull(closed.ReviewedAt);
            using HttpResponseMessage reuseSlot = await owner.WriteAsync(HttpMethod.Post, developer, new { SubmissionId = Guid.NewGuid(), Application = details });
            Assert.Equal(HttpStatusCode.Created, reuseSlot.StatusCode);
        }

        // With no pre-existing expansion, either submission wins and is closed or disable wins and rejects it.
        Guid raceId = await environment.Context.DesktopApplicationRequests.Where(item => item.UserId == 1 && item.Status == ReviewStatus.Pending)
            .Select(item => item.Id).FirstAsync();
        using HttpResponseMessage raceRegistration = await owner.WriteAsync(HttpMethod.Post, queue + "/" + raceId + "/review", new { Approve = true });
        Assert.Equal(HttpStatusCode.NoContent, raceRegistration.StatusCode);
        Guid? raceClientId = await environment.Context.DesktopApplicationRequests.Where(item => item.Id == raceId).Select(item => item.ApplicationId).SingleAsync();
        Assert.NotNull(raceClientId);
        HttpResponseMessage[] racing = await Task.WhenAll(
            ownerTab.WriteAsync(HttpMethod.Post, developer + "/" + raceClientId + "/scope-requests", new { SubmissionId = Guid.NewGuid(), Scope = "gacha.delete" }),
            owner.WriteAsync(HttpMethod.Post, "/api/web/maintenance/desktop-applications/" + raceClientId + "/disable"));
        using HttpResponseMessage raceSubmission = racing[0];
        using HttpResponseMessage raceDisable = racing[1];
        Assert.Contains(raceSubmission.StatusCode, new[] { HttpStatusCode.Created, HttpStatusCode.Conflict });
        Assert.Equal(HttpStatusCode.NoContent, raceDisable.StatusCode);
        Assert.False(await environment.Context.DesktopApplicationRequests.AnyAsync(item => item.TargetClientId == raceClientId && item.Status == ReviewStatus.Pending));

        // An older instance only set DisabledAt. Repeating the disable on upgrade must close its leftover request.
        var stranded = MakeRequest(1, ReviewStatus.Pending);
        stranded.TargetClientId = raceClientId;
        stranded.Scopes = DesktopScope.GachaDelete;
        environment.Context.DesktopApplicationRequests.Add(stranded);
        await environment.Context.SaveChangesAsync();
        using HttpResponseMessage repair = await owner.WriteAsync(HttpMethod.Post, "/api/web/maintenance/desktop-applications/" + raceClientId + "/disable");
        Assert.Equal(HttpStatusCode.NoContent, repair.StatusCode);
        Assert.Equal(ReviewStatus.Revoked, await environment.Context.DesktopApplicationRequests.Where(item => item.Id == stranded.Id).Select(item => item.Status).SingleAsync());

        async Task CheckPagesAsync(bool processed, int lastPageSize, string status)
        {
            string filter = queue + (processed ? "?processed=true" : "?processed=false");
            using HttpResponseMessage firstPage = await owner.SendAsync(HttpMethod.Get, filter);
            firstPage.EnsureSuccessStatusCode();
            using HttpResponseMessage secondPage = await owner.SendAsync(HttpMethod.Get, filter + "&page=2");
            secondPage.EnsureSuccessStatusCode();
            JsonElement start = await firstPage.Content.ReadFromJsonAsync<JsonElement>();
            JsonElement end = await secondPage.Content.ReadFromJsonAsync<JsonElement>();
            var firstItems = start.GetProperty("items").EnumerateArray().ToArray();
            var secondItems = end.GetProperty("items").EnumerateArray().ToArray();
            Assert.Equal(25, firstItems.Length);
            Assert.Equal(lastPageSize, secondItems.Length);
            Assert.True(start.GetProperty("hasNext").GetBoolean());
            Assert.False(end.GetProperty("hasNext").GetBoolean());
            var combined = firstItems.Concat(secondItems).ToArray();
            Assert.All(combined, item => Assert.Equal(status, item.GetProperty("status").GetString()));
            Assert.Equal(combined.Length, combined.Select(item => item.GetProperty("id").GetGuid()).Distinct().Count());
        }
    }

    private static async Task<Dictionary<string, Microsoft.Extensions.Primitives.StringValues>> GetGithubQueryAsync(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        string url = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("url").GetString()!;
        return QueryHelpers.ParseQuery(new Uri(url).Query);
    }

    private static WebLicenseRequest LicenseApplicationFixture(bool declarations = true)
    {
        return new()
        {
            ApplicantName = "Fixture Developer",
            GithubUsername = "editable-developer",
            ProjectUrl = "https://example.com/project",
            ProjectRole = "other",
            OpenSourceLicense = declarations,
            NoGameCheating = true,
            ResourceCopyright = true,
        };
    }

    private static async Task SignInAsync(Browser browser, string account)
    {
        using HttpResponseMessage login = await browser.WriteAsync(HttpMethod.Post, Auth + "/login", new { UserName = account, Password, TurnstileToken });
        login.EnsureSuccessStatusCode();
    }

    private static async Task<WebApplication> CreateServerAsync(ExportTestEnvironment environment, GithubHandler? github = null,
        IAccountRecoveryMailer? recoveryMailer = null, (ProfileMailer Mailer, WebAccountRedisNamespace Redis)? profile = null,
        string? desktopRedisPrefix = null, IInterceptor? interceptor = null, DiscordHandler? discord = null)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        IServiceCollection services = builder.Services;
        environment.Options.Github = new() { ClientId = "fixture", ClientSecret = "fixture" };
        environment.Options.JwtRaw = new string('X', 64);
        services.AddSingleton(environment.Options);
        if (environment.Context.Database.IsMySql())
        {
            string connectionString = environment.Context.Database.GetConnectionString()!;
            services.AddDbContext<AppDbContext>(options =>
            {
                options.UseMySql(connectionString, new MySqlServerVersion(new Version(8, 4, 0)));
                if (interceptor is not null)
                {
                    options.AddInterceptors(interceptor);
                }
            });
        }
        else
        {
            services.AddSingleton(environment.Context.Database.GetDbConnection());
            services.AddDbContext<AppDbContext>((provider, options) => options.UseSqlite(provider.GetRequiredService<DbConnection>()));
        }
        services.AddIdentityCore<HutaoUser>().AddEntityFrameworkStores<AppDbContext>();
        services.AddAuthentication("Bearer").AddJwtBearer();
        services.AddWebPortal();
        if (discord is not null)
        {
            environment.Options.DiscordOAuth = new() { ClientId = "fixture", ClientSecret = "fixture", RedirectUri = DiscordRedirect };
            services.AddHttpClient<Service.Discord.DiscordOAuthService>().ConfigurePrimaryHttpMessageHandler(() => discord);
        }

        DesktopResourcesController.ConfigureExportLimits(services);
        services.AddScoped<DesktopTokenService>();
        services.AddScoped<DesktopApplicationService>();
        services.AddSingleton(provider => desktopRedisPrefix is null
            ? new DesktopFlowStore(provider.GetRequiredService<RedisWebPortalStore>())
            : new DesktopFlowStore(provider.GetRequiredService<RedisWebPortalStore>(), desktopRedisPrefix));
        services.AddScoped<GachaLogService>();
        services.AddMemoryCache();
        services.AddSingleton<IWebPortalStore, MemoryWebPortalStore>();
        services.AddClientUserAgentManagement(environment.Options.ClientUserAgentAdmin);
        services.AddCors();
        services.AddHttpClient();
        if (github is not null)
        {
            services.AddSingleton(new HttpClient(github, disposeHandler: false));
        }

        services.AddSingleton(environment.Service);
        services.AddSingleton<MailService>();
        services.AddSingleton<IAccountRecoveryMailer>(recoveryMailer ?? new RecoveryMailer());
        services.AddScoped<AccountManagementService>();
        services.AddScoped<BenefitGrantService>();
        services.AddScoped<AccountEmailRecoveryService>();
        services.AddScoped<WebAccountProfileService>();
        services.AddSingleton<IWebAccountCodeMailer>(profile?.Mailer ?? new ProfileMailer());
        services.AddSingleton<WebAccountCodeDelivery>();
        if (profile is { } fixture)
        {
            services.AddSingleton(provider => new WebAccountCodeStore(provider.GetRequiredService<RedisWebPortalStore>(),
                environment.Options, fixture.Redis.Prefix));
            services.AddHostedService(provider => provider.GetRequiredService<WebAccountCodeDelivery>());
        }
        else
        {
            services.AddSingleton<WebAccountCodeStore>();
        }

        services.AddScoped<PassportVerificationService>();
        services.AddSingleton(environment.DataProtection);
        services.AddScoped<TurnstileSettingsService>();
        services.AddScoped<WebExportFilter>();
        services.AddScoped(provider => new TurnstileService(new HttpClient(environment.Handler, disposeHandler: false),
            provider.GetRequiredService<TurnstileSettingsService>()));
        services.AddScoped<RedeemService>();
        services.AddScoped<GachaLogExpireService>();
        services.AddScoped<CdnExpireService>();
        services.AddScoped<AccessionService>();
        services.AddScoped<PassportService>();
        services.AddScoped<GithubService>();
        services.AddScoped<GithubApiService>();
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, ResponseAuthorizationMiddlewareResultHandler>();
        services.AddControllers().AddApplicationPart(typeof(WebPortalAuthController).Assembly)
            .AddJsonOptions(options =>
            {
                options.JsonSerializerOptions.PropertyNamingPolicy = null;
                options.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
            });

        WebApplication app = builder.Build();
        app.UseWebPortalProtection();
        app.UseWebPortalRedirects();
        app.UseCors();
        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync();
        app.GetTestServer().BaseAddress = new("https://localhost");
        using IServiceScope scope = app.Services.CreateScope();
        UserManager<HutaoUser> users = scope.ServiceProvider.GetRequiredService<UserManager<HutaoUser>>();
        Assert.True((await users.AddPasswordAsync((await users.FindByNameAsync(Owner))!, Password)).Succeeded);
        return app;
    }

    private sealed class PauseAccountCreation : SaveChangesInterceptor
    {
        public TaskCompletionSource Inserting { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource SecondInsert { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<HutaoUser>().Any(entry => entry.State == EntityState.Added))
            {
                if (!Inserting.TrySetResult())
                {
                    SecondInsert.TrySetResult();
                }

                await Resume.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
            }

            return result;
        }
    }

    private sealed class PaidRenewalGate : DbTransactionInterceptor
    {
        private int started;

        public TaskCompletionSource BothPurchasesRead { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
            DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result,
            CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref started) == 2)
            {
                BothPurchasesRead.TrySetResult();
            }

            await Resume.Task.WaitAsync(cancellationToken);
            return result;
        }
    }

    private sealed class Browser : IDisposable
    {
        private readonly HttpClient client;
        private readonly CookieContainer cookies = new();

        public Browser(TestServer server)
        {
            client = server.CreateClient();
        }

        public string CookieHeader => cookies.GetCookieHeader(client.BaseAddress!);

        public async Task<HttpResponseMessage> WriteAsync(HttpMethod method, string path, object? body = null)
        {
            using HttpResponseMessage csrf = await SendAsync(HttpMethod.Get, Auth + "/antiforgery");
            var result = await csrf.Content.ReadFromJsonAsync<JsonElement>();
            return await SendAsync(method, path, body, result.GetProperty("token").GetString());
        }

        public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body = null, string? csrf = null, string? cookieOverride = null)
        {
            using HttpRequestMessage request = new(method, path);
            string cookie = cookieOverride ?? CookieHeader;
            if (cookie.Length != 0)
            {
                request.Headers.TryAddWithoutValidation("Cookie", cookie);
            }

            if (csrf is not null)
            {
                request.Headers.Add(WebPortalAuthentication.AntiforgeryHeader, csrf);
            }

            if (body is not null)
            {
                request.Content = JsonContent.Create(body);
            }

            HttpResponseMessage response = await client.SendAsync(request);
            if (response.Headers.TryGetValues("Set-Cookie", out IEnumerable<string>? values))
            {
                foreach (string value in values)
                {
                    cookies.SetCookies(client.BaseAddress!, value);
                }
            }

            return response;
        }

        public void Dispose()
        {
            client.Dispose();
        }
    }

    private sealed class ProfileMailer : IWebAccountCodeMailer
    {
        public Channel<(string Address, string Code, WebAccountCodePurpose Purpose)> Deliveries { get; } =
            Channel.CreateUnbounded<(string, string, WebAccountCodePurpose)>();

        public Task SendWebAccountCodeAsync(string address, string code, WebAccountCodePurpose purpose, bool chinese, CancellationToken cancellationToken)
        {
            return Deliveries.Writer.WriteAsync((address, code, purpose), cancellationToken).AsTask();
        }
    }

    private sealed class RecoveryMailer : IAccountRecoveryMailer
    {
        public bool Fail { get; set; }

        public string? Code { get; private set; }

        public string? Url { get; private set; }

        public string? NoticeAddress { get; private set; }

        public Task SendEmailRecoveryAsync(string address, string confirmationUrl, string code)
        {
            Code = code;
            Url = confirmationUrl;
            return Fail ? Task.FromException(new IOException("Fixture delivery failure")) : Task.CompletedTask;
        }

        public Task SendEmailChangedNoticeAsync(string address)
        {
            NoticeAddress = address;
            return Task.CompletedTask;
        }
    }

    private sealed class GithubHandler : HttpMessageHandler
    {
        internal const string PrimaryEmail = "github-registration@example.com";

        public string Email { get; set; } = PrimaryEmail;

        public bool EmailVerified { get; set; } = true;

        public string NodeId { get; set; } = "node-fixture";

        public string? Challenge { get; private set; }

        public int ExchangeCount { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath == "/login/oauth/access_token")
            {
                string form = await request.Content!.ReadAsStringAsync(cancellationToken);
                string verifier = QueryHelpers.ParseQuery("?" + form)["code_verifier"].ToString();
                Challenge = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
                ExchangeCount++;
                return new(HttpStatusCode.OK) { Content = new StringContent("""{"access_token":"fixture"}""") };
            }

            if (request.RequestUri.AbsolutePath == "/user/emails")
            {
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new[] { new { email = Email, primary = true, verified = EmailVerified } }) };
            }

            Assert.Equal("/user", request.RequestUri.AbsolutePath);
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { node_id = NodeId, login = "fixture-user" }) };
        }
    }
}
