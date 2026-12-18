// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Snap.Hutao.Server.Controller;
using Snap.Hutao.Server.Controller.Filter;
using Snap.Hutao.Server.Core;
using Snap.Hutao.Server.Model.ClientUserAgent;
using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.Entity;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Model.Response;
using Snap.Hutao.Server.Service.Authorization;
using Snap.Hutao.Server.Service.ClientUserAgent;
using Snap.Hutao.Server.Service.GachaLog;
using Snap.Hutao.Server.Service.Turnstile;
using Snap.Hutao.Server.Service.WebPortal;
using System.Data.Common;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Snap.Hutao.Server.Tests;

public sealed partial class ClientUserAgentHttpTests
{
    private const string Maintainer = "maintainer@example.com";
    private const string Password = "FixturePassword1!";
    private const string TurnstileToken = "fixture-login-token";
    private const string Api = ClientUserAgentAdminAuthentication.ApiPath;
    private const string GachaStatistics = "/GachaLog/Statistics/CurrentEventStatistics";
    private static readonly SymmetricSecurityKey SigningKey = new(Encoding.UTF8.GetBytes("Synthetic UA endpoint policy signing fixture"));

    [Fact]
    public async Task MaintainerCanManageRulesAndRecoverFromAnEnabledEmptyList()
    {
        using ExportTestEnvironment environment = new();
        SetUpLegacyDisabledPolicy(environment);
        await using WebApplication app = await CreateServerAsync(environment);
        TestServer server = app.GetTestServer();
        using (IServiceScope scope = app.Services.CreateScope())
        {
            UserManager<HutaoUser> users = scope.ServiceProvider.GetRequiredService<UserManager<HutaoUser>>();
            Assert.True((await users.CreateAsync(new() { UserName = Maintainer, IsMaintainer = true }, Password)).Succeeded);
            Assert.True((await users.CreateAsync(new() { UserName = "regular@example.com" }, Password)).Succeeded);
        }

        using HttpClient desktop = server.CreateClient();
        using HttpResponseMessage initiallyDisabled = await desktop.GetAsync(GachaStatistics);
        Assert.Equal(ReturnCode.Success, await ReadCodeAsync(initiallyDisabled));

        using AdminSession session = new(server);
        using HttpResponseMessage anonymous = await session.SendAsync(HttpMethod.Get);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using HttpResponseMessage missingCaptcha = await session.WriteAsync(HttpMethod.Post, "/login", new { UserName = Maintainer, Password });
        Assert.Equal(HttpStatusCode.BadRequest, missingCaptcha.StatusCode);
        using HttpResponseMessage regular = await session.WriteAsync(HttpMethod.Post, "/login", new { UserName = "regular@example.com", Password, TurnstileToken });
        Assert.Equal(HttpStatusCode.Unauthorized, regular.StatusCode);
        using HttpResponseMessage login = await session.WriteAsync(HttpMethod.Post, "/login", new { UserName = Maintainer, Password, TurnstileToken });
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        string adminCookie = Assert.Single(login.Headers.GetValues("Set-Cookie"));
        Assert.Contains("httponly", adminCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", adminCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", adminCookie, StringComparison.OrdinalIgnoreCase);

        using HttpResponseMessage unprotected = await session.SendAsync(HttpMethod.Put, "/settings", new { Enabled = true, Revision = Guid.Empty });
        Assert.Equal(HttpStatusCode.BadRequest, unprotected.StatusCode);
        using HttpResponseMessage add = await session.WriteAsync(HttpMethod.Post, "/rules", new ClientUserAgentRule { ClientName = "Snap Hutao" });
        Assert.Equal(HttpStatusCode.NoContent, add.StatusCode);
        using HttpResponseMessage duplicate = await session.WriteAsync(HttpMethod.Post, "/rules", new ClientUserAgentRule { ClientName = "snap hutao" });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        Guid ruleId = await GetRuleIdAsync(session);
        using HttpResponseMessage invalidRange = await session.WriteAsync(HttpMethod.Put, $"/rules/{ruleId}", new ClientUserAgentRule
        {
            ClientName = "Snap Hutao", Mode = ClientVersionMode.Range, MinimumVersion = "2.0.0", MaximumVersion = "1.0.0",
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalidRange.StatusCode);
        using HttpResponseMessage edited = await session.WriteAsync(HttpMethod.Put, $"/rules/{ruleId}", new ClientUserAgentRule
        {
            ClientName = "Snap Hutao", Mode = ClientVersionMode.Range, MinimumVersion = "1.17.1", MaximumVersion = "2.0.0", IncludeMaximum = false,
        });
        Assert.Equal(HttpStatusCode.NoContent, edited.StatusCode);
        Guid revision = (await ReadPolicyAsync(session)).GetProperty("revision").GetGuid();
        using HttpResponseMessage enabled = await session.WriteAsync(HttpMethod.Put, "/settings", new { Enabled = true, Revision = revision });
        Assert.Equal(HttpStatusCode.NoContent, enabled.StatusCode);

        using HttpResponseMessage missing = await desktop.PostAsJsonAsync("/Passport/v2/RefreshToken", new { });
        Assert.Equal(ReturnCode.ClientUserAgentNotAllowed, await ReadCodeAsync(missing));
        using HttpResponseMessage old = await DesktopPostAsync(desktop, "/Passport/v2/Login", "Snap Hutao/1.17.0.0");
        Assert.Equal(ReturnCode.ClientVersionNotAllowed, await ReadCodeAsync(old));
        using HttpResponseMessage allowed = await DesktopRequestAsync(desktop, HttpMethod.Get, GachaStatistics, "Snap Hutao/1.17.1.0");
        Assert.Equal(ReturnCode.Success, await ReadCodeAsync(allowed));
        using HttpResponseMessage record = await DesktopPostAsync(desktop, "/Record/Upload", "OtherClient/1.0.0");
        Assert.Equal(ReturnCode.ClientUserAgentNotAllowed, await ReadCodeAsync(record));

        revision = (await ReadPolicyAsync(session)).GetProperty("revision").GetGuid();
        using HttpResponseMessage deleted = await session.WriteAsync(HttpMethod.Delete, $"/rules/{ruleId}?revision={revision}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        using HttpResponseMessage empty = await DesktopPostAsync(desktop, "/Passport/v2/RefreshToken", "Snap Hutao/1.17.1.0");
        Assert.Equal(ReturnCode.ClientUserAgentNotAllowed, await ReadCodeAsync(empty));

        using AdminSession fresh = new(server);
        using HttpResponseMessage newLogin = await fresh.WriteAsync(HttpMethod.Post, "/login", new { UserName = Maintainer, Password, TurnstileToken });
        Assert.Equal(HttpStatusCode.NoContent, newLogin.StatusCode);
        using HttpResponseMessage recovery = await fresh.WriteAsync(HttpMethod.Post, "/rules", new ClientUserAgentRule { ClientName = "Snap Hutao" });
        Assert.Equal(HttpStatusCode.NoContent, recovery.StatusCode);
        using HttpResponseMessage recovered = await DesktopRequestAsync(desktop, HttpMethod.Get, GachaStatistics, "Snap Hutao/1.17.1.0");
        Assert.Equal(ReturnCode.Success, await ReadCodeAsync(recovered));

        HutaoUser maintainer = environment.Context.Users.Single(user => user.UserName == Maintainer);
        maintainer.IsMaintainer = false;
        environment.Context.SaveChanges();
        using HttpResponseMessage revoked = await fresh.SendAsync(HttpMethod.Get);
        Assert.Equal(HttpStatusCode.Forbidden, revoked.StatusCode);
    }

    [Fact]
    public async Task EnablingRequiresTheRevisionOfTheReviewedRules()
    {
        using ExportTestEnvironment environment = new();
        SetUpLegacyDisabledPolicy(environment);
        await using WebApplication app = await CreateServerAsync(environment);
        using AdminSession editor = await SignInMaintainerAsync(app);
        using AdminSession reviewer = new(app.GetTestServer());
        using HttpResponseMessage secondLogin = await reviewer.WriteAsync(HttpMethod.Post, "/login", new { UserName = Maintainer, Password, TurnstileToken });
        Assert.Equal(HttpStatusCode.NoContent, secondLogin.StatusCode);
        using HttpResponseMessage added = await editor.WriteAsync(HttpMethod.Post, "/rules", new ClientUserAgentRule { ClientName = "Snap Hutao" });
        Assert.Equal(HttpStatusCode.NoContent, added.StatusCode);
        JsonElement reviewed = await ReadPolicyAsync(reviewer);
        Guid id = reviewed.GetProperty("rules")[0].GetProperty("Id").GetGuid();
        Guid revision = reviewed.GetProperty("revision").GetGuid();
        using HttpResponseMessage deleted = await editor.WriteAsync(HttpMethod.Delete, $"/rules/{id}?revision={revision}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        using HttpResponseMessage missingRevision = await reviewer.WriteAsync(HttpMethod.Put, "/settings", new { Enabled = true });
        Assert.Equal(HttpStatusCode.BadRequest, missingRevision.StatusCode);
        using HttpResponseMessage stale = await reviewer.WriteAsync(HttpMethod.Put, "/settings", new { Enabled = true, Revision = revision });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        JsonElement current = await ReadPolicyAsync(reviewer);
        Assert.False(current.GetProperty("enabled").GetBoolean());
        Assert.Empty(current.GetProperty("rules").EnumerateArray());
        using HttpResponseMessage confirmed = await reviewer.WriteAsync(HttpMethod.Put, "/settings", new { Enabled = true, Revision = current.GetProperty("revision").GetGuid() });
        Assert.Equal(HttpStatusCode.NoContent, confirmed.StatusCode);
        Assert.True((await ReadPolicyAsync(reviewer)).GetProperty("enabled").GetBoolean());
    }

    [Fact]
    public async Task DeletingTheLastRuleRequiresReviewingTheCurrentPolicy()
    {
        using ExportTestEnvironment environment = new();
        await using WebApplication app = await CreateServerAsync(environment);
        using AdminSession admin = await SignInMaintainerAsync(app);
        using HttpResponseMessage add = await admin.WriteAsync(HttpMethod.Post, "/rules", new ClientUserAgentRule { ClientName = "OtherClient" });
        Assert.Equal(HttpStatusCode.NoContent, add.StatusCode);
        JsonElement reviewed = await ReadPolicyAsync(admin);
        Guid revision = reviewed.GetProperty("revision").GetGuid();
        Guid otherRule = reviewed.GetProperty("rules")[1].GetProperty("Id").GetGuid();
        Guid officialRule = reviewed.GetProperty("rules")[0].GetProperty("Id").GetGuid();

        using HttpResponseMessage firstDelete = await admin.WriteAsync(HttpMethod.Delete, $"/rules/{otherRule}?revision={revision}");
        Assert.Equal(HttpStatusCode.NoContent, firstDelete.StatusCode);
        using HttpResponseMessage missingRevision = await admin.WriteAsync(HttpMethod.Delete, $"/rules/{officialRule}");
        Assert.Equal(HttpStatusCode.BadRequest, missingRevision.StatusCode);
        using HttpResponseMessage stale = await admin.WriteAsync(HttpMethod.Delete, $"/rules/{officialRule}?revision={revision}");
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        JsonElement current = await ReadPolicyAsync(admin);
        Assert.Equal(officialRule, Assert.Single(current.GetProperty("rules").EnumerateArray()).GetProperty("Id").GetGuid());
        Guid currentRevision = current.GetProperty("revision").GetGuid();
        using HttpResponseMessage confirmed = await admin.WriteAsync(HttpMethod.Delete, $"/rules/{officialRule}?revision={currentRevision}");
        Assert.Equal(HttpStatusCode.NoContent, confirmed.StatusCode);
        current = await ReadPolicyAsync(admin);
        Assert.True(current.GetProperty("enabled").GetBoolean());
        Assert.Empty(current.GetProperty("rules").EnumerateArray());
    }

    [Fact]
    public async Task OnlyBackupEndpointsAreEnabledByDefaultAndCanBeToggledIndependently()
    {
        using ExportTestEnvironment environment = new();
        await using WebApplication app = await CreateServerAsync(environment);
        using AdminSession admin = await SignInMaintainerAsync(app);
        JsonElement current = await ReadPolicyAsync(admin);
        Assert.True(current.GetProperty("enabled").GetBoolean());
        Assert.Equal("Snap Hutao", current.GetProperty("rules")[0].GetProperty("ClientName").GetString());
        JsonElement[] endpoints = current.GetProperty("endpoints").EnumerateArray().ToArray();
        string[] enabled = endpoints.Where(endpoint => endpoint.GetProperty("enabled").GetBoolean()).Select(endpoint => endpoint.GetProperty("id").GetString()!).Order().ToArray();
        Assert.Equal(new[] { "GET /GachaLog/Delete", "GET /GachaLog/EndIds", "GET /GachaLog/Entries", "GET /GachaLog/LimitedRetrieve", "POST /GachaLog/Retrieve", "POST /GachaLog/Upload" }, enabled);
        Assert.True(Assert.Single(endpoints, endpoint => endpoint.GetProperty("id").GetString() == "POST /Redeem/Use").GetProperty("desktopBranchOnly").GetBoolean());
        Assert.DoesNotContain(endpoints, endpoint => endpoint.GetProperty("id").GetString() is "GET /GachaLog/WebExport/Config"
            or "GET /Passport/v2/LoggedInDevices" or "POST /Passport/v2/RevokeAllTokens" or "GET /OAuth/Status" or "GET /OAuth/Unbind");

        using HttpClient desktop = app.GetTestClient();
        JwtSecurityToken credential = new(claims: [new Claim(PassportClaimTypes.UserId, "1")], expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: new(SigningKey, SecurityAlgorithms.HmacSha256));
        desktop.DefaultRequestHeaders.Authorization = new("Bearer", new JwtSecurityTokenHandler().WriteToken(credential));
        using HttpResponseMessage guarded = await desktop.GetAsync("/GachaLog/Entries");
        Assert.Equal(ReturnCode.ClientUserAgentNotAllowed, await ReadCodeAsync(guarded));
        using HttpResponseMessage allowed = await DesktopRequestAsync(desktop, HttpMethod.Get, "/GachaLog/Entries", "Snap Hutao/1.17.1.0");
        Assert.Equal(ReturnCode.Success, await ReadCodeAsync(allowed));
        using HttpResponseMessage statistics = await desktop.GetAsync(GachaStatistics);
        Assert.Equal(ReturnCode.Success, await ReadCodeAsync(statistics));

        Guid revision = current.GetProperty("revision").GetGuid();
        using HttpResponseMessage invalid = await admin.WriteAsync(HttpMethod.Put, "/endpoints", new { EndpointId = "POST /Passport/v2/RevokeAllTokens", Enabled = true, Revision = revision });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using HttpResponseMessage disabled = await admin.WriteAsync(HttpMethod.Put, "/endpoints", new { EndpointId = "GET /GachaLog/Entries", Enabled = false, Revision = revision });
        Assert.Equal(HttpStatusCode.NoContent, disabled.StatusCode);
        using HttpResponseMessage disabledEntries = await desktop.GetAsync("/GachaLog/Entries");
        Assert.Equal(ReturnCode.Success, await ReadCodeAsync(disabledEntries));
        using HttpResponseMessage retrieve = await desktop.PostAsJsonAsync("/GachaLog/Retrieve", new { });
        Assert.Equal(ReturnCode.ClientUserAgentNotAllowed, await ReadCodeAsync(retrieve));

        const string statsId = "GET " + GachaStatistics;
        using HttpResponseMessage stale = await admin.WriteAsync(HttpMethod.Put, "/endpoints", new { EndpointId = statsId, Enabled = true, Revision = revision });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        revision = (await ReadPolicyAsync(admin)).GetProperty("revision").GetGuid();
        using HttpResponseMessage enabledStatistics = await admin.WriteAsync(HttpMethod.Put, "/endpoints", new { EndpointId = statsId, Enabled = true, Revision = revision });
        Assert.Equal(HttpStatusCode.NoContent, enabledStatistics.StatusCode);
        using HttpResponseMessage guardedStatistics = await desktop.GetAsync(GachaStatistics);
        Assert.Equal(ReturnCode.ClientUserAgentNotAllowed, await ReadCodeAsync(guardedStatistics));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnavailablePolicyReturnsServiceUnavailableWithoutAllowingDesktopAccess(bool missingTable)
    {
        using ExportTestEnvironment environment = new();
        if (missingTable)
        {
            await environment.Context.Database.ExecuteSqlRawAsync("DROP TABLE client_user_agent_policy");
        }
        else
        {
            await environment.Context.ClientUserAgentPolicies.ExecuteDeleteAsync();
        }

        await using WebApplication app = await CreateServerAsync(environment);
        using AdminSession session = await SignInMaintainerAsync(app);
        using HttpResponseMessage adminPolicy = await session.SendAsync(HttpMethod.Get);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, adminPolicy.StatusCode);
        using HttpResponseMessage adminWrite = await session.WriteAsync(HttpMethod.Put, "/settings", new { Enabled = false, Revision = Guid.Empty });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, adminWrite.StatusCode);
        using HttpClient desktop = app.GetTestClient();
        using HttpResponseMessage guarded = await desktop.GetAsync(GachaStatistics);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, guarded.StatusCode);
        Assert.Equal(ReturnCode.InternalStateException, await ReadCodeAsync(guarded));
        Assert.True(guarded.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task TokenRevocationDoesNotDependOnUserAgentAndStaysAccountScoped()
    {
        using ExportTestEnvironment environment = new();
        await using WebApplication app = await CreateServerAsync(environment);
        var actions = app.Services.GetRequiredService<IActionDescriptorCollectionProvider>().ActionDescriptors.Items
            .OfType<ControllerActionDescriptor>().Where(action => action.ControllerTypeInfo.AsType() == typeof(PassportV2Controller));
        foreach (string actionName in new[] { nameof(PassportV2Controller.GetLoggedInDevicesAsync), nameof(PassportV2Controller.RevokeTokenAsync), nameof(PassportV2Controller.RevokeAllTokensAsync) })
        {
            ControllerActionDescriptor action = Assert.Single(actions, item => item.MethodInfo.Name == actionName);
            Assert.Contains(action.EndpointMetadata, item => item is AuthorizeAttribute);
            Assert.DoesNotContain(action.FilterDescriptors, descriptor => descriptor.Filter is ValidateClientUserAgentAttribute);
        }

        environment.Context.RefreshTokens.AddRange(
            new RefreshToken { UserId = 1, DeviceId = "shared-device", Token = "synthetic-account-one" },
            new RefreshToken { UserId = 1, DeviceId = "shared-device", Token = "synthetic-account-one-second" },
            new RefreshToken { UserId = 1, DeviceId = "another-device", Token = "synthetic-account-one-another-device" },
            new RefreshToken { UserId = 2, DeviceId = "shared-device", Token = "synthetic-account-two" });
        await environment.Context.SaveChangesAsync();
        environment.Options.JwtRaw = "Synthetic token revocation fixture only";
        using IServiceScope scope = app.Services.CreateScope();
        PassportService service = new(scope.ServiceProvider.GetRequiredService<UserManager<HutaoUser>>(), environment.Context, environment.Options);
        Assert.Equal(3, (await service.GetLoggedInDevicesAsync(1, new("another-device", "Fixture", "Test OS"))).Count);
        Assert.True(await service.RevokeRefreshTokenAsync(1, "shared-device"));
        Assert.Equal(new[] { "synthetic-account-one-another-device", "synthetic-account-two" },
            await environment.Context.RefreshTokens.OrderBy(token => token.UserId).Select(token => token.Token).ToArrayAsync());
        Assert.False(await service.RevokeRefreshTokenAsync(1, "shared-device"));
        await service.RevokeAllUserTokensAsync(1);
        Assert.Equal("synthetic-account-two", await environment.Context.RefreshTokens.Select(token => token.Token).SingleAsync());
    }

    [Fact]
    public async Task AuthenticatedOwnersCanInspectAndUnbindOAuthDespiteClientRestrictions()
    {
        using ExportTestEnvironment environment = new();
        ClientUserAgentPolicy policy = environment.Context.ClientUserAgentPolicies.Single();
        policy.EnabledEndpointsJson = null;
        policy.RulesJson = "[]";
        (await environment.Context.Users.SingleAsync(user => user.Id == 1)).PasswordHash = "test-password-hash";
        environment.Context.OAuthBindIdentities.AddRange(
            new OAuthBindIdentity { UserId = 1, DisplayName = "Owner", ProviderId = "github-owner", RefreshToken = "fixture-one" },
            new OAuthBindIdentity { UserId = 2, DisplayName = "Other", ProviderId = "github-other", RefreshToken = "fixture-two" });
        await environment.Context.SaveChangesAsync();
        await using WebApplication app = await CreateServerAsync(environment);
        using HttpClient client = app.GetTestClient();
        using HttpResponseMessage anonymous = await client.GetAsync("/OAuth/Unbind?provider=Github");
        Assert.Equal(ReturnCode.LoginFail, await ReadCodeAsync(anonymous));

        JwtSecurityToken credential = new(claims: [new Claim(PassportClaimTypes.UserId, "1")], expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: new(SigningKey, SecurityAlgorithms.HmacSha256));
        client.DefaultRequestHeaders.Authorization = new("Bearer", new JwtSecurityTokenHandler().WriteToken(credential));
        using HttpResponseMessage denied = await client.GetAsync(GachaStatistics);
        Assert.Equal(ReturnCode.ClientUserAgentNotAllowed, await ReadCodeAsync(denied));
        using var discordStatus = await client.GetAsync("/OAuth/Status?provider=Discord");
        using var discordUnbind = await client.GetAsync("/OAuth/Unbind?provider=1");
        Assert.Equal(HttpStatusCode.BadRequest, discordStatus.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, discordUnbind.StatusCode);
        using HttpResponseMessage status = await client.GetAsync("/OAuth/Status?provider=Github");
        using JsonDocument json = JsonDocument.Parse(await status.Content.ReadAsStringAsync());
        Assert.Equal("Owner", json.RootElement.GetProperty("data").GetProperty("DisplayName").GetString());
        using HttpResponseMessage unbound = await client.GetAsync("/OAuth/Unbind?provider=Github");
        Assert.Equal(ReturnCode.Success, await ReadCodeAsync(unbound));
        Assert.Equal(2, await environment.Context.OAuthBindIdentities.Select(identity => identity.UserId).SingleAsync());
    }

    [Theory]
    [InlineData("192.0.2.10", "192.0.2.0/24")]
    [InlineData("192.0.2.10", "::ffff:192.0.2.10")]
    [InlineData("::ffff:192.0.2.10", "::ffff:192.0.2.0/120")]
    public void TrustedIngressKeepsAdminLoginClientAddressesSeparate(string peer, string trustedProxy)
    {
        DefaultHttpContext context = new();
        context.Connection.RemoteIpAddress = IPAddress.Parse(peer);
        context.Request.Headers["X-Forwarded-For"] = "198.51.100.99";
        context.Request.Headers["X-Real-IP"] = "198.51.100.11";
        Assert.Equal("192.0.2.10", ClientIpAddress.Resolve(context, []));
        Assert.Equal("192.0.2.10", ClientIpAddress.Resolve(context, ["::/0"]));
        string[] trusted = [trustedProxy];
        Assert.Equal("198.51.100.11", ClientIpAddress.Resolve(context, trusted));
        context.Request.Headers["X-Real-IP"] = "198.51.100.12";
        Assert.Equal("198.51.100.12", ClientIpAddress.Resolve(context, trusted));
        context.Request.Headers.Remove("X-Real-IP");
        Assert.Equal("192.0.2.10", ClientIpAddress.Resolve(context, trusted));
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_MYSQL")]
    public async Task MySqlMigrationSeedsBackupDefaultsAndPreservesConfiguredPolicies()
    {
        const string beforeUaMigration = "20250714120810_FlattenRefreshTokenDeviceInfo";
        const string initialUaMigration = "20261205184242_AddClientUserAgentPolicy";
        const string endpointMigration = "20261206045204_ConfigureClientUserAgentEndpoints";
        const string chosenEndpoints = """["GET /GachaLog/Entries","POST /Redeem/Use"]""";
        const string addEndpointColumn = "ALTER TABLE `client_user_agent_policy` ADD COLUMN `EnabledEndpointsJson` longtext CHARACTER SET utf8mb4 NULL;";

        MySqlConnector.MySqlConnectionStringBuilder connection = new(Environment.GetEnvironmentVariable("HUTAO_EXPORT_TEST_MYSQL")!)
        {
            Database = $"hutao_ua_{Guid.NewGuid():N}",
        };
        DbContextOptionsBuilder<AppDbContext> builder = new();
        builder.UseMySql(connection.ConnectionString, new MySqlServerVersion(new Version(8, 4, 0)));
        await using AppDbContext db = new(builder.Options);
        try
        {
            await db.Database.MigrateAsync(beforeUaMigration);
            await db.Database.MigrateAsync(initialUaMigration);

            // MySQL committed the column addition before EF could record the migration.
            await db.Database.ExecuteSqlRawAsync(addEndpointColumn);
            Assert.Contains(endpointMigration, await db.Database.GetPendingMigrationsAsync());
            await db.Database.MigrateAsync();
            Assert.False(db.Database.HasPendingModelChanges());
            ClientUserAgentPolicy policy = await db.ClientUserAgentPolicies.AsNoTracking().SingleAsync();
            Assert.True(policy.Enabled);
            Assert.Equal(6, ClientUserAgentService.ReadEnabledEndpoints(policy)!.Count);
            Assert.Equal("Snap Hutao", Assert.Single(ClientUserAgentService.ReadRules(policy)).ClientName);

            await db.ClientUserAgentPolicies.ExecuteUpdateAsync(setters => setters.SetProperty(p => p.EnabledEndpointsJson, chosenEndpoints));
            await db.Database.MigrateAsync(initialUaMigration);

            // MySQL committed the column removal before EF could delete the history entry.
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
                SELECT {endpointMigration}, `ProductVersion` FROM `__EFMigrationsHistory` WHERE `MigrationId` = {initialUaMigration};
                """);
            await db.Database.MigrateAsync(initialUaMigration);
            Assert.Equal(0, await db.Database.SqlQueryRaw<int>("SELECT Enabled AS Value FROM client_user_agent_policy WHERE Id = 1").SingleAsync());
            Assert.Equal(policy.RulesJson, await db.Database.SqlQueryRaw<string>("SELECT RulesJson AS Value FROM client_user_agent_policy WHERE Id = 1").SingleAsync());
            Guid configuredRevision = Guid.NewGuid();
            string configuredRules = """[{"Id":"298a7384-79dc-40ab-a707-90b825101df8","ClientName":"OtherClient","Mode":"Any"}]""";
            await db.Database.ExecuteSqlAsync($"UPDATE client_user_agent_policy SET Revision = {configuredRevision}, RulesJson = {configuredRules} WHERE Id = 1");
            await db.Database.ExecuteSqlRawAsync(addEndpointColumn);
            await db.Database.MigrateAsync();
            ClientUserAgentPolicy restored = await db.ClientUserAgentPolicies.AsNoTracking().SingleAsync();
            Assert.False(restored.Enabled);
            Assert.Equal(chosenEndpoints, restored.EnabledEndpointsJson);
            Assert.Equal(configuredRules, restored.RulesJson);

            // The data changes and cleanup can also commit before EF records the upgrade.
            await db.Database.ExecuteSqlAsync($"DELETE FROM `__EFMigrationsHistory` WHERE `MigrationId` = {endpointMigration};");
            await db.Database.MigrateAsync();
            ClientUserAgentPolicy replayed = await db.ClientUserAgentPolicies.AsNoTracking().SingleAsync();
            Assert.False(replayed.Enabled);
            Assert.Equal(chosenEndpoints, replayed.EnabledEndpointsJson);
            Assert.Equal(configuredRules, replayed.RulesJson);
            Assert.Equal(restored.Revision, replayed.Revision);

            await db.Database.MigrateAsync(beforeUaMigration);
            await db.Database.MigrateAsync(initialUaMigration);
            await db.Database.ExecuteSqlAsync($"UPDATE client_user_agent_policy SET Enabled = 1, Revision = {configuredRevision}, RulesJson = {configuredRules} WHERE Id = 1");
            await db.Database.MigrateAsync();
            ClientUserAgentPolicy configured = await db.ClientUserAgentPolicies.AsNoTracking().SingleAsync();
            Assert.True(configured.Enabled);
            Assert.Null(configured.EnabledEndpointsJson);
            Assert.Equal(configuredRevision, configured.Revision);
            Assert.Equal("OtherClient", Assert.Single(ClientUserAgentService.ReadRules(configured)).ClientName);
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }

    [Fact]
    public async Task StalePolicyWriteCannotUndoAnotherManagersChange()
    {
        using ExportTestEnvironment environment = new();
        SetUpLegacyDisabledPolicy(environment);
        DbContextOptionsBuilder<AppDbContext> builder = new();
        builder.UseSqlite(environment.Context.Database.GetDbConnection());
        await using AppDbContext firstContext = new(builder.Options);
        await using AppDbContext secondContext = new(builder.Options);
        ClientUserAgentService first = new(firstContext);
        ClientUserAgentService second = new(secondContext);
        ClientUserAgentPolicy current = Assert.IsType<ClientUserAgentPolicy>(await first.ReadPolicyAsync(default));
        ClientUserAgentPolicy stale = Assert.IsType<ClientUserAgentPolicy>(await second.ReadPolicyAsync(default));
        current.Enabled = true;
        await first.SaveAsync(current, [new() { ClientName = "Snap Hutao" }], default);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveAsync(stale, [], default));
        Assert.True(await environment.Context.ClientUserAgentPolicies.AsNoTracking().Select(policy => policy.Enabled).SingleAsync());
    }

    [Theory]
    [InlineData("sNAP hUTAO/1.17.1.0", null)]
    [InlineData("Snap Hutao/1.17.1+build.42", null)]
    [InlineData("Snap Hutao/1.17.1-rc.1", ReturnCode.ClientVersionNotAllowed)]
    [InlineData("Snap Hutao/1.17.1.1", ReturnCode.ClientVersionNotAllowed)]
    [InlineData("Snap Hutao/1.18.0-rc.1", null)]
    [InlineData("Snap Hutao/1.18.0", ReturnCode.ClientVersionNotAllowed)]
    [InlineData("Snap Hutao", ReturnCode.ClientVersionNotAllowed)]
    [InlineData("Snap Hutao Beta/1.17.1", ReturnCode.ClientUserAgentNotAllowed)]
    [InlineData("Snap Hutao/1.17.1, OtherClient/2.0.0", ReturnCode.ClientUserAgentNotAllowed)]
    public async Task VersionRangeMatchesFullClientNameAndSemVerPrecedence(string userAgent, ReturnCode? expected)
    {
        using ExportTestEnvironment environment = new();
        ClientUserAgentService service = new(environment.Context);
        ClientUserAgentPolicy policy = Assert.IsType<ClientUserAgentPolicy>(await service.ReadPolicyAsync(default));
        policy.Enabled = true;
        await service.SaveAsync(policy, [new()
        {
            ClientName = "Snap Hutao", Mode = ClientVersionMode.Range, MinimumVersion = "1.17.1", MaximumVersion = "1.18.0", IncludeMaximum = false,
        }], default);
        DefaultHttpContext context = new();
        context.Request.Headers.UserAgent = userAgent;
        IActionResult? actual = await service.CheckAsync(context, "GET /GachaLog/Entries");
        if (expected is null)
        {
            Assert.Null(actual);
        }
        else
        {
            Assert.Equal(expected, Assert.IsType<Response>(Assert.IsType<JsonResult>(actual).Value).Code);
        }
    }

    private static async Task<WebApplication> CreateServerAsync(ExportTestEnvironment environment)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        IServiceCollection services = builder.Services;
        services.AddCors();
        services.AddSingleton(environment.Options);
        services.AddSingleton(environment.Context.Database.GetDbConnection());
        services.AddDbContext<AppDbContext>((provider, options) => options.UseSqlite(provider.GetRequiredService<DbConnection>()));
        services.AddIdentityCore<HutaoUser>().AddEntityFrameworkStores<AppDbContext>();
        services.AddAuthentication("Bearer").AddJwtBearer(options =>
        {
            options.TokenValidationParameters = new() { IssuerSigningKey = SigningKey, ValidateIssuerSigningKey = true, ValidateIssuer = false, ValidateAudience = false };
        });
        services.AddAuthorization();
        services.AddClientUserAgentManagement(environment.Options.ClientUserAgentAdmin);
        services.AddWebPortal();
        services.AddSingleton<IWebPortalStore, MemoryWebPortalStore>();
        environment.Handler.Payload = """{"success":true,"hostname":"export.example.com","action":"web_login"}""";
        services.AddSingleton(new TurnstileService(new HttpClient(environment.Handler, disposeHandler: false), environment.Settings));
        services.AddMemoryCache();
        services.AddScoped<GachaLogService>();
        services.AddScoped<Service.AbyssBackup.AbyssBackupService>();
        services.AddScoped<ValidateGachaLogPermission>();
        services.AddSwaggerGen(options =>
        {
            Program.ConfigureAbyssBackupSwagger(options);
            options.EnableAnnotations();
        });
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, ResponseAuthorizationMiddlewareResultHandler>();
        services.AddControllers(options => options.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true)
            .AddApplicationPart(typeof(ClientUserAgentAdminController).Assembly)
            .AddJsonOptions(options => options.JsonSerializerOptions.PropertyNamingPolicy = null);

        WebApplication app = builder.Build();
        Program.UsePrivateResponseHeaders(app);
        app.UseSwagger();
        app.UseCors();
        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync();
        app.GetTestServer().BaseAddress = new("https://localhost");
        return app;
    }

    private static async Task<Guid> GetRuleIdAsync(AdminSession session)
    {
        JsonElement policy = await ReadPolicyAsync(session);
        Assert.False(policy.GetProperty("enabled").GetBoolean());
        return policy.GetProperty("rules")[0].GetProperty("Id").GetGuid();
    }

    private static void SetUpLegacyDisabledPolicy(ExportTestEnvironment environment)
    {
        ClientUserAgentPolicy policy = environment.Context.ClientUserAgentPolicies.Single();
        policy.Enabled = false;
        policy.EnabledEndpointsJson = null;
        policy.RulesJson = "[]";
        environment.Context.SaveChanges();
        environment.Context.ChangeTracker.Clear();
    }

    private static async Task<JsonElement> ReadPolicyAsync(AdminSession session)
    {
        using HttpResponseMessage response = await session.SendAsync(HttpMethod.Get);
        response.EnsureSuccessStatusCode();
        using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.Clone();
    }

    private static async Task<AdminSession> SignInMaintainerAsync(WebApplication app)
    {
        using IServiceScope scope = app.Services.CreateScope();
        UserManager<HutaoUser> users = scope.ServiceProvider.GetRequiredService<UserManager<HutaoUser>>();
        Assert.True((await users.CreateAsync(new() { UserName = Maintainer, IsMaintainer = true }, Password)).Succeeded);
        AdminSession session = new(app.GetTestServer());
        using HttpResponseMessage response = await session.WriteAsync(HttpMethod.Post, "/login", new { UserName = Maintainer, Password, TurnstileToken });
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        return session;
    }

    private static async Task<ReturnCode?> ReadCodeAsync(HttpResponseMessage response)
    {
        using JsonDocument json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.TryGetProperty("retcode", out JsonElement code) ? (ReturnCode)code.GetInt32() : null;
    }

    private static async Task<HttpResponseMessage> DesktopPostAsync(HttpClient client, string path, string userAgent)
    {
        return await DesktopRequestAsync(client, HttpMethod.Post, path, userAgent);
    }

    private static async Task<HttpResponseMessage> DesktopRequestAsync(HttpClient client, HttpMethod method, string path, string userAgent)
    {
        using HttpRequestMessage request = new(method, path);
        if (method == HttpMethod.Post)
        {
            request.Content = JsonContent.Create(new { });
        }

        request.Headers.TryAddWithoutValidation("User-Agent", userAgent);
        return await client.SendAsync(request);
    }

    private sealed class AdminSession : IDisposable
    {
        private readonly HttpClient client;
        private readonly CookieContainer cookies = new();

        public AdminSession(TestServer server)
        {
            client = server.CreateClient();
        }

        public async Task<HttpResponseMessage> WriteAsync(HttpMethod method, string path, object? body = null)
        {
            using HttpResponseMessage response = await SendAsync(HttpMethod.Get, "/antiforgery");
            response.EnsureSuccessStatusCode();
            using JsonDocument token = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return await SendAsync(method, path, body, token.RootElement.GetProperty("token").GetString());
        }

        public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path = "", object? body = null, string? token = null)
        {
            Uri uri = new(client.BaseAddress!, $"{Api}{path}");
            using HttpRequestMessage request = new(method, uri);
            request.Headers.TryAddWithoutValidation("Cookie", cookies.GetCookieHeader(uri));
            if (body is not null)
            {
                request.Content = JsonContent.Create(body);
            }

            if (token is not null)
            {
                request.Headers.Add(ClientUserAgentAdminAuthentication.AntiforgeryHeader, token);
            }

            HttpResponseMessage response = await client.SendAsync(request);
            if (response.Headers.TryGetValues("Set-Cookie", out IEnumerable<string>? headers))
            {
                foreach (string header in headers)
                {
                    cookies.SetCookies(uri, header);
                }
            }

            return response;
        }

        public void Dispose()
        {
            client.Dispose();
        }
    }
}
