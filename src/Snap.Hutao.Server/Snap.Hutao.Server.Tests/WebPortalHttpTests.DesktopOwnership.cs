// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Snap.Hutao.Server.Model.Entity;
using Snap.Hutao.Server.Model.Entity.Passport;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Snap.Hutao.Server.Tests;

public sealed partial class WebPortalHttpTests
{
    private const string DesktopAdmin = "/api/web/maintenance/desktop-applications";
    private const string DeveloperApps = "/api/web/account/developer-applications";
    private const string OtherDeveloper = "other@example.com";

    [Fact]
    public async Task DesktopOwnershipRequiresMaintainerAndVerifiedSelectionAndGrantsFullControl()
    {
        using ExportTestEnvironment environment = new();
        environment.Handler.Payload = LoginCaptcha;
        await environment.Context.Users.Where(user => user.Id == 1)
            .ExecuteUpdateAsync(setters => setters.SetProperty(user => user.IsMaintainer, true).SetProperty(user => user.IsLicensedDeveloper, true));
        await using WebApplication app = await CreateServerAsync(environment);
        using (IServiceScope scope = app.Services.CreateScope())
        {
            UserManager<HutaoUser> manager = scope.ServiceProvider.GetRequiredService<UserManager<HutaoUser>>();
            Assert.True((await manager.AddPasswordAsync((await manager.FindByNameAsync(OtherDeveloper))!, Password)).Succeeded);
        }

        using Browser admin = new(app.GetTestServer());
        using Browser developer = new(app.GetTestServer());
        await SignInAsync(admin, Owner);
        await SignInAsync(developer, OtherDeveloper);
        Guid id = await RegisterLegacyAppAsync(admin);
        string path = $"{DesktopAdmin}/{id}/owner";
        var target = new { UserId = 2, UserName = OtherDeveloper, OwnerRevision = await ReadOwnerRevisionAsync(admin, id) };
        using HttpResponseMessage csrf = await admin.SendAsync(HttpMethod.Put, path, target);
        Assert.Equal(HttpStatusCode.BadRequest, csrf.StatusCode);
        using HttpResponseMessage unlicensed = await admin.WriteAsync(HttpMethod.Put, path, target);
        Assert.Equal(HttpStatusCode.Conflict, unlicensed.StatusCode);
        await environment.Context.Users.Where(user => user.Id == 2)
            .ExecuteUpdateAsync(setters => setters.SetProperty(user => user.IsLicensedDeveloper, true));
        using HttpResponseMessage self = await developer.WriteAsync(HttpMethod.Put, path, target);
        Assert.Equal(HttpStatusCode.Forbidden, self.StatusCode);
        using HttpResponseMessage changed = await admin.WriteAsync(HttpMethod.Put, path, target with { UserName = Owner });
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        using HttpResponseMessage missing = await admin.WriteAsync(HttpMethod.Put, $"{DesktopAdmin}/{Guid.NewGuid()}/owner", target);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        using HttpResponseMessage before = await developer.SendAsync(HttpMethod.Get, DeveloperApps);
        Assert.Empty((await before.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray());

        using HttpResponseMessage noRevision = await admin.WriteAsync(HttpMethod.Put, path, new { target.UserId, target.UserName });
        Assert.Equal(HttpStatusCode.BadRequest, noRevision.StatusCode);
        using HttpResponseMessage assigned = await admin.WriteAsync(HttpMethod.Put, path, target);
        Assert.Equal(HttpStatusCode.NoContent, assigned.StatusCode);
        using HttpResponseMessage retry = await admin.WriteAsync(HttpMethod.Put, path, target);
        Assert.Equal(HttpStatusCode.NoContent, retry.StatusCode);
        using HttpResponseMessage overwrite = await admin.WriteAsync(HttpMethod.Put, path, target with { UserId = 1, UserName = Owner });
        Assert.Equal(HttpStatusCode.Conflict, overwrite.StatusCode);
        AccountManagementAudit audit = await environment.Context.AccountManagementAudits.SingleAsync();
        Assert.Equal((1, 2, "desktopOwnerAssigned"), (audit.ActorId, audit.UserId, audit.Action));
        Assert.Contains(id.ToString(), audit.Reason);
        using HttpResponseMessage registered = await admin.SendAsync(HttpMethod.Get, DesktopAdmin);
        JsonElement entry = Assert.Single((await registered.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray());
        Assert.Equal(2, entry.GetProperty("ownerId").GetInt32());
        Assert.Equal(OtherDeveloper, entry.GetProperty("owner").GetString());
        Assert.False(entry.TryGetProperty("ownerRevision", out _));
        using HttpResponseMessage after = await developer.SendAsync(HttpMethod.Get, DeveloperApps);
        JsonElement owned = Assert.Single((await after.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray());
        Assert.Equal(id, owned.GetProperty("clientId").GetGuid());
        Assert.Equal("approved", owned.GetProperty("status").GetString());
        Assert.Equal("identity", owned.GetProperty("currentScope").GetString());
        using HttpResponseMessage denied = await admin.WriteAsync(HttpMethod.Post, $"{DeveloperApps}/{id}/disable");
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);

        string changes = $"{DeveloperApps}/{id}/scope-requests";
        var request = new { SubmissionId = Guid.NewGuid(), Scope = "profile" };
        using HttpResponseMessage pending = await developer.WriteAsync(HttpMethod.Post, changes, request);
        Assert.Equal(HttpStatusCode.Created, pending.StatusCode);
        Guid changeId = (await pending.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        using HttpResponseMessage rejected = await admin.WriteAsync(HttpMethod.Post, $"{DesktopAdmin}/requests/{changeId}/review",
            new { Approve = false, Reason = "Please document usage." });
        Assert.Equal(HttpStatusCode.NoContent, rejected.StatusCode);
        using HttpResponseMessage resubmit = await developer.WriteAsync(HttpMethod.Post, changes, request with { SubmissionId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.Created, resubmit.StatusCode);
        using HttpResponseMessage disabled = await developer.WriteAsync(HttpMethod.Post, $"{DeveloperApps}/{id}/disable");
        Assert.Equal(HttpStatusCode.NoContent, disabled.StatusCode);
        Assert.True(await environment.Context.DesktopApplicationRequests.AnyAsync(item => item.TargetClientId == id && item.Status == ReviewStatus.Revoked));
        Guid stopped = await RegisterLegacyAppAsync(admin);
        Guid stoppedRevision = await ReadOwnerRevisionAsync(admin, stopped);
        using HttpResponseMessage stop = await admin.WriteAsync(HttpMethod.Post, $"{DesktopAdmin}/{stopped}/disable");
        stop.EnsureSuccessStatusCode();
        using HttpResponseMessage late = await admin.WriteAsync(HttpMethod.Put, $"{DesktopAdmin}/{stopped}/owner", target with { OwnerRevision = stoppedRevision });
        Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
    }

    [Fact]
    public async Task DesktopOwnershipRejectsOldConfirmationAfterOwnerDeletion()
    {
        await VerifyOwnerDeletionAsync(mysql: false);
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_MYSQL")]
    public async Task DesktopOwnershipRejectsOldConfirmationAfterOwnerDeletionOnMySql()
    {
        await VerifyOwnerDeletionAsync(mysql: true);
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_MYSQL")]
    public async Task DesktopOwnershipSerializesCompetingAssignmentsAndDisable()
    {
        using ExportTestEnvironment environment = new(mysql: true);
        environment.Handler.Payload = LoginCaptcha;
        await environment.Context.Users.ExecuteUpdateAsync(setters => setters.SetProperty(user => user.IsMaintainer, true).SetProperty(user => user.IsLicensedDeveloper, true));
        await using WebApplication app = await CreateServerAsync(environment);
        using Browser admin = new(app.GetTestServer());
        await SignInAsync(admin, Owner);
        Guid id = await RegisterLegacyAppAsync(admin);
        string path = $"{DesktopAdmin}/{id}/owner";
        var target = new { UserId = 1, UserName = Owner, OwnerRevision = await ReadOwnerRevisionAsync(admin, id) };
        HttpResponseMessage[] results = await Task.WhenAll(
            admin.WriteAsync(HttpMethod.Put, path, target),
            admin.WriteAsync(HttpMethod.Put, path, target with { UserId = 2, UserName = OtherDeveloper }));
        using HttpResponseMessage success = Assert.Single(results, response => response.StatusCode == HttpStatusCode.NoContent);
        using HttpResponseMessage conflict = Assert.Single(results, response => response.StatusCode == HttpStatusCode.Conflict);
        int winner = success == results[0] ? 1 : 2;
        Assert.Equal(winner, (await environment.Context.DesktopApplicationRequests.SingleAsync()).UserId);
        Assert.Equal(winner, (await environment.Context.AccountManagementAudits.SingleAsync()).UserId);
        using HttpResponseMessage list = await admin.SendAsync(HttpMethod.Get, DesktopAdmin);
        list.EnsureSuccessStatusCode();
        Assert.Equal(winner, Assert.Single((await list.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray()).GetProperty("ownerId").GetInt32());

        Guid race = await RegisterLegacyAppAsync(admin);
        var raceTarget = target with { OwnerRevision = await ReadOwnerRevisionAsync(admin, race) };
        Task<HttpResponseMessage> assign = admin.WriteAsync(HttpMethod.Put, $"{DesktopAdmin}/{race}/owner", raceTarget);
        using HttpResponseMessage disable = await admin.WriteAsync(HttpMethod.Post, $"{DesktopAdmin}/{race}/disable");
        using HttpResponseMessage assignment = await assign;
        disable.EnsureSuccessStatusCode();
        Assert.Contains(assignment.StatusCode, new[] { HttpStatusCode.NoContent, HttpStatusCode.Conflict });
        Assert.Equal(assignment.IsSuccessStatusCode, await environment.Context.DesktopApplicationRequests.AnyAsync(item => item.ApplicationId == race));
        Assert.True(await environment.Context.DesktopApplications.AnyAsync(item => item.Id == race && item.DisabledAt != null));

        Guid owned = await RegisterLegacyAppAsync(admin);
        var selected = target with { OwnerRevision = await ReadOwnerRevisionAsync(admin, owned) };
        using HttpResponseMessage linked = await admin.WriteAsync(HttpMethod.Put, $"{DesktopAdmin}/{owned}/owner", selected);
        linked.EnsureSuccessStatusCode();
        const string account = "/api/web/maintenance/users/1";
        using HttpResponseMessage details = await admin.SendAsync(HttpMethod.Get, account);
        string? revision = (await details.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("account").GetProperty("revision").GetString();
        Task<HttpResponseMessage> submit = admin.WriteAsync(HttpMethod.Post, $"{DeveloperApps}/{owned}/scope-requests",
            new { SubmissionId = Guid.NewGuid(), Scope = "profile" });
        using HttpResponseMessage revoke = await admin.WriteAsync(HttpMethod.Put, account + "/developer",
            new { Enabled = false, Revision = revision, Reason = "Fixture withdrawal" });
        using HttpResponseMessage submitted = await submit;
        revoke.EnsureSuccessStatusCode();
        Assert.Contains(submitted.StatusCode, new[] { HttpStatusCode.Created, HttpStatusCode.Forbidden });
        Assert.False(await environment.Context.DesktopApplicationRequests.AnyAsync(item => item.TargetClientId == owned && item.Status == ReviewStatus.Pending));
        using HttpResponseMessage transfer = await admin.WriteAsync(HttpMethod.Put, $"{DesktopAdmin}/{owned}/owner", selected with { UserId = 2, UserName = OtherDeveloper });
        Assert.Equal(HttpStatusCode.Conflict, transfer.StatusCode);
        using HttpResponseMessage denied = await admin.WriteAsync(HttpMethod.Post, $"{DeveloperApps}/{owned}/disable");
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }

    private static async Task VerifyOwnerDeletionAsync(bool mysql)
    {
        using ExportTestEnvironment environment = new(mysql);
        environment.Handler.Payload = LoginCaptcha;
        await environment.Context.Users.ExecuteUpdateAsync(setters => setters
            .SetProperty(user => user.IsMaintainer, user => user.Id == 1)
            .SetProperty(user => user.IsLicensedDeveloper, true));
        await using WebApplication app = await CreateServerAsync(environment);
        using Browser admin = new(app.GetTestServer());
        await SignInAsync(admin, Owner);
        Guid id = await RegisterLegacyAppAsync(admin);
        string path = $"{DesktopAdmin}/{id}/owner";
        Guid revision = await ReadOwnerRevisionAsync(admin, id);
        var confirmation = new { UserId = 1, UserName = Owner, OwnerRevision = revision };

        // Another maintainer fills the vacancy while the first confirmation is open.
        using HttpResponseMessage assigned = await admin.WriteAsync(HttpMethod.Put, path,
            confirmation with { UserId = 2, UserName = OtherDeveloper });
        Assert.Equal(HttpStatusCode.NoContent, assigned.StatusCode);
        Assert.Equal(1, await environment.Context.Users.Where(user => user.Id == 2).ExecuteDeleteAsync());
        Assert.Empty(await environment.Context.DesktopApplicationRequests.ToListAsync());

        using HttpResponseMessage stale = await admin.WriteAsync(HttpMethod.Put, path, confirmation);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("desktopOwnerConflict", (await stale.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
        Assert.Empty(await environment.Context.DesktopApplicationRequests.ToListAsync());
        Assert.Equal(1, await environment.Context.AccountManagementAudits.CountAsync());

        Guid current = await ReadOwnerRevisionAsync(admin, id);
        Assert.NotEqual(revision, current);
        using HttpResponseMessage fresh = await admin.WriteAsync(HttpMethod.Put, path, confirmation with { OwnerRevision = current });
        Assert.Equal(HttpStatusCode.NoContent, fresh.StatusCode);
        Assert.Equal(1, (await environment.Context.DesktopApplicationRequests.SingleAsync()).UserId);
        Assert.Equal(2, await environment.Context.AccountManagementAudits.CountAsync());
    }

    private static async Task<Guid> ReadOwnerRevisionAsync(Browser admin, Guid clientId)
    {
        using HttpResponseMessage response = await admin.SendAsync(HttpMethod.Get, DesktopAdmin);
        response.EnsureSuccessStatusCode();
        JsonElement entry = (await response.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray()
            .Single(item => item.GetProperty("clientId").GetGuid() == clientId);
        return entry.GetProperty("ownerRevision").GetGuid();
    }

    private static async Task<Guid> RegisterLegacyAppAsync(Browser admin)
    {
        using HttpResponseMessage response = await admin.WriteAsync(HttpMethod.Post, DesktopAdmin, new
        {
            Name = "Legacy", Publisher = "Fixture", ProjectUrl = "https://example.com/project",
            RedirectUri = "http://127.0.0.1/legacy", Scope = "identity",
        });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("clientId").GetGuid();
    }
}
