// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.EntityFrameworkCore;
using MySqlConnector;
using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.Entity.Passport;
using Xunit;

namespace Snap.Hutao.Server.Tests;

public sealed class GithubOAuthMigrationTests
{
    [ExportIntegrationFact("HUTAO_EXPORT_TEST_MYSQL")]
    public async Task MigrationPreservesBindingsAndCanResumeAfterMySqlCommitsDdl()
    {
        const string PreviousMigration = "20261206045204_ConfigureClientUserAgentEndpoints";
        const string OAuthMigration = "20261206055600_EnsureUniqueOAuthProviderIdentity";
        string isolatedServer = Environment.GetEnvironmentVariable("HUTAO_EXPORT_TEST_MYSQL")
            ?? throw new InvalidOperationException("Set HUTAO_EXPORT_TEST_MYSQL to an isolated test server.");
        MySqlConnectionStringBuilder connection = new(isolatedServer)
        {
            Database = "hutao_oauth_" + Guid.NewGuid().ToString("N"),
        };

        DbContextOptions<AppDbContext> options = new DbContextOptionsBuilder<AppDbContext>()
            .UseMySql(connection.ConnectionString, new MySqlServerVersion(new Version(8, 4, 0)))
            .Options;
        using AppDbContext db = new(options);
        try
        {
            await db.Database.MigrateAsync(PreviousMigration);
            db.Users.Add(new() { Id = 1, UserName = "owner@example.com", NormalizedUserName = "OWNER@EXAMPLE.COM" });
            db.OAuthBindIdentities.AddRange(Binding("Node-A"), Binding("Node-A"), Binding("node-a"));
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            await Assert.ThrowsAsync<MySqlException>(() => db.Database.MigrateAsync());
            Assert.Equal(3, await db.OAuthBindIdentities.CountAsync());
            Assert.DoesNotContain(OAuthMigration, await db.Database.GetAppliedMigrationsAsync());

            long repeatedId = await db.OAuthBindIdentities.OrderBy(binding => binding.Id).Select(binding => binding.Id).Skip(1).FirstAsync();
            await db.OAuthBindIdentities.Where(binding => binding.Id == repeatedId).ExecuteDeleteAsync();
            await db.Database.MigrateAsync();
            Assert.Equal(2, await db.OAuthBindIdentities.CountAsync());
            Assert.Single(await db.OAuthBindIdentities.Where(binding => binding.ProviderId == "Node-A").ToArrayAsync());

            db.OAuthBindIdentities.Add(Binding("Node-A"));
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            db.ChangeTracker.Clear();

            await db.Database.ExecuteSqlAsync($"DELETE FROM __EFMigrationsHistory WHERE MigrationId = {OAuthMigration}");
            await db.Database.MigrateAsync();
            Assert.Contains(OAuthMigration, await db.Database.GetAppliedMigrationsAsync());

            await db.Database.MigrateAsync(PreviousMigration);
            Assert.Equal(2, await db.OAuthBindIdentities.CountAsync());
            await db.Database.MigrateAsync();
            Assert.Equal(2, await db.OAuthBindIdentities.CountAsync());
        }
        finally
        {
            // This context connects only to the isolated database created by this test.
            await db.Database.EnsureDeletedAsync();
        }
    }

    private static OAuthBindIdentity Binding(string providerId)
    {
        return new()
        {
            UserId = 1,
            ProviderId = providerId,
            DisplayName = "test-user",
            RefreshToken = string.Empty,
        };
    }
}
