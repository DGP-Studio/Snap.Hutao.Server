// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.EntityFrameworkCore;
using MySqlConnector;
using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.DesktopAuth;
using Snap.Hutao.Server.Model.Entity;
using Snap.Hutao.Server.Model.Entity.Passport;
using Xunit;

namespace Snap.Hutao.Server.Tests;

public sealed class DeveloperPlatformMigrationTests
{
    [ExportIntegrationFact("HUTAO_EXPORT_TEST_MYSQL")]
    public async Task MigrationPreservesLegacyApplicationsAndResumesAfterCommittedDdl()
    {
        const string previous = "20261207172740_AddDesktopGachaBackups";
        const string latest = "20261207190149_AddDeveloperPlatform";
        string isolatedServer = Environment.GetEnvironmentVariable("HUTAO_EXPORT_TEST_MYSQL")
            ?? throw new InvalidOperationException("Set HUTAO_EXPORT_TEST_MYSQL to an isolated test server.");
        MySqlConnectionStringBuilder connection = new(isolatedServer)
        {
            Database = "hutao_devplatform_" + Guid.NewGuid().ToString("N")[..20],
        };
        DbContextOptions<AppDbContext> options = new DbContextOptionsBuilder<AppDbContext>()
            .UseMySql(connection.ConnectionString, new MySqlServerVersion(new Version(8, 4, 0))).Options;
        using AppDbContext database = new(options);
        try
        {
            await database.Database.MigrateAsync(previous);
            HutaoUser owner = new() { UserName = "applicant@example.com" };
            database.Users.Add(owner);
            Guid clientId = Guid.NewGuid();
            await database.SaveChangesAsync();
            // Seed the pre-platform schema without referencing columns added by later migrations.
            await database.Database.ExecuteSqlAsync($"""
                INSERT INTO desktop_applications (Id, Name, Publisher, ProjectUrl, RedirectUri, SubjectKey, Scopes, CreatedAt, DisabledAt)
                VALUES ({clientId}, 'Fixture', 'Fixture', 'https://example.com', 'http://127.0.0.1/hutao/callback',
                  REPEAT('A', 43), 1, UTC_TIMESTAMP(), UTC_TIMESTAMP());
                """);
            await database.Database.ExecuteSqlAsync($"""
                INSERT INTO license_application_records (UserId, ProjectUrl, ApprovalCode, IsApproved, IsRevoked)
                VALUES ({owner.Id}, 'https://example.com/success', 'retired', 1, 0),
                       ({owner.Id}, 'https://example.com/revoked', 'retired', 1, 1),
                       ({owner.Id}, 'https://example.com/duplicate', 'retired', 0, 0),
                       ({owner.Id}, 'https://example.com/pending', 'retired', 0, 0);
                """);

            await database.Database.MigrateAsync(latest);
            Guid registration = Guid.NewGuid();
            Guid submission = Guid.NewGuid();
            await database.Database.ExecuteSqlAsync($"""
                INSERT INTO desktop_application_requests
                  (Id, SubmissionId, UserId, ApplicationId, Name, Publisher, ProjectUrl, RedirectUri, Scopes, Status, CreatedAt)
                VALUES ({registration}, {submission}, {owner.Id}, {clientId}, 'Fixture', 'Publisher', 'https://example.com',
                  'http://127.0.0.1/callback', 1, 1, UTC_TIMESTAMP());
                """);
            await database.Database.MigrateAsync();
            Assert.False(database.Database.HasPendingModelChanges());
            const string ownership = "20261218170300_AddDesktopOwnerRevision";
            Guid revision = await database.DesktopApplications.Select(app => app.OwnerRevision).SingleAsync();
            Assert.NotEqual(Guid.Empty, revision);
            await database.Database.ExecuteSqlAsync($"DELETE FROM __EFMigrationsHistory WHERE MigrationId = {ownership}");
            await database.Database.MigrateAsync();
            Assert.Equal(revision, await database.DesktopApplications.Select(app => app.OwnerRevision).SingleAsync());
            var original = await database.DesktopApplicationRequests.AsNoTracking().SingleAsync();
            Assert.Equal(clientId, original.ApplicationId);
            Assert.Null(original.TargetClientId);
            database.DesktopApplicationRequests.Add(new()
            {
                Id = Guid.NewGuid(), SubmissionId = Guid.NewGuid(), TargetClientId = clientId, UserId = owner.Id,
                Name = original.Name, Publisher = original.Publisher, ProjectUrl = original.ProjectUrl,
                RedirectUri = original.RedirectUri, Scopes = DesktopScope.GachaDelete, CreatedAt = DateTime.UtcNow,
            });
            await database.SaveChangesAsync();
            await database.Database.MigrateAsync(latest);
            await database.Database.MigrateAsync();
            Assert.Equal(registration, await database.DesktopApplicationRequests.Select(item => item.Id).SingleAsync());
            Assert.NotEqual(revision, await database.DesktopApplications.Select(app => app.OwnerRevision).SingleAsync());
            var licenses = await database.Licenses.AsNoTracking().OrderBy(item => item.PrimaryId).ToListAsync();
            Assert.Equal([ReviewStatus.Approved, ReviewStatus.Revoked, ReviewStatus.Revoked, ReviewStatus.Pending], licenses.Select(item => item.Status).ToArray());
            Assert.All(licenses, item =>
            {
                Assert.Null(item.ApplicantName);
                Assert.Null(item.SubmittedAt);
                Assert.False(item.ResourceCopyright);
            });
            Assert.NotNull((await database.DesktopApplications.AsNoTracking().SingleAsync(item => item.Id == clientId)).DisabledAt);

            await database.Licenses.Where(item => item.Status == ReviewStatus.Pending).ExecuteUpdateAsync(setters => setters
                .SetProperty(item => item.Status, ReviewStatus.Rejected).SetProperty(item => item.RejectionReason, "Fixture review"));
            await database.Database.ExecuteSqlAsync($"DELETE FROM __EFMigrationsHistory WHERE MigrationId = {latest}");
            await database.Database.MigrateAsync();
            Assert.Equal("Fixture review", await database.Licenses.Where(item => item.Status == ReviewStatus.Rejected).Select(item => item.RejectionReason).SingleAsync());

            await database.Database.MigrateAsync(previous);
            Assert.DoesNotContain(latest, await database.Database.GetAppliedMigrationsAsync());
            Assert.Equal(4, await database.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM license_application_records WHERE ApprovalCode = ''").SingleAsync());
            await database.Database.MigrateAsync();
            Assert.Equal(4, await database.Licenses.CountAsync());
            Assert.True(await database.DesktopApplications.AnyAsync(item => item.Id == clientId));
        }
        finally
        {
            await database.Database.EnsureDeletedAsync();
        }
    }
}
