// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Snap.Hutao.Server.Controller;
using Snap.Hutao.Server.Model.AbyssBackup;
using Snap.Hutao.Server.Model.Entity.AbyssBackup;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Model.Passport;
using Snap.Hutao.Server.Model.Response;
using Snap.Hutao.Server.Service.AbyssBackup;
using Snap.Hutao.Server.Service.Authorization;
using Snap.Hutao.Server.Service.WebPortal;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Snap.Hutao.Server.Tests;

public sealed partial class WebPortalHttpTests
{
    [Fact]
    public async Task PassportCancellationRejectsStaleIdentity()
    {
        using ExportTestEnvironment environment = new();
        await using WebApplication app = await CreateServerAsync(environment);
        using IServiceScope scope = app.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<HutaoUser>>();
        HutaoUser stale = (await users.FindByNameAsync(Owner))!;
        await ChangeDeveloperStatusAsync(app, stale);

        var passports = scope.ServiceProvider.GetRequiredService<PassportService>();
        PassportResult result = await passports.CancelAsync(new Passport { UserName = Owner, Password = Password });
        Assert.True(await environment.Context.Users.AnyAsync(u => u.Id == stale.Id && u.IsLicensedDeveloper));
        Assert.False(result.Success);
        Assert.Equal(ServerKeys.ServerPassportServiceUnregisterFailed, result.LocalizationKey);
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_MYSQL", "HUTAO_EXPORT_TEST_REDIS")]
    public async Task PassportCancellationReportsConcurrentUpdateAndOnlyClearsBackupsOnSuccess()
    {
        using ExportTestEnvironment environment = new(mysql: true);
        using RSA rsa = RSA.Create(2048);
        environment.Options.RSAPrivateKey = rsa.ExportRSAPrivateKeyPem();
        environment.Options.RedisAddress = Environment.GetEnvironmentVariable("HUTAO_EXPORT_TEST_REDIS")!;
        var race = new UpdateBeforePassportDelete();
        await using WebApplication app = await CreateServerAsync(environment, interceptor: race);
        using HttpClient client = app.GetTestClient();
        using IServiceScope scope = app.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<HutaoUser>>();
        var codes = scope.ServiceProvider.GetRequiredService<PassportVerificationService>();
        var db = environment.Context;
        AbyssBackupService backups = new(db);
        const string Uid = "100000001";
        foreach (string path in new[] { "/Passport/Cancel", "/Passport/v2/Cancel" })
        {
            HutaoUser owner = new() { UserName = $"cancel-{Guid.NewGuid():N}@example.com", GachaLogExpireAt = DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeSeconds() };
            Assert.True((await users.CreateAsync(owner, Password)).Succeeded);
            var item = AbyssBackupTests.Spiral(7);
            var upload = await backups.UploadAsync(owner.Id, new() { Uid = Uid, Items = [item, AbyssBackupTests.Spiral(8)] }, default);
            await backups.DeleteAsync(owner.Id, new()
            {
                Uid = Uid, Scope = AbyssDeleteScope.Schedule, Kind = item.Kind, ScheduleId = 8, ExpectedRevision = upload.Items[1].Revision!.Value,
            }, default);
            db.ChangeTracker.Clear();
            string email = owner.NormalizedUserName!;
            try
            {
                race.BeforeDelete = user => ChangeDeveloperStatusAsync(app, user);
                JsonElement failed = await CancelAsync(path, owner.UserName!, email);
                Assert.True(await db.Users.AnyAsync(u => u.Id == owner.Id && u.IsLicensedDeveloper));
                Assert.Single(await backups.RetrieveAsync(owner.Id, new() { Uid = Uid, Items = [item] }, default));
                Assert.NotNull((await backups.EntriesAsync(owner.Id, default)).CreateRevision);
                Assert.Equal((int)ReturnCode.CancelFail, failed.GetProperty("retcode").GetInt32());
                Assert.Equal(ServerKeys.ServerPassportServiceUnregisterFailed, failed.GetProperty("l10nKey").GetString());
                Assert.Contains("重新获取验证码", failed.GetProperty("message").GetString());

                JsonElement retry = await CancelAsync(path, owner.UserName!, email);
                Assert.Equal((int)ReturnCode.Success, retry.GetProperty("retcode").GetInt32());
                Assert.False(await db.Users.AnyAsync(u => u.Id == owner.Id));
                AbyssEntries entries = await backups.EntriesAsync(owner.Id, default);
                Assert.Empty(entries.Archives);
                Assert.Null(entries.CreateRevision);
                Assert.False(await db.Set<AbyssRecord>().AnyAsync());
                Assert.False(await db.Set<BattleAvatar>().AnyAsync());
            }
            finally
            {
                codes.RemoveVerifyCode(email, PassportVerificationService.CancelRegistration);
            }
        }

        async Task<JsonElement> CancelAsync(string path, string userName, string email)
        {
            string code = codes.GenerateVerifyCode(email, PassportVerificationService.CancelRegistration);
            using HttpResponseMessage response = await client.PostAsJsonAsync(path, new PassportRequest
            {
                UserName = Encrypt(userName),
                Password = Encrypt(Password),
                VerifyCode = Encrypt(code),
                NewUserName = string.Empty,
                NewVerifyCode = string.Empty,
            });
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<JsonElement>();
        }

        string Encrypt(string value)
        {
            return Convert.ToBase64String(rsa.Encrypt(Encoding.UTF8.GetBytes(value), RSAEncryptionPadding.OaepSHA1));
        }
    }

    private static async Task ChangeDeveloperStatusAsync(WebApplication app, HutaoUser user)
    {
        using IServiceScope writer = app.Services.CreateScope();
        var accounts = writer.ServiceProvider.GetRequiredService<AccountManagementService>();
        Assert.Equal(AccountManagementResult.Success, await accounts.SetDeveloperAsync(2, user.Id, new()
        {
            Enabled = true, Revision = user.ConcurrencyStamp!, Reason = "Concurrent account update",
        }, default));
    }

    private sealed class UpdateBeforePassportDelete : SaveChangesInterceptor
    {
        public Func<HutaoUser, Task>? BeforeDelete { get; set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (BeforeDelete is { } update && eventData.Context!.ChangeTracker.Entries<HutaoUser>()
                .SingleOrDefault(entry => entry.State == EntityState.Deleted) is { } deleted)
            {
                BeforeDelete = null;
                await update(deleted.Entity);
            }

            return result;
        }
    }
}
