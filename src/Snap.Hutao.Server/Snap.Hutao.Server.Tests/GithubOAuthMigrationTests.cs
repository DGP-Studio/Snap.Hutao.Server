// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;
using Snap.Hutao.Server.Controller;
using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Model.Passport;
using Snap.Hutao.Server.Option;
using Snap.Hutao.Server.Service.Authorization;
using Snap.Hutao.Server.Service.OAuth;
using System.Data.Common;
using System.Security.Claims;
using Xunit;

namespace Snap.Hutao.Server.Tests;

public sealed class GithubOAuthMigrationTests
{
    [ExportIntegrationFact("HUTAO_EXPORT_TEST_MYSQL")]
    public async Task MigrationPreservesBindingsAndCanResumeAfterMySqlCommitsDdl()
    {
        const string PreviousMigration = "20261206045204_ConfigureClientUserAgentEndpoints";
        const string ProviderIdentityMigration = "20261206055600_EnsureUniqueOAuthProviderIdentity";
        const string PassportBindingMigration = "20261206061000_EnsureSingleOAuthBindingPerPassport";
        DbContextOptions<AppDbContext> options = CreateMySqlOptions();
        using AppDbContext db = new(options);
        try
        {
            await db.Database.MigrateAsync(PreviousMigration);
            db.Users.AddRange(
                new() { Id = 1, UserName = "owner@example.com", NormalizedUserName = "OWNER@EXAMPLE.COM" },
                new() { Id = 2, UserName = "other@example.com", NormalizedUserName = "OTHER@EXAMPLE.COM" });
            db.OAuthBindIdentities.AddRange(Binding("Node-A", 1), Binding("Node-A", 2), Binding("node-a", 2), Binding("Node-B", 1));
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            await Assert.ThrowsAsync<MySqlException>(() => db.Database.MigrateAsync());
            Assert.Equal(4, await db.OAuthBindIdentities.CountAsync());
            Assert.DoesNotContain(ProviderIdentityMigration, await db.Database.GetAppliedMigrationsAsync());

            long repeatedId = await db.OAuthBindIdentities.OrderBy(binding => binding.Id).Select(binding => binding.Id).Skip(1).FirstAsync();
            await db.OAuthBindIdentities.Where(binding => binding.Id == repeatedId).ExecuteDeleteAsync();
            await db.Database.MigrateAsync(ProviderIdentityMigration);
            Assert.Equal(3, await db.OAuthBindIdentities.CountAsync());
            Assert.Single(await db.OAuthBindIdentities.Where(binding => binding.ProviderId == "Node-A").ToArrayAsync());

            await Assert.ThrowsAsync<MySqlException>(() => db.Database.MigrateAsync());
            Assert.Equal(3, await db.OAuthBindIdentities.CountAsync());
            Assert.DoesNotContain(PassportBindingMigration, await db.Database.GetAppliedMigrationsAsync());

            await db.OAuthBindIdentities.Where(binding => binding.ProviderId == "Node-B").ExecuteDeleteAsync();
            await db.Database.MigrateAsync();
            Assert.Equal(2, await db.OAuthBindIdentities.CountAsync());

            db.OAuthBindIdentities.Add(Binding("Node-C", 1));
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            db.ChangeTracker.Clear();

            await db.Database.ExecuteSqlAsync($"DELETE FROM __EFMigrationsHistory WHERE MigrationId = {PassportBindingMigration}");
            await db.Database.MigrateAsync();
            Assert.Contains(PassportBindingMigration, await db.Database.GetAppliedMigrationsAsync());

            await db.Database.MigrateAsync(ProviderIdentityMigration);
            db.OAuthBindIdentities.Add(Binding("Node-C", 1));
            await db.SaveChangesAsync();
            await db.OAuthBindIdentities.Where(binding => binding.ProviderId == "Node-C").ExecuteDeleteAsync();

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

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_MYSQL")]
    public async Task MysqlRecoveryPreservesBindingAndRotatesOnlyNewRefreshToken()
    {
        var registrations = new ServiceCollection();
        registrations.AddLogging();
        registrations.AddSingleton(CreateMySqlOptions());
        registrations.AddScoped<AppDbContext>();
        registrations.AddIdentityCore<HutaoUser>().AddEntityFrameworkStores<AppDbContext>();
        registrations.AddSingleton(new AppOptions { JwtRaw = new string('T', 64) });
        registrations.AddScoped<PassportService>();
        using ServiceProvider provider = registrations.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        try
        {
            await db.Database.MigrateAsync();
            UserManager<HutaoUser> users = scope.ServiceProvider.GetRequiredService<UserManager<HutaoUser>>();
            HutaoUser user = new() { UserName = "owner@example.com" };
            Assert.True((await users.CreateAsync(user)).Succeeded);
            db.OAuthBindIdentities.Add(Binding("node-a", user.Id));
            await db.SaveChangesAsync();

            var http = new DefaultHttpContext
            {
                User = new(new ClaimsIdentity([new(PassportClaimTypes.UserId, user.Id.ToString(System.Globalization.CultureInfo.InvariantCulture))], "test")),
            };
            OAuthController oauth = new(scope.ServiceProvider) { ControllerContext = new() { HttpContext = http } };
            Assert.IsType<ConflictObjectResult>(await oauth.UnbindAsync(OAuthProviderKind.Github));

            PassportService passports = scope.ServiceProvider.GetRequiredService<PassportService>();
            var oldDevice = new DeviceInfo("old-device", "Hutao", "Windows");
            var oldToken = await passports.CreateTokenResponseAsync(user, oldDevice);
            var result = await passports.ResetPasswordAsync(new Passport
            {
                UserName = user.UserName!,
                Password = "NewPass!123",
            }, new("current-device", "Hutao", "Windows"));
            Assert.True(result.Success);
            Assert.Equal(user.Id, (await db.OAuthBindIdentities.AsNoTracking().SingleAsync()).UserId);
            Assert.Null(await passports.RefreshTokenAsync(oldToken.RefreshToken));
            Assert.NotNull(await passports.RefreshTokenAsync(result.Token.RefreshToken));
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_MYSQL")]
    public async Task MysqlPasswordLoginWaitingForAccountLockMustCheckRecoveredPassword()
    {
        DbContextOptions<AppDbContext> options = CreateMySqlOptions();
        var gate = new AccountLockGate();
        var registrations = new ServiceCollection();
        registrations.AddLogging();
        registrations.AddScoped<AppDbContext>(_ => new(new DbContextOptionsBuilder<AppDbContext>(options).AddInterceptors(gate).Options));
        registrations.AddIdentityCore<HutaoUser>().AddEntityFrameworkStores<AppDbContext>();
        registrations.AddSingleton(new AppOptions { JwtRaw = new string('T', 64) });
        registrations.AddScoped<PassportService>();
        using ServiceProvider provider = registrations.BuildServiceProvider();
        using IServiceScope recoveryScope = provider.CreateScope();
        using IServiceScope loginScope = provider.CreateScope();
        AppDbContext db = recoveryScope.ServiceProvider.GetRequiredService<AppDbContext>();
        try
        {
            await db.Database.MigrateAsync();
            UserManager<HutaoUser> users = recoveryScope.ServiceProvider.GetRequiredService<UserManager<HutaoUser>>();
            const string Email = "owner@example.com";
            Assert.True((await users.CreateAsync(new() { UserName = Email }, "OldPass!123")).Succeeded);

            PassportService login = loginScope.ServiceProvider.GetRequiredService<PassportService>();
            PassportService recovery = recoveryScope.ServiceProvider.GetRequiredService<PassportService>();
            var device = new DeviceInfo("password-device", "Hutao", "Windows");
            gate.Arm();
            var pending = login.LoginAsync(new Passport { UserName = Email, Password = "OldPass!123" }, device);
            PassportResult recovered;
            try
            {
                await gate.WaitUntilBlockedAsync();
                recovered = await recovery.ResetPasswordAsync(new Passport { UserName = Email, Password = "NewPass!123" },
                    new("recovery-device", "Hutao", "Windows"));
            }
            finally
            {
                gate.Release();
                await pending;
            }

            Assert.True(recovered.Success);
            Assert.False((await pending).Success);
            Assert.Equal(recovered.Token.RefreshToken, await db.RefreshTokens.Select(token => token.Token).SingleAsync());
            Assert.True((await login.LoginAsync(new Passport { UserName = Email, Password = "NewPass!123" }, device)).Success);
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_REDIS")]
    public async Task RegistrationCodeCanBeConsumedByOnlyOneRegistrationPath()
    {
        using PassportVerificationService verification = new(
            new AppOptions { RedisAddress = Environment.GetEnvironmentVariable("HUTAO_EXPORT_TEST_REDIS")! },
            NullLogger<PassportVerificationService>.Instance);
        string email = $"TEST-{Guid.NewGuid():N}@EXAMPLE.COM";
        string code = verification.GenerateVerifyCode(email, PassportVerificationService.Registration);
        Assert.False(await verification.TryConsumeRegistrationCodeAsync(email, code + "Z"));

        bool[] consumed = await Task.WhenAll(
            Task.Run(() => verification.TryValidateVerifyCode(email, PassportVerificationService.Registration, code)),
            verification.TryConsumeRegistrationCodeAsync(email, code.ToLowerInvariant()));
        Assert.Single(consumed, result => result);
        Assert.False(await verification.TryConsumeRegistrationCodeAsync(email, code));
    }

    private static DbContextOptions<AppDbContext> CreateMySqlOptions()
    {
        string isolatedServer = Environment.GetEnvironmentVariable("HUTAO_EXPORT_TEST_MYSQL")
            ?? throw new InvalidOperationException("Set HUTAO_EXPORT_TEST_MYSQL to an isolated test server.");
        MySqlConnectionStringBuilder connection = new(isolatedServer)
        {
            Database = "hutao_oauth_" + Guid.NewGuid().ToString("N"),
        };

        return new DbContextOptionsBuilder<AppDbContext>()
            .UseMySql(connection.ConnectionString, new MySqlServerVersion(new Version(8, 4, 0)))
            .Options;
    }

    private static OAuthBindIdentity Binding(string providerId, int userId)
    {
        return new()
        {
            UserId = userId,
            ProviderId = providerId,
            DisplayName = "test-user",
            RefreshToken = string.Empty,
        };
    }
    private sealed class AccountLockGate : DbCommandInterceptor
    {
        private readonly TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource resume = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int armed;

        public void Arm()
        {
            Volatile.Write(ref armed, 1);
        }

        public Task WaitUntilBlockedAsync()
        {
            return reached.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }

        public void Release()
        {
            resume.TrySetResult();
        }

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.StartsWith("UPDATE `AspNetUsers`", StringComparison.Ordinal) &&
                Interlocked.Exchange(ref armed, 0) == 1)
            {
                reached.TrySetResult();
                await resume.Task.WaitAsync(cancellationToken);
            }

            return result;
        }
    }

}
