// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Snap.Hutao.Server.Model.AbyssBackup;
using Snap.Hutao.Server.Model.Entity.AbyssBackup;
using Snap.Hutao.Server.Service.AbyssBackup;
using System.Text.Json;
using Xunit;

namespace Snap.Hutao.Server.Tests;

public sealed class AbyssArchiveCompatibilityTests
{
    [ExportIntegrationFact("HUTAO_ABYSS_TEST_DB", "HUTAO_EXPORT_TEST_MYSQL")]
    public async Task ReadOnlyLocalArchiveRoundTripsThroughIsolatedMySql()
    {
        const string SyntheticUid = "100000099";
        string path = Path.GetFullPath(Environment.GetEnvironmentVariable("HUTAO_ABYSS_TEST_DB")!);
        Assert.True(File.Exists(path) && !File.Exists(path + "-wal") && !File.Exists(path + "-journal"));
        using SqliteConnection source = new(new SqliteConnectionStringBuilder
        {
            DataSource = new Uri(path).AbsoluteUri + "?immutable=1",
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ConnectionString);
        await source.OpenAsync();
        using ExportTestEnvironment environment = new(mysql: true);
        var context = environment.Context;
        await context.Users.Where(u => u.Id == 1).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsLicensedDeveloper, true));
        AbyssBackupService service = new(context);
        int total = 0;
        foreach (var (kind, sql) in new[]
        {
            (AbyssKind.SpiralAbyss, "SELECT Uid, ScheduleId, SpiralAbyss FROM spiral_abysses"),
            (AbyssKind.RoleCombat, "SELECT Uid, ScheduleId, RoleCombatData FROM role_combats"),
            (AbyssKind.HardChallenge, "SELECT Uid, ScheduleId, HardChallengeData FROM hard_challenges"),
        })
        {
            using SqliteCommand command = source.CreateCommand();
            command.CommandText = sql;
            using SqliteDataReader reader = await command.ExecuteReaderAsync();
            List<(string Uid, AbyssUploadItem Item)> rows = [];
            while (await reader.ReadAsync())
            {
                rows.Add((reader.GetString(0), new()
                {
                    Kind = kind,
                    ScheduleId = checked((uint)reader.GetInt64(1)),
                    Payload = JsonSerializer.Deserialize<JsonElement>(reader.GetString(2)),
                }));
            }

            foreach (var group in rows.GroupBy(r => r.Uid))
            {
                Guid? createRevision = (await service.EntriesAsync(1, default)).CreateRevision;
                foreach (AbyssUploadItem[] batch in group.Select(r => r.Item).Chunk(4))
                {
                    AbyssUploadResponse upload = await service.UploadAsync(1, new() { Uid = SyntheticUid, CreateRevision = createRevision, Items = [.. batch] }, default);
                    Assert.Equal(batch.Length, upload.Created);
                    context.ChangeTracker.Clear();
                    List<AbyssRetrievedItem> records = await service.RetrieveAsync(1, new() { Uid = SyntheticUid, Items = [.. batch] }, default);
                    Assert.Equal(batch.Length, records.Count);
                    for (int i = 0; i < batch.Length; i++)
                    {
                        Assert.True(Equivalent(kind, batch[i].Payload, records[i].Payload));
                    }

                    total += records.Count;
                }

                AbyssManifest manifest = await service.ManifestAsync(1, SyntheticUid, default);
                await service.DeleteAsync(1, new() { Uid = SyntheticUid, Scope = AbyssDeleteScope.Archive, ExpectedRevision = manifest.Archive.Revision }, default);
                context.ChangeTracker.Clear();
                Assert.False(await context.Set<BattleAvatar>().AnyAsync());
                Assert.False(await context.Set<TheaterEffect>().AnyAsync());
            }
        }

        Assert.True(total > 0);
    }

    private static bool Equivalent(AbyssKind kind, JsonElement original, JsonElement restored)
    {
#if HUTAO_CLIENT_SOURCE
        Type model = kind switch
        {
            AbyssKind.SpiralAbyss => typeof(Web.Hoyolab.Takumi.GameRecord.SpiralAbyss.SpiralAbyss),
            AbyssKind.RoleCombat => typeof(Web.Hoyolab.Takumi.GameRecord.RoleCombat.RoleCombatData),
            AbyssKind.HardChallenge => typeof(Web.Hoyolab.Takumi.GameRecord.HardChallenge.HardChallengeData),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        var options = Snap.Hutao.Core.Text.Json.JsonOptions.Default;
        JsonElement left = JsonSerializer.SerializeToElement(original.Deserialize(model, options), model, options);
        JsonElement right = JsonSerializer.SerializeToElement(restored.Deserialize(model, options), model, options);
        if (!JsonElement.DeepEquals(left, right))
        {
            return false;
        }
#endif
        return original.ValueKind switch
        {
            JsonValueKind.Object => restored.ValueKind == JsonValueKind.Object && original.EnumerateObject().All(p =>
                restored.TryGetProperty(p.Name, out JsonElement value) && EquivalentField(p.Value, value)),
            _ => false,
        };
    }

    private static bool EquivalentField(JsonElement left, JsonElement right)
    {
        if (left.ValueKind == JsonValueKind.Object)
        {
            return right.ValueKind == JsonValueKind.Object && left.EnumerateObject().All(p =>
                right.TryGetProperty(p.Name, out JsonElement value) && EquivalentField(p.Value, value));
        }

        if (left.ValueKind == JsonValueKind.Array)
        {
            return right.ValueKind == JsonValueKind.Array && left.GetArrayLength() == right.GetArrayLength()
                && left.EnumerateArray().Zip(right.EnumerateArray()).All(pair => EquivalentField(pair.First, pair.Second));
        }

        return JsonElement.DeepEquals(left, right) || (left.ValueKind is JsonValueKind.Number or JsonValueKind.String
            && right.ValueKind is JsonValueKind.Number or JsonValueKind.String && left.ToString() == right.ToString());
    }
}
