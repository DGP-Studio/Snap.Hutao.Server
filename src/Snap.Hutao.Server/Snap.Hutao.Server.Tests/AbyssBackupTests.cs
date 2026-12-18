// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Snap.Hutao.Server.Model.AbyssBackup;
using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.Entity.AbyssBackup;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Model.Response;
using Snap.Hutao.Server.Service.AbyssBackup;
using System.Data.Common;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Snap.Hutao.Server.Tests;

public sealed class AbyssBackupTests
{
    private const string Uid = "1800000001";

    [Theory]
    [InlineData(AbyssDeleteScope.Schedule)]
    [InlineData(AbyssDeleteScope.Kind)]
    [InlineData(AbyssDeleteScope.Archive)]
    public async Task ADeletedPeriodCannotBeRecreatedByRetryingTheFirstUpload(AbyssDeleteScope scope)
    {
        using ExportTestEnvironment env = new();
        await EnableAsync(env.Context);
        AbyssBackupService service = new(env.Context);
        Guid? create = null;
        for (int round = 0; round < 2; round++)
        {
            AbyssUpload original = Batch(Spiral(7)) with { CreateRevision = create };
            Assert.Equal(1, (await service.UploadAsync(1, original, default)).Created);
            env.Context.ChangeTracker.Clear();
            Assert.Equal(1, (await service.UploadAsync(1, original, default)).Unchanged);
            AbyssManifest manifest = await service.ManifestAsync(1, Uid, default);
            await service.DeleteAsync(1, new()
            {
                Uid = Uid,
                Scope = scope,
                Kind = scope == AbyssDeleteScope.Archive ? null : AbyssKind.SpiralAbyss,
                ScheduleId = scope == AbyssDeleteScope.Schedule ? 7U : null,
                ExpectedRevision = scope switch
                {
                    AbyssDeleteScope.Schedule => manifest.Items.Single().Revision,
                    AbyssDeleteScope.Kind => manifest.Archive.Kinds.Single().Revision,
                    _ => manifest.Archive.Revision,
                },
            }, default);
            env.Context.ChangeTracker.Clear();
            var retry = await service.UploadAsync(1, original, default);
            Assert.Equal(1, retry.Conflicts);
            Assert.Equal("CreateRevisionChanged", retry.Items.Single().Reason);
            var entries = await service.EntriesAsync(1, default);
            Assert.Equal(scope == AbyssDeleteScope.Archive ? 5 : 4, entries.RemainingSlots);
            Assert.Empty(entries.Archives.SelectMany(a => a.Kinds));
            Assert.NotNull(entries.CreateRevision);
            Assert.NotEqual(create, entries.CreateRevision);
            create = entries.CreateRevision;
        }

        Assert.Null((await service.EntriesAsync(2, default)).CreateRevision);
        Assert.Single(await env.Context.Set<AbyssCreateRevision>().ToListAsync());
        await env.Context.Users.Where(u => u.Id == 1).ExecuteDeleteAsync();
        Assert.False(await env.Context.Set<AbyssCreateRevision>().AnyAsync());
    }

