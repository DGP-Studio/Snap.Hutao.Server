// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Model.WebPortal;
using Snap.Hutao.Server.Option;
using Snap.Hutao.Server.Service.GachaLog.WebExport;
using Snap.Hutao.Server.Service.Turnstile;
using Snap.Hutao.Server.Service.WebPortal;
using Xunit;

namespace Snap.Hutao.Server.Tests;

public sealed class MySqlExportTests
{
    [ExportIntegrationFact("HUTAO_EXPORT_TEST_MYSQL")]
    public async Task ExistingMigrationsApplyWithUpgradedProvider()
    {
        string connection = Environment.GetEnvironmentVariable("HUTAO_EXPORT_TEST_MYSQL")!;
        MySqlConnector.MySqlConnectionStringBuilder connectionBuilder = new(connection)
        {
            Database = "hutao_export_test_" + Guid.NewGuid().ToString("N")[..16],
        };
        DbContextOptions<AppDbContext> options = new DbContextOptionsBuilder<AppDbContext>()
            .UseMySql(connectionBuilder.ConnectionString, new MySqlServerVersion(new Version(8, 4, 0)))
            .Options;
        using AppDbContext context = new(options);
        try
        {
            await context.GetService<IMigrator>().MigrateAsync("20250713031215_RemoveLegacyGithubOAuth");
            Assert.NotEmpty(await context.Database.GetPendingMigrationsAsync());

            const string previous = "20261206080000_AddTurnstileSettings";
            await context.GetService<IMigrator>().MigrateAsync(previous);
            await context.Database.MigrateAsync();
            Assert.Null((await context.WebDiscordSettings.AsNoTracking().SingleAsync()).Enabled);
            Assert.Null((await context.WebGithubSettings.AsNoTracking().SingleAsync()).Enabled);
            Assert.Empty(await context.AccountManagementAudits.ToListAsync());
            Assert.Empty(await context.AccountEmailRecoveries.ToListAsync());
            Assert.Empty(await context.BenefitGrants.ToListAsync());
            HutaoUser user = new() { GachaLogExpireAt = DateTimeOffset.UtcNow.AddDays(10).ToUnixTimeSeconds() };
            context.Users.Add(user);
            await context.SaveChangesAsync();
            BenefitGrantService grants = new(context);
            BenefitGrantRequest request = new() { OperationId = Guid.NewGuid(), Service = "gachaLog", Days = 3 };
            var issued = await grants.GrantAsync(1, user.Id, request, default);
            Assert.Equal(AccountManagementResult.Success, issued.Result);
            long expiry = user.GachaLogExpireAt + (3 * 86_400);
            Assert.Equal(expiry, issued.Grant?.ExpiresAt);

            await context.GetService<IMigrator>().MigrateAsync(previous);
            Assert.Equal([
                "20261206153125_AddWebAccountManagement", "20261207000000_AddBenefitGrants",
                "20261207163608_AddDesktopApplicationAuthorization", "20261207172740_AddDesktopGachaBackups",
                "20261207190149_AddDeveloperPlatform", "20261209000000_AddDesktopScopeRequests",
                "20261210000000_AddWebGithubSettings",
                "20261217000000_AddWebDiscordSettings",
                "20261218071407_AddAbyssBackups",
                "20261218081824_AddAbyssCreateRevisions",
                "20261218170300_AddDesktopOwnerRevision",
            ],
                await context.Database.GetPendingMigrationsAsync());
            await context.Database.MigrateAsync();
            Assert.Empty(await context.Database.GetPendingMigrationsAsync());
            var replay = await grants.GrantAsync(1, user.Id, request, default);
            Assert.Equal(AccountManagementResult.Success, replay.Result);
            Assert.Equal(expiry, replay.Grant?.ExpiresAt);
            Assert.Equal(expiry, await context.Users.Select(item => item.GachaLogExpireAt).SingleAsync());
            Assert.Equal(1, await context.BenefitGrants.CountAsync());
            Assert.False(context.Database.HasPendingModelChanges());
            Assert.Equal(context.Database.GetMigrations().Last(), context.GetService<IMigrationsAssembly>().ModelSnapshot!.LastMigrationId);

            AppOptions deployment = new() { Turnstile = new() { SiteKey = "fixture-site", SecretKey = "fixture-secret", AllowedHostnames = ["example.com"] } };
            EphemeralDataProtectionProvider keys = new();
            TurnstileSettingsService settings = new(context, deployment, keys);
            TurnstilePolicy initial = Assert.IsType<TurnstilePolicy>(await settings.ReadAsync(default));
            Assert.True(initial.Required);
            Assert.Equal("fixture-site", initial.Widget.SiteKey);
            Assert.Equal(TurnstileUpdateResult.Saved, await settings.UpdateAsync(new()
            {
                Enabled = false,
                Revision = initial.Revision,
                SiteKey = "replacement-site",
                SecretKey = "replacement-secret",
                AllowedHostnames = ["new.example.com"],
            }, default));

            using AppDbContext replica = new(options);
            TurnstileSettingsService readback = new(replica, deployment, keys);
            TurnstilePolicy saved = Assert.IsType<TurnstilePolicy>(await readback.ReadAsync(default));
            Assert.False(saved.Required);
            Assert.Equal("replacement-secret", saved.Widget.SecretKey);
        }
        finally
        {
            await context.Database.EnsureDeletedAsync();
        }
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_MYSQL")]
    public async Task DiscordSettingsMigrationResumesAfterInterruptedUpgradeAndDowngrade()
    {
        const string previous = "20261210000000_AddWebGithubSettings";
        const string discord = "20261217000000_AddWebDiscordSettings";
        string connection = Environment.GetEnvironmentVariable("HUTAO_EXPORT_TEST_MYSQL")!;
        MySqlConnector.MySqlConnectionStringBuilder connectionBuilder = new(connection)
        {
            Database = "hutao_export_test_" + Guid.NewGuid().ToString("N")[..16],
        };
        DbContextOptions<AppDbContext> options = new DbContextOptionsBuilder<AppDbContext>()
            .UseMySql(connectionBuilder.ConnectionString, new MySqlServerVersion(new Version(8, 4, 0)))
            .Options;
        using AppDbContext context = new(options);
        try
        {
            await context.Database.MigrateAsync(discord);

            // The table was created, but neither its initial row nor the history entry was committed.
            await context.WebDiscordSettings.ExecuteDeleteAsync();
            await context.Database.ExecuteSqlAsync($"DELETE FROM __EFMigrationsHistory WHERE MigrationId = {discord}");
            await context.Database.MigrateAsync(discord);
            var initial = await context.WebDiscordSettings.AsNoTracking().SingleAsync();
            Assert.Equal(1, initial.Id);
            Assert.Null(initial.Enabled);
            Assert.Equal(Guid.Empty, initial.Revision);

            // Replaying a missing history entry must preserve an existing policy.
            Guid revision = Guid.NewGuid();
            await context.WebDiscordSettings.Where(row => row.Id == 1)
                .ExecuteUpdateAsync(set => set.SetProperty(row => row.Enabled, true).SetProperty(row => row.Revision, revision));
            await context.Database.ExecuteSqlAsync($"DELETE FROM __EFMigrationsHistory WHERE MigrationId = {discord}");
            await context.Database.MigrateAsync(discord);
            var saved = await context.WebDiscordSettings.AsNoTracking().SingleAsync();
            Assert.True(saved.Enabled);
            Assert.Equal(revision, saved.Revision);

            // MySQL committed DROP TABLE before the migration history could be updated.
            await context.Database.ExecuteSqlRawAsync("DROP TABLE web_discord_settings");
            await context.Database.MigrateAsync(previous);
            Assert.DoesNotContain(discord, await context.Database.GetAppliedMigrationsAsync());
            await context.Database.MigrateAsync(discord);
            Assert.Null((await context.WebDiscordSettings.AsNoTracking().SingleAsync()).Enabled);
        }
        finally
        {
            await context.Database.EnsureDeletedAsync();
        }
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_MYSQL")]
    public async Task RealMySqlQueriesPreserveOwnershipTimezoneAndCompleteRecords()
    {
        using ExportTestEnvironment environment = new(mysql: true);
        await GachaWebExportTests.AssertExportAsync(environment);
        Assert.Equal(403, (await Assert.ThrowsAsync<WebExportException>(() => environment.Service.ExportAsync(environment.Identity, ["100000001", "100000003"], default))).StatusCode);
        WebGachaRecordPage page = Assert.IsType<WebGachaRecordPage>(await environment.Service.GetRecordsAsync(environment.Identity, "100000001", 9007199254740995L, default));
        var record = Assert.Single(page.Items);
        Assert.Equal("9007199254740993", record.Id);
        Assert.Equal(400, record.GachaType);
        Assert.Equal(new DateTimeOffset(2025, 1, 1, 0, 30, 0, TimeSpan.Zero), record.Time);
        Assert.Null(page.NextBeforeId);
        Assert.Null(await environment.Service.GetRecordsAsync(environment.Identity, "100000003", 9007199254740995L, default));
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_MYSQL", "HUTAO_EXPORT_TEST_REDIS")]
    public async Task RealRedisAndMySqlCompleteEmailToDownloadFlow()
    {
        using ExportTestEnvironment environment = new(mysql: true);
        string email = $"{Guid.NewGuid():N}@example.com";
        await environment.Context.Users.Where(user => user.Id == 1).ExecuteUpdateAsync(update => update
            .SetProperty(user => user.UserName, email)
            .SetProperty(user => user.NormalizedUserName, email.ToUpperInvariant()));
        using RedisExportVerificationStore store = new(new AppOptions { RedisAddress = Environment.GetEnvironmentVariable("HUTAO_EXPORT_TEST_REDIS")! });
        GachaWebExportService service = new(environment.Context, new UpperInvariantLookupNormalizer(), store, environment.Mailer, new(new HttpClient(environment.Handler), environment.Settings), environment.Options);
        string requestId = await service.SendCodeAsync(email, "synthetic-turnstile-token", ExportSecurity.CreateToken(), default);
        string token = await service.VerifyCodeAsync(requestId, environment.Mailer.Code!, ExportSecurity.CreateToken(), default);
        var identity = await service.AuthorizeAsync(token, default);
        Assert.Equal(2, (await service.GetEntriesAsync(identity, default)).Count);
        var export = await service.ExportAsync(identity, ["100000001", "100000002"], default);
        Assert.Equal(3, export.Entries.Sum(entry => entry.Items.Count));
        await service.LogoutAsync(token);
        Assert.Equal(401, (await Assert.ThrowsAsync<WebExportException>(() => service.AuthorizeAsync(token, default))).StatusCode);
    }
}
