// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.EntityFrameworkCore;
using MySqlConnector;
using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.DesktopAuth;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Model.Metadata;
using Xunit;

namespace Snap.Hutao.Server.Tests;

public sealed class DesktopAuthorizationMigrationTests
{
    [ExportIntegrationFact("HUTAO_EXPORT_TEST_MYSQL")]
    public async Task DesktopMigrationCanResumeAfterPartialDdlAndRollBack()
    {
        const string previous = "20261207000000_AddBenefitGrants";
        const string current = "20261207163608_AddDesktopApplicationAuthorization";
        const string backups = "20261207172740_AddDesktopGachaBackups";
        string isolatedServer = Environment.GetEnvironmentVariable("HUTAO_EXPORT_TEST_MYSQL")
            ?? throw new InvalidOperationException("Set HUTAO_EXPORT_TEST_MYSQL to an isolated test server.");
        MySqlConnectionStringBuilder connection = new(isolatedServer)
        {
            Database = "hutao_desktop_" + Guid.NewGuid().ToString("N")[..20],
        };
        DbContextOptions<AppDbContext> options = new DbContextOptionsBuilder<AppDbContext>()
            .UseMySql(connection.ConnectionString, new MySqlServerVersion(new Version(8, 4, 0))).Options;
        using AppDbContext database = new(options);
        try
        {
            await database.Database.MigrateAsync(previous);
            HutaoUser user = new() { UserName = "existing@example.com" };
            database.Users.Add(user);
            await database.SaveChangesAsync();

            await database.Database.MigrateAsync();
            Assert.False(database.Database.HasPendingModelChanges());
            Guid clientId = Guid.NewGuid();
            database.DesktopApplications.Add(new()
            {
                Id = clientId, Name = "Fixture", Publisher = "Fixture", ProjectUrl = "https://example.com",
                RedirectUri = "http://127.0.0.1/hutao/callback", SubjectKey = new string('A', 43),
                Scopes = DesktopScope.Identity, CreatedAt = DateTime.UtcNow,
            });
            database.DesktopGachaItems.Add(new()
            {
                UserId = user.Id, Uid = "100000042", Id = 1, ItemId = 10000002,
                GachaType = GachaConfigType.ActivityAvatar, QueryType = GachaConfigType.ActivityAvatar, Time = DateTimeOffset.UtcNow,
            });
            await database.SaveChangesAsync();
            await database.Database.ExecuteSqlRawAsync("DROP TABLE desktop_tokens");
            await database.Database.ExecuteSqlAsync($"DELETE FROM __EFMigrationsHistory WHERE MigrationId IN ({current}, {backups})");

            await database.Database.MigrateAsync();
            Assert.Contains(current, await database.Database.GetAppliedMigrationsAsync());
            Assert.Contains(backups, await database.Database.GetAppliedMigrationsAsync());
            Assert.True(await database.DesktopApplications.AnyAsync(app => app.Id == clientId));
            Assert.Empty(await database.DesktopTokens.ToListAsync());
            Assert.Equal(1, await database.DesktopGachaItems.CountAsync());

            await database.Database.MigrateAsync(previous);
            Assert.DoesNotContain(current, await database.Database.GetAppliedMigrationsAsync());
            Assert.True(await database.Users.AnyAsync(user => user.UserName == "existing@example.com"));
            await database.Database.MigrateAsync();
            Assert.Empty(await database.DesktopApplications.ToListAsync());
            Assert.Empty(await database.DesktopGachaItems.ToListAsync());
        }
        finally
        {
            await database.Database.EnsureDeletedAsync();
        }
    }
}
