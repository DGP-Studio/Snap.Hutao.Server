// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Snap.Hutao.Server.Model.GachaLog;
using Snap.Hutao.Server.Model.GachaLog.WebExport;
using Snap.Hutao.Server.Model.Metadata;
using Snap.Hutao.Server.Model.WebPortal;
using Snap.Hutao.Server.Service.GachaLog;
using Snap.Hutao.Server.Service.GachaLog.WebExport;
using Xunit;

namespace Snap.Hutao.Server.Tests;

public sealed class DesktopGachaBackupTests
{
    [Fact]
    public Task SqliteDesktopBackupsAreIsolatedAndReadable()
    {
        return VerifyDesktopBackupsAsync(mysql: false);
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_MYSQL")]
    public Task MySqlDesktopBackupsAreIsolatedAndReadable()
    {
        return VerifyDesktopBackupsAsync(mysql: true);
    }

    private static async Task VerifyDesktopBackupsAsync(bool mysql)
    {
        const string SharedUid = "100000042";
        const string ReconciledUid = "100000043";
        const long RecordId = 9007199254740997;
        DateTimeOffset desktopTime = new(2026, 12, 7, 10, 0, 0, TimeSpan.Zero);
        DateTimeOffset legacyTime = desktopTime.AddHours(1);

        using ExportTestEnvironment environment = new(mysql);
        using MemoryCache cache = new(new MemoryCacheOptions());
        GachaLogService gacha = new(environment.Context, cache);

        Assert.Equal(GachaLogSaveResultKind.Ok,
            (await gacha.SaveDesktopGachaItemsAsync(2, new() { Uid = SharedUid, Items = [CreateRecord(RecordId, desktopTime)] }, default)).Kind);
        Assert.False(await environment.Context.GachaItems.AnyAsync(item => item.Uid == SharedUid));
        Assert.Equal(0, (await gacha.GetNewestEndIdsAsync(2, SharedUid))["301"]);

        Assert.Equal(GachaLogSaveResultKind.Ok,
            (await gacha.SaveGachaItemsAsync(1, SharedUid, [CreateRecord(RecordId, legacyTime)])).Kind);
        Assert.True(await environment.Context.GachaItems.AnyAsync(item => item.Uid == SharedUid && item.UserId == 1 && item.IsTrusted));

        // The first UID fills the two-row probe. The later UIDs exist only in legacy or only in desktop storage.
        const string DesktopOnlyUid = "100000044";
        Assert.Equal(GachaLogSaveResultKind.Ok,
            (await gacha.SaveDesktopGachaItemsAsync(1, new() { Uid = DesktopOnlyUid, Items = [CreateRecord(RecordId, desktopTime)] }, default)).Kind);
        string[] owned = ["100000001", "100000002", DesktopOnlyUid];
        var oversized = await Assert.ThrowsAsync<WebExportException>(() => environment.Service.ExportAsync(environment.Identity, owned, default, recordLimit: 1));
        Assert.Equal(413, oversized.StatusCode);
        foreach (string unavailable in new[] { "100000003", "100000099" })
        {
            var denied = await Assert.ThrowsAsync<WebExportException>(() => environment.Service.ExportAsync(environment.Identity, [.. owned, unavailable], default, recordLimit: 1));
            Assert.Equal(403, denied.StatusCode);
        }

        ExportIdentity other = new(2, "OTHER@EXAMPLE.COM");
        var ownArchive = Assert.IsType<WebGachaRecordPage>(await environment.Service.GetRecordsAsync(other, SharedUid, null, default));
        var legacyArchive = Assert.IsType<WebGachaRecordPage>(await environment.Service.GetRecordsAsync(environment.Identity, SharedUid, null, default));
        Assert.Equal(desktopTime, Assert.Single(ownArchive.Items).Time);
        Assert.Equal(legacyTime, Assert.Single(legacyArchive.Items).Time);
        Assert.Equal(1, Assert.Single(await gacha.GetGachaEntriesForUserAsync(2), entry => entry.Uid == SharedUid).ItemCount);

        environment.Context.InvalidGachaUids.Add(new() { Uid = SharedUid });
        await environment.Context.SaveChangesAsync();
        Assert.Equal(1, await gacha.DeleteGachaItemsAsync(2, SharedUid));
        Assert.True(await environment.Context.InvalidGachaUids.AnyAsync(exclusion => exclusion.Uid == SharedUid));
        Assert.Null(await environment.Service.GetRecordsAsync(other, SharedUid, null, default));
        Assert.NotNull(await environment.Service.GetRecordsAsync(environment.Identity, SharedUid, null, default));

        Assert.Equal(GachaLogSaveResultKind.Ok,
            (await gacha.SaveDesktopGachaItemsAsync(2, new() { Uid = ReconciledUid, Items = [CreateRecord(RecordId, desktopTime)] }, default)).Kind);
        Assert.Equal(GachaLogSaveResultKind.Ok,
            (await gacha.SaveGachaItemsAsync(2, ReconciledUid, [CreateRecord(RecordId, legacyTime)])).Kind);
        var reconciled = Assert.IsType<WebGachaRecordPage>(await environment.Service.GetRecordsAsync(other, ReconciledUid, null, default));
        Assert.Equal(legacyTime, Assert.Single(reconciled.Items).Time);
        EndIds retrieve = new() { { GachaConfigType.ActivityAvatar, 0 } };
        Assert.Equal(legacyTime, Assert.Single(await gacha.GetGachaItemsEarlyThanEndIdsAsync(2, ReconciledUid, retrieve)).Time);
        Assert.Equal(1, await gacha.DeleteGachaItemsAsync(2, ReconciledUid));
        Assert.False(await environment.Context.DesktopGachaItems.AnyAsync(item => item.Uid == ReconciledUid));
    }

    private static SimpleGachaItem CreateRecord(long id, DateTimeOffset time)
    {
        return new()
        {
            Id = id,
            GachaType = GachaConfigType.ActivityAvatar,
            QueryType = GachaConfigType.ActivityAvatar,
            ItemId = 10000002,
            Time = time,
        };
    }
}