    [Fact]
    public async Task FailedDeleteKeepsCreationBaselineAndExistingItemsUseTheirOwnRevision()
    {
        using ExportTestEnvironment env = new();
        await EnableAsync(env.Context);
        AbyssBackupService service = new(env.Context);
        var uploaded = await service.UploadAsync(1, Batch(Spiral(7), Spiral(8)), default);
        env.Context.ChangeTracker.Clear();
        var delete = new AbyssDelete
        {
            Uid = Uid, Kind = AbyssKind.SpiralAbyss, ScheduleId = 7, Scope = AbyssDeleteScope.Schedule,
            ExpectedRevision = uploaded.Items[0].Revision!.Value,
        };
        await env.Context.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER interrupt_revision BEFORE INSERT ON abyss_create_revisions
            BEGIN SELECT RAISE(ABORT, 'Simulated revision insert failure'); END;
            """);
        await Assert.ThrowsAsync<DbUpdateException>(() => service.DeleteAsync(1, delete, default));
        env.Context.ChangeTracker.Clear();
        Assert.Null((await service.EntriesAsync(1, default)).CreateRevision);
        Assert.Equal(2, (await service.ManifestAsync(1, Uid, default)).Items.Count);
        await env.Context.Database.ExecuteSqlRawAsync("DROP TRIGGER interrupt_revision");
        await service.DeleteAsync(1, delete, default);
        var mixed = await service.UploadAsync(1, Batch(Spiral(7), Spiral(8, 2) with { ExpectedRevision = uploaded.Items[1].Revision }), default);
        Assert.Equal(1, mixed.Conflicts);
        Assert.Equal(1, mixed.Updated);
        Assert.Equal(8U, (await service.ManifestAsync(1, Uid, default)).Items.Single().ScheduleId);
    }

    [Fact]
    public async Task UnknownArraysCanContainNullsButTypedListsCannot()
    {
        using ExportTestEnvironment env = new();
        await EnableAsync(env.Context);
        AbyssBackupService service = new(env.Context);
        AbyssUploadItem item = Spiral(7);
        JsonObject payload = JsonNode.Parse(item.Payload.GetRawText())!.AsObject();
        payload["future"] = JsonNode.Parse("""[null,{"values":[0,null]}]""");
        payload["floors"]![0]!["future_detail"] = JsonNode.Parse("""{"links":[null]}""");
        await service.UploadAsync(1, Batch(item with { Payload = JsonSerializer.SerializeToElement(payload) }), default);
        env.Context.ChangeTracker.Clear();
        var stored = (await service.RetrieveAsync(1, new() { Uid = Uid, Items = [item] }, default)).Single().Payload;
        Assert.Equal(JsonValueKind.Null, stored.GetProperty("future")[0].ValueKind);
        Assert.Equal(JsonValueKind.Null, stored.GetProperty("future")[1].GetProperty("values")[1].ValueKind);
        Assert.Equal(JsonValueKind.Null, stored.GetProperty("floors")[0].GetProperty("future_detail").GetProperty("links")[0].ValueKind);
        payload["floors"]![0]!["ley_line_disorder"] = JsonNode.Parse("[null]");
        await FailsAsync(ReturnCode.InvalidAbyssBackup, service.UploadAsync(1, Batch(item with { Payload = JsonSerializer.SerializeToElement(payload) }), default));
        payload["floors"] = JsonNode.Parse("[null]");
        await FailsAsync(ReturnCode.InvalidAbyssBackup, service.UploadAsync(1, Batch(item with { Payload = JsonSerializer.SerializeToElement(payload) }), default));
    }

    [Fact]
    public async Task MalformedUnicodeIsAValidationError()
    {
        using ExportTestEnvironment env = new();
        await EnableAsync(env.Context);
        AbyssBackupService service = new(env.Context);
        AbyssUploadItem item = Spiral(7);
        string invalid = item.Payload.GetRawText().Replace("\"next\"", "\"\\uD800\"");
        await FailsAsync(ReturnCode.InvalidAbyssBackup, service.UploadAsync(1, Batch(item with { Payload = JsonSerializer.Deserialize<JsonElement>(invalid) }), default));
        Assert.Empty((await service.EntriesAsync(1, default)).Archives);
    }

    [Fact]
    public async Task NoBestStillKeepsTheHardChallengeAttempt()
    {
        using ExportTestEnvironment env = new();
        await EnableAsync(env.Context);
        AbyssBackupService service = new(env.Context);
        JsonElement payload = JsonSerializer.Deserialize<JsonElement>("""
            {
              "schedule":{"schedule_id":7,"start_time":1,"end_time":2,"start_date_time":{},"end_date_time":{},"name":"test","is_valid":true},
              "single":{"has_data":true,"challenge":[{"name":"attempt","second":10,"teams":[],"best_avatar":[],
                "monster":{"monster_id":1,"level":90,"name":"test","icon":"","desc":[],"tags":[]}}]},
              "mp":{"has_data":false,"challenge":[]},"blings":[]
            }
            """);
#if HUTAO_CLIENT_SOURCE
        var options = Snap.Hutao.Core.Text.Json.JsonOptions.Default;
        var model = payload.Deserialize<Web.Hoyolab.Takumi.GameRecord.HardChallenge.HardChallengeData>(options)!;
        Assert.True(model.SinglePlayer.HasData);
        Assert.Null(model.SinglePlayer.Best);
        payload = JsonSerializer.SerializeToElement(model, options);
#endif
        AbyssUploadItem item = new() { Kind = AbyssKind.HardChallenge, ScheduleId = 7, Payload = payload };
        Assert.Equal(2, (await service.UploadAsync(1, Batch(item, Spiral(7)), default)).Created);
        env.Context.ChangeTracker.Clear();
        var restored = (await service.RetrieveAsync(1, new() { Uid = Uid, Items = [item] }, default)).Single().Payload;
        Assert.False(restored.GetProperty("single").TryGetProperty("best", out _));
        Assert.Equal(10, restored.GetProperty("single").GetProperty("challenge")[0].GetProperty("second").GetInt32());
#if HUTAO_CLIENT_SOURCE
        Assert.Null(restored.Deserialize<Web.Hoyolab.Takumi.GameRecord.HardChallenge.HardChallengeData>(options)!.SinglePlayer.Best);
#endif
    }

    [Theory]
    [InlineData("detail")]
    [InlineData("fight_statisic")]
    public void TheaterShapeMustRemainReadableByTheClient(string field)
    {
        JsonObject payload = JsonNode.Parse(TheaterJson())!.AsObject();
        payload["has_detail_data"] = false;
        AbyssUploadItem item = new() { Kind = AbyssKind.RoleCombat, ScheduleId = 7, Payload = JsonSerializer.SerializeToElement(payload) };
        Assert.False(AbyssPayload.Restore(AbyssPayload.Parse(item)).GetProperty("has_detail_data").GetBoolean());
        JsonObject parent = field == "detail" ? payload : payload["detail"]!.AsObject();
        parent[field] = null;
#if HUTAO_CLIENT_SOURCE
        var options = Snap.Hutao.Core.Text.Json.JsonOptions.Default;
        var model = payload.Deserialize<Web.Hoyolab.Takumi.GameRecord.RoleCombat.RoleCombatData>(options)!;
        var persisted = JsonSerializer.SerializeToElement(model, options);
        Assert.Throws<JsonException>(() => persisted.Deserialize<Web.Hoyolab.Takumi.GameRecord.RoleCombat.RoleCombatData>(options));
#endif
        Assert.Throws<JsonException>(() => AbyssPayload.Parse(item with { Payload = JsonSerializer.SerializeToElement(payload) }));
        parent.Remove(field);
        Assert.Throws<JsonException>(() => AbyssPayload.Parse(item with { Payload = JsonSerializer.SerializeToElement(payload) }));
    }

    [Fact]
    public async Task AllModesUseDirectMembersAndKeepPrivateHistory()
    {
        using ExportTestEnvironment env = new();
        await VerifyHistoryAsync(env.Context);
    }

    [Fact]
    public async Task ConditionalWritesPreserveConflictsAndProtectBulkDeletion()
    {
        using ExportTestEnvironment env = new();
        AppDbContext db = env.Context;
        await EnableAsync(db);
        AbyssBackupService service = new(db);
        AbyssUploadItem first = Spiral(1);
        AbyssUploadItem second = Spiral(2);
        AbyssUploadItem third = Spiral(3);
        AbyssUploadResponse added = await service.UploadAsync(1, Batch(first, second), default);
        Assert.Equal(2, added.Created);
        Guid rev = added.Items[0].Revision!.Value;
        db.ChangeTracker.Clear();
        AbyssManifest original = await service.ManifestAsync(1, Uid, default);
        AbyssUploadItem empty = Spiral(1, 0) with { ExpectedRevision = rev };
        AbyssUploadResponse mixed = await service.UploadAsync(1, Batch(empty, second, third), default);
        Assert.Equal("EmptySpiral", mixed.Items[0].Reason);
        Assert.Equal(1, mixed.Conflicts);
        Assert.Equal(1, mixed.Unchanged);
        Assert.Equal(1, mixed.Created);
        Assert.Equal(added.Items[1].Revision, mixed.Items[1].Revision);
        db.ChangeTracker.Clear();

        AbyssDelete deleteKind = new() { Uid = Uid, Scope = AbyssDeleteScope.Kind, Kind = first.Kind, ExpectedRevision = original.Archive.Kinds.Single().Revision };
        await FailsAsync(ReturnCode.AbyssBackupConflict, service.DeleteAsync(1, deleteKind, default));
        AbyssUploadResponse updated = await service.UploadAsync(1, Batch(empty with { ConfirmOverwrite = true }), default);
        Assert.Equal(1, updated.Updated);
        Assert.NotEqual(rev, updated.Items[0].Revision);
        db.ChangeTracker.Clear();
        Assert.Equal(1, (await service.UploadAsync(1, Batch(first with { ExpectedRevision = rev, ConfirmOverwrite = true }), default)).Conflicts);

        AbyssDelete single = deleteKind with { Scope = AbyssDeleteScope.Schedule, ScheduleId = 1, ExpectedRevision = rev };
        await FailsAsync(ReturnCode.AbyssBackupConflict, service.DeleteAsync(1, single, default));
        Assert.Equal(1, await service.DeleteAsync(1, single with { ExpectedRevision = updated.Items[0].Revision!.Value }, default));
        Assert.Equal("Deleted", (await service.UploadAsync(1, Batch(empty), default)).Items.Single().Reason);
        AbyssManifest current = await service.ManifestAsync(1, Uid, default);
        Assert.Equal(2, await service.DeleteAsync(1, deleteKind with { ExpectedRevision = current.Archive.Kinds.Single().Revision }, default));
        Assert.Equal(4, (await service.EntriesAsync(1, default)).RemainingSlots);
        AbyssDelete archive = new() { Uid = Uid, Scope = AbyssDeleteScope.Archive, ExpectedRevision = current.Archive.Revision };
        await FailsAsync(ReturnCode.AbyssBackupConflict, service.DeleteAsync(1, archive, default));
        Guid latest = (await service.ManifestAsync(1, Uid, default)).Archive.Revision;
        await service.DeleteAsync(1, archive with { ExpectedRevision = latest }, default);
        Assert.Equal(5, (await service.EntriesAsync(1, default)).RemainingSlots);
        Assert.Empty(await db.Set<AbyssRecord>().ToListAsync());
        Assert.Empty(await db.Set<AbyssExtension>().ToListAsync());
    }

    [Fact]
    public async Task TwentyPeriodsUseTheSameNumberOfReadsAsOne()
    {
        using ExportTestEnvironment env = new();
        await EnableAsync(env.Context);
        AbyssUploadItem[] items = Enumerable.Range(1, 20).Select(i => Spiral((uint)i)).ToArray();
        await new AbyssBackupService(env.Context).UploadAsync(1, Batch(items), default);
        var counter = new ReadCounter();
        using AppDbContext readDb = new(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(env.Context.Database.GetDbConnection()).AddInterceptors(counter).Options);
        AbyssBackupService service = new(readDb);
        _ = await service.RetrieveAsync(1, new() { Uid = Uid, Items = [items[0]] }, default);
        int onePeriod = counter.Reads;
        Assert.True(onePeriod > 0);
        List<AbyssRetrievedItem> restored = await service.RetrieveAsync(1, new() { Uid = Uid, Items = [.. items.Reverse()] }, default);
        Assert.Equal(onePeriod, counter.Reads - onePeriod);
        Assert.Equal(items.Reverse().Select(i => i.ScheduleId), restored.Select(i => i.ScheduleId));
    }

    [Fact]
    public async Task FailedReplacementRollsBackDataAndAllThreeRevisions()
    {
        using ExportTestEnvironment env = new();
        AppDbContext db = env.Context;
        await EnableAsync(db);
        AbyssBackupService service = new(db);
        await service.UploadAsync(1, Batch(Spiral(7)), default);
        db.ChangeTracker.Clear();
        AbyssManifest before = await service.ManifestAsync(1, Uid, default);
        Guid revision = before.Items.Single().Revision;
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER interrupt_backup BEFORE INSERT ON abyss_battle_avatars
            BEGIN SELECT RAISE(ABORT, 'Simulated member insert failure'); END;
            """);
        await Assert.ThrowsAsync<DbUpdateException>(() => service.UploadAsync(1,
            Batch(Spiral(7, 3) with { ExpectedRevision = revision }, Spiral(8)), default));
        db.ChangeTracker.Clear();
        AbyssManifest after = await service.ManifestAsync(1, Uid, default);
        Assert.Equal(before.Archive.Revision, after.Archive.Revision);
        Assert.Equal(before.Archive.Kinds.Single(), after.Archive.Kinds.Single());
        Assert.Equal(before.Items.Single(), after.Items.Single());
        var restored = await service.RetrieveAsync(1, new() { Uid = Uid, Items = [Spiral(7)] }, default);
        Assert.Equal(1, restored.Single().Payload.GetProperty("total_star").GetInt32());
    }

    [Fact]
    public async Task OnlyChangedKindsInvalidateDeleteAndRetriesKeepAllRevisions()
    {
        using ExportTestEnvironment env = new();
        AppDbContext db = env.Context;
        await EnableAsync(db);
        AbyssBackupService service = new(db);
        AbyssUploadItem theater = new()
        {
            Kind = AbyssKind.RoleCombat, ScheduleId = 7, Payload = JsonSerializer.Deserialize<JsonElement>(TheaterJson()),
        };
        await service.UploadAsync(1, Batch(Spiral(7), theater), default);
        AbyssEntry initial = (await service.EntriesAsync(1, default)).Archives.Single();
        await service.UploadAsync(1, Batch(theater, Spiral(7)), default);
        AbyssManifest unchanged = await service.ManifestAsync(1, Uid, default);
        Assert.Equal(initial.Revision, unchanged.Archive.Revision);
        Assert.Equal(initial.Kinds, unchanged.Archive.Kinds);

        await service.UploadAsync(1, Batch(Spiral(8)), default);
        AbyssEntry changed = (await service.EntriesAsync(1, default)).Archives.Single();
        Assert.NotEqual(initial.Kinds[0].Revision, changed.Kinds[0].Revision);
        Assert.Equal(initial.Kinds[1], changed.Kinds[1]);
        Assert.Equal(2, changed.Kinds[0].Count);
        Assert.Equal(1, await service.DeleteAsync(1, new()
        {
            Uid = Uid, Scope = AbyssDeleteScope.Kind, Kind = theater.Kind, ExpectedRevision = initial.Kinds[1].Revision,
        }, default));
        Assert.Equal(changed.Kinds[0], (await service.ManifestAsync(1, Uid, default)).Archive.Kinds.Single());
        Assert.False(await db.Set<TheaterCard>().AnyAsync());
        Assert.False(await db.Set<TheaterEffect>().AnyAsync());
        Assert.Equal(2, await db.Set<BattleAvatar>().CountAsync());
    }

    [Fact]
    public async Task AliasesCannotShadowStoredFieldsAndAnInvalidUpdateDoesNotReplaceTheRecord()
    {
        using ExportTestEnvironment env = new();
        AppDbContext db = env.Context;
        await EnableAsync(db);
        AbyssBackupService service = new(db);
        AbyssUploadItem good = Spiral(7);
        await service.UploadAsync(1, Batch(good), default);
        AbyssManifest manifest = await service.ManifestAsync(1, Uid, default);
        JsonObject conflicting = JsonNode.Parse(good.Payload.GetRawText())!.AsObject();
        conflicting["SCHEDULE_ID"] = 12;
        await FailsAsync(ReturnCode.InvalidAbyssBackup, service.UploadAsync(1,
            Batch(good with { Payload = JsonSerializer.SerializeToElement(conflicting), ExpectedRevision = manifest.Items.Single().Revision }), default));

        foreach (string invalid in new[]
        {
            TheaterJson().Replace("\"2\":{\"id\":7", "\"02\":{\"id\":7"),
            TheaterJson().Replace("\"links\":{", "\"links\":{\"3\":null,"),
        })
        {
            AbyssUploadItem bad = new() { Kind = AbyssKind.RoleCombat, ScheduleId = 7, Payload = JsonSerializer.Deserialize<JsonElement>(invalid) };
            await FailsAsync(ReturnCode.InvalidAbyssBackup, service.UploadAsync(1, Batch(Spiral(8), bad), default));
        }

        Assert.Equal(manifest.Archive.Revision, (await service.ManifestAsync(1, Uid, default)).Archive.Revision);
        Assert.Equal(1, await db.Set<AbyssRecord>().CountAsync());
    }

    [Fact]
    public async Task CorruptDetailsOrFutureSchemaAreNeverReturnedAsSuccessfulRestores()
    {
        using ExportTestEnvironment env = new();
        AppDbContext db = env.Context;
        await EnableAsync(db);
        AbyssBackupService service = new(db);
        AbyssUploadItem first = Spiral(7);
        await service.UploadAsync(1, Batch(first, Spiral(8)), default);
        db.ChangeTracker.Clear();
        var manifest = await service.ManifestAsync(1, Uid, default);
        await db.Set<AbyssRecord>().Where(r => r.ScheduleId == 7).ExecuteUpdateAsync(s => s.SetProperty(r => r.SchemaVersion, 2));
        await FailsAsync(ReturnCode.AbyssBackupUnavailable, service.UploadAsync(1, Batch(Spiral(7, 2) with
        {
            ExpectedRevision = manifest.Items.Single(r => r.ScheduleId == 7).Revision,
        }), default));
        await Assert.ThrowsAsync<InvalidDataException>(() => service.RetrieveAsync(1, new() { Uid = Uid, Items = [first] }, default));
        await db.Set<BattleAvatar>().ExecuteDeleteAsync();
        await Assert.ThrowsAsync<InvalidDataException>(() => service.RetrieveAsync(1, new() { Uid = Uid, Items = [Spiral(8)] }, default));
    }

    [Fact]
    public async Task InvalidBatchesDoNotCreateOrChangeAnArchive()
    {
        using ExportTestEnvironment env = new();
        await EnableAsync(env.Context);
        AbyssBackupService service = new(env.Context);
        AbyssUploadItem good = Spiral(1);
        JsonObject tooLarge = JsonNode.Parse(good.Payload.GetRawText())!.AsObject();
        tooLarge["extra"] = new string('x', 16385);
        foreach (AbyssUpload input in new[]
        {
            Batch(), Batch(good, good), Batch(good, good with { ScheduleId = 2 }),
            Batch(good) with { Uid = "000000001" }, Batch(good) with { Uid = "2800000001" },
            Batch(good with { Kind = (AbyssKind)99 }), Batch(good with { Payload = default }),
            Batch(good with { Payload = JsonSerializer.SerializeToElement(tooLarge) }),
            Batch(good with { Payload = JsonSerializer.Deserialize<JsonElement>("""{"schedule_id":1,"floors":[null]}""") }),
            Batch(Enumerable.Range(1, 21).Select(i => Spiral((uint)i)).ToArray()),
        })
        {
            await FailsAsync(ReturnCode.InvalidAbyssBackup, service.UploadAsync(1, input, default));
        }

        Assert.Empty((await service.EntriesAsync(1, default)).Archives);
        await FailsAsync(ReturnCode.InvalidAbyssBackup, service.DeleteAsync(1, new()
        {
            Scope = AbyssDeleteScope.Archive, Uid = Uid, Kind = good.Kind, ExpectedRevision = Guid.NewGuid(),
        }, default));
        Assert.Equal(1, (await service.UploadAsync(1, Batch(good), default)).Created);
        await FailsAsync(ReturnCode.AbyssBackupMissing, service.RetrieveAsync(1, new() { Uid = Uid, Items = [good, Spiral(2)] }, default));
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_MYSQL")]
    public async Task MySqlMigrationCanResumeAndWritesRespectConcurrency()
    {
        const string Prior = "20261217000000_AddWebDiscordSettings";
        const string Backups = "20261218071407_AddAbyssBackups";
        const string Current = "20261218081824_AddAbyssCreateRevisions";
        var builder = new MySqlConnector.MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable("HUTAO_EXPORT_TEST_MYSQL")!)
        {
            Database = $"abyss_{Guid.NewGuid():N}",
        };
        var options = new DbContextOptionsBuilder<AppDbContext>().UseMySql(builder.ConnectionString, new MySqlServerVersion(new Version(8, 4, 0))).Options;
        using AppDbContext db = new(options);
        try
        {
            await db.Database.MigrateAsync(Current);
            Assert.False(db.Database.HasPendingModelChanges());
            db.Users.AddRange(new HutaoUser { Id = 1, UserName = "one@example.com" }, new HutaoUser { Id = 2, UserName = "two@example.com" });
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            await VerifyHistoryAsync(db);
            AbyssBackupService service = new(db);
            var original = Batch(Spiral(7));
            var entry = (await service.ManifestAsync(1, Uid, default)).Items.Single(i => i.Kind == AbyssKind.SpiralAbyss);
            await service.DeleteAsync(1, new()
            {
                Uid = Uid, Scope = AbyssDeleteScope.Schedule, Kind = entry.Kind, ScheduleId = entry.ScheduleId, ExpectedRevision = entry.Revision,
            }, default);
            db.ChangeTracker.Clear();
            var create = (await service.EntriesAsync(1, default)).CreateRevision;
            Assert.NotNull(create);
            await db.Database.ExecuteSqlAsync($"DELETE FROM `__EFMigrationsHistory` WHERE `MigrationId` IN ({Backups}, {Current})");
            await db.Database.MigrateAsync(Current);
            Assert.True(await db.Set<AbyssRecord>().AnyAsync());
            Assert.Equal("CreateRevisionChanged", (await service.UploadAsync(1, original, default)).Items.Single().Reason);
            Assert.Equal(1, (await service.UploadAsync(1, original with { CreateRevision = create }, default)).Created);
            db.ChangeTracker.Clear();
            await db.Database.MigrateAsync(Prior);
            await db.Database.MigrateAsync(Current);
            Assert.Empty(await db.Set<AbyssRecord>().ToListAsync());

            await EnableAsync(db);
            for (int i = 1; i <= 4; i++)
            {
                await new AbyssBackupService(db).UploadAsync(1, Batch(Spiral(1)) with { Uid = $"10000000{i}" }, default);
                db.ChangeTracker.Clear();
            }

            using AppDbContext left = new(options);
            using AppDbContext right = new(options);
            AbyssBackupService a = new(left);
            AbyssBackupService b = new(right);
            Task<AbyssUploadResponse>[] contenders =
            [
                a.UploadAsync(1, Batch(Spiral(1)) with { Uid = "100000005" }, default),
                b.UploadAsync(1, Batch(Spiral(1)) with { Uid = "100000006" }, default),
            ];
            await FailsAsync(ReturnCode.TooManyAbyssUids, Task.WhenAll(contenders));
            _ = Assert.Single(contenders, t => t.IsCompletedSuccessfully);
            Assert.Equal(5, await db.Set<AbyssArchive>().CountAsync());
            left.ChangeTracker.Clear();
            right.ChangeTracker.Clear();
            string uid = "100000001";
            Guid revision = (await a.ManifestAsync(1, uid, default)).Items.Single().Revision;
            var writes = await Task.WhenAll(
                a.UploadAsync(1, Batch(Spiral(1, 2) with { ExpectedRevision = revision }) with { Uid = uid }, default),
                b.UploadAsync(1, Batch(Spiral(1, 3) with { ExpectedRevision = revision }) with { Uid = uid }, default));
            Assert.Equal(1, writes.Sum(w => w.Updated));
            Assert.Equal(1, writes.Sum(w => w.Conflicts));

            // Replace the record between EF's root query and the split query for members.
            // Reading a mixture of the two graphs would fail the integrity check.
            AbyssManifest before = await a.ManifestAsync(1, uid, default);
            Guid oldRevision = before.Items.Single().Revision;
            var interleave = new ReplaceBeforeMembers(async () =>
            {
                var write = await b.UploadAsync(1, Batch(Spiral(1, 4) with { ExpectedRevision = oldRevision }) with { Uid = uid }, default);
                Assert.Equal(1, write.Updated);
            });
            using AppDbContext concurrentReader = new(new DbContextOptionsBuilder<AppDbContext>(options).AddInterceptors(interleave).Options);
            AbyssRetrieve read = new() { Uid = uid, Items = [Spiral(1)] };
            var snapshot = await new AbyssBackupService(concurrentReader).RetrieveAsync(1, read, default);
            Assert.Equal(oldRevision, snapshot.Single().Revision);
            Assert.Equal(4, (await a.RetrieveAsync(1, read, default)).Single().Payload.GetProperty("total_star").GetInt32());
            await FailsAsync(ReturnCode.AbyssBackupConflict, a.DeleteAsync(1, new()
            {
                Uid = uid, Scope = AbyssDeleteScope.Archive, ExpectedRevision = before.Archive.Revision,
            }, default));

            // Starting from the same revision, a delete and a replacement must never both win.
            AbyssManifest current = await a.ManifestAsync(1, uid, default);
            Task<int> delete = a.DeleteAsync(1, new()
            {
                Uid = uid, Scope = AbyssDeleteScope.Kind, Kind = AbyssKind.SpiralAbyss, ExpectedRevision = current.Archive.Kinds.Single().Revision,
            }, default);
            var replace = await b.UploadAsync(1, Batch(Spiral(1, 5) with { ExpectedRevision = current.Items.Single().Revision }) with { Uid = uid }, default);
            if (replace.Updated == 1)
            {
                await FailsAsync(ReturnCode.AbyssBackupConflict, delete);
                Assert.Equal(5, (await a.RetrieveAsync(1, read, default)).Single().Payload.GetProperty("total_star").GetInt32());
            }
            else
            {
                Assert.Equal(1, await delete);
                Assert.Equal("Deleted", replace.Items.Single().Reason);
                Assert.Empty((await a.ManifestAsync(1, uid, default)).Items);
            }
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }

    internal static AbyssUploadItem Spiral(uint id, int stars = 1)
    {
        return new()
        {
            Kind = AbyssKind.SpiralAbyss,
            ScheduleId = id,
            Payload = JsonSerializer.Deserialize<JsonElement>($$"""
                {
                  "schedule_id":{{id}},"start_time":"123","end_time":456,
                  "total_battle_times":{{stars}},"total_win_times":0,"max_floor":"12-1","total_star":{{stars}},"is_unlock":true,
                  "reveal_rank":[],"defeat_rank":[],"damage_rank":[],"take_damage_rank":[],"normal_skill_rank":[],"energy_skill_rank":[],
                  "floors":[{"index":12,"icon":"","is_unlock":true,"settle_time":0,"star":0,"max_star":9,"ley_line_disorder":[],
                    "levels":[{"index":1,"star":0,"max_star":3,"top_half_floor_monster":[],"battles":[
                      {"index":1,"timestamp":"321","avatars":[{"id":10000001,"icon":"a","level":90,"rarity":5,"future/key~":true}]}]}]}],
                  "next":{"b":2,"a":1,"score":1.2300,"long_id":1234567890123456789012345}
                }
                """),
        };
    }

    private static async Task VerifyHistoryAsync(AppDbContext db)
    {
        AbyssBackupService service = new(db);
        AbyssUploadItem spiral = Spiral(7);
        AbyssUploadItem theater = new()
        {
            Kind = AbyssKind.RoleCombat,
            ScheduleId = 7,
            Payload = JsonSerializer.Deserialize<JsonElement>(TheaterJson()),
        };
        AbyssUploadItem hard = new()
        {
            Kind = AbyssKind.HardChallenge,
            ScheduleId = 7,
            Payload = JsonSerializer.Deserialize<JsonElement>("""
                {
                  "schedule":{"schedule_id":7,"start_time":1,"end_time":2,"start_date_time":{},"end_date_time":{},"name":"test","is_valid":true},
                  "single":{"has_data":false,"challenge":[]},
                  "mp":{"has_data":true,"best":{"difficulty":4,"second":70,"icon":""},"challenge":[{
                    "name":"test","second":70,"teams":[{"avatar_id":1,"name":"a","element":"Hydro","image":"","rarity":4,"level":90,"rank":3}],
                    "best_avatar":[{"avatar_id":1,"side_icon":"","type":2,"dps":1234}],
                    "monster":{"monster_id":10,"level":90,"name":"test","icon":"","desc":["first","second"],"tags":[{"type":1,"desc":"x"}]}
                  }]},
                  "blings":[{"avatar_id":1,"name":"a","element":"Hydro","image":"","rarity":4,"is_plus":true,"SideIcon":"x"}]
                }
                """),
        };

        await FailsAsync(ReturnCode.GachaLogServiceNotAllowed, service.UploadAsync(1, Batch(spiral), default));
        await EnableAsync(db);
        AbyssUploadResponse upload = await service.UploadAsync(1, Batch(spiral, theater, hard), default);
        Assert.Equal(3, upload.Created);
        db.ChangeTracker.Clear();
        Assert.Equal(1, await db.Set<TheaterCard>().CountAsync());
        Assert.Equal(2, await db.Set<TheaterRoundBuff>().CountAsync());
        Assert.Equal(1, await db.Set<TheaterEffect>().CountAsync());
        Assert.Equal(2, await db.Set<TheaterSplendourEffect>().CountAsync());
        Assert.Equal(2, await db.Set<AbyssExtension>().CountAsync());
        Assert.Equal(3, (await db.Set<BattleAvatar>().SingleAsync(a => a.Constellation != null)).Constellation);
        Assert.Equal(1234, (await db.Set<HardBestAvatar>().SingleAsync()).DamageValue);
        Assert.False(await db.SpiralAbysses.AnyAsync());
        Assert.False(await db.RoleCombatRecords.AnyAsync());

        AbyssRetrieve query = new() { Uid = Uid, Items = [hard, spiral, theater] };
        await FailsAsync(ReturnCode.AbyssBackupMissing, service.RetrieveAsync(2, query, default));
        await db.Users.Where(u => u.Id == 2).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsLicensedDeveloper, true));
        await service.UploadAsync(2, Batch(Spiral(7, 3)), default);
        db.ChangeTracker.Clear();
        await db.Users.Where(u => u.Id == 1).ExecuteUpdateAsync(s => s.SetProperty(u => u.GachaLogExpireAt, 0L));
        var manifest = await service.ManifestAsync(1, Uid, default);
        Assert.Equal(3, manifest.Archive.Kinds.Count);
        Assert.Equal(4, (await service.EntriesAsync(1, default)).RemainingSlots);
        List<AbyssRetrievedItem> restored = await service.RetrieveAsync(1, query, default);
        Assert.Equal(3, restored.Count);
        Assert.True(restored[0].Payload.GetProperty("blings")[0].GetProperty("is_plus").GetBoolean());
        Assert.Equal("x", restored[0].Payload.GetProperty("blings")[0].GetProperty("SideIcon").GetString());
        Assert.Equal("1234567890123456789012345", restored[1].Payload.GetProperty("next").GetProperty("long_id").GetRawText());
        Assert.True(restored[1].Payload.GetProperty("floors")[0].GetProperty("levels")[0].GetProperty("battles")[0].GetProperty("avatars")[0].GetProperty("future/key~").GetBoolean());
        Assert.Equal(7, restored[2].Payload.GetProperty("detail").GetProperty("detail_stat").GetProperty("coin_num").GetInt32());
        Assert.Equal(5, restored[2].Payload.GetProperty("stat").GetProperty("coin_num").GetInt32());
        Assert.True(restored[2].Payload.GetProperty("detail").GetProperty("rounds_data")[1].GetProperty("is_tarot").GetBoolean());
        AbyssDelete delete = new() { Uid = Uid, Scope = AbyssDeleteScope.Archive, ExpectedRevision = manifest.Archive.Revision };
        await FailsAsync(ReturnCode.GachaLogServiceNotAllowed, service.DeleteAsync(1, delete, default));
        await FailsAsync(ReturnCode.AbyssBackupConflict, service.DeleteAsync(2, delete, default));
        await EnableAsync(db);
        Assert.Equal(3, (await service.UploadAsync(1, Batch(spiral, theater, hard), default)).Unchanged);
        db.ChangeTracker.Clear();
        await db.Users.Where(u => u.Id == 2).ExecuteDeleteAsync();
        Assert.Equal(1, await db.Set<AbyssArchive>().CountAsync());
    }

    private static string TheaterJson()
    {
        const string stat = """
            {"difficulty_id":4,"max_round_id":2,"heraldry":1,"get_medal_round_list":[1],"medal_num":1,"coin_num":5,"avatar_bonus_num":0,"rent_cnt":0}
            """;
        const string round = """
            {
              "avatars":[{"avatar_id":9,"avatar_type":3,"name":"a","element":"Pyro","image":"","level":80,"rarity":4}],
              "choice_cards":[{"id":99,"name":"card","icon":"a","desc":"b","is_enhanced":false}],"buffs":[],
              "round_id":1,"finish_time":101,"finish_date_time":{},"is_get_medal":true,"enemies":[],"is_tarot":false,
              "splendour_buff":{"summary":{"total_level":1,"desc":"s"},"buffs":[{"name":"b","icon":"i","level":1,
                "level_effect":[{"icon":"i","name":"e","desc":"t","links":{"2":{"id":7,"name":"link","desc":"description"}}}]}]}
            }
            """;
        return $$$"""
            {
              "schedule":{"schedule_id":7,"start_time":1,"end_time":2,"schedule_type":1,"start_date_time":{},"end_date_time":{}},
              "stat":{{{stat}}},"has_data":true,"has_detail_data":true,
              "detail":{"rounds_data":[{{{round}}},{{{round.Replace("false", "true")}}}],"detail_stat":{{{stat.Replace(":5", ":7")}}},
                "backup_avatars":[],"fight_statisic":{"shortest_avatar_list":[],"total_use_time":10,"is_show_battle_stats":true}}
            }
            """;
    }

    private static Task<int> EnableAsync(AppDbContext db)
    {
        return db.Users.Where(u => u.Id == 1).ExecuteUpdateAsync(s => s.SetProperty(u => u.GachaLogExpireAt, 4102444800L));
    }

    private static AbyssUpload Batch(params AbyssUploadItem[] items)
    {
        return new() { Uid = Uid, Items = [.. items] };
    }

    private static async Task FailsAsync(ReturnCode expected, Task action)
    {
        Assert.Equal(expected, (await Assert.ThrowsAsync<AbyssBackupException>(() => action)).Code);
    }

    private sealed class ReadCounter : DbCommandInterceptor
    {
        public int Reads { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Reads++;
            return ValueTask.FromResult(result);
        }
    }

    private sealed class ReplaceBeforeMembers(Func<Task> replace) : DbCommandInterceptor
    {
        private bool invoked;

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (!invoked && command.CommandText.Contains("abyss_battle_avatars", StringComparison.Ordinal))
            {
                invoked = true;
                await replace();
            }

            return result;
        }
    }
}
