// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Option;
using Snap.Hutao.Server.Service.GachaLog.WebExport;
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

            await context.Database.MigrateAsync();
            Assert.Empty(await context.Database.GetPendingMigrationsAsync());
            Assert.Equal(0, await context.Users.CountAsync());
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
        GachaWebExportService service = new(environment.Context, new UpperInvariantLookupNormalizer(), store, environment.Mailer, new(new HttpClient(environment.Handler), environment.Options), environment.Options);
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
