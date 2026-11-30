// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.Metadata;
using Xunit;

namespace Snap.Hutao.Server.Tests;

public sealed class GachaEventMetadataTests
{
    [Fact]
    public async Task CurrentGachaEventReadsFiveStarItemsFromMigratedTable()
    {
        await using SqliteConnection connection = new("Data Source=:memory:");
        await connection.OpenAsync();
        DbContextOptions<MetadataDbContext> options = new DbContextOptionsBuilder<MetadataDbContext>()
            .UseSqlite(connection)
            .Options;
        await using MetadataDbContext metadata = new(options);
        await metadata.Database.ExecuteSqlRawAsync("""
            CREATE TABLE gacha_events (
                Version TEXT NOT NULL,
                Name TEXT NOT NULL,
                Locale TEXT NOT NULL,
                "Order" INTEGER NOT NULL,
                "From" TEXT NOT NULL,
                "To" TEXT NOT NULL,
                Type INTEGER NOT NULL,
                UpOrangeList JSON NOT NULL,
                UpPurpleList JSON NOT NULL,
                PRIMARY KEY (Version, Name, Locale, "Order")
            );
            INSERT INTO gacha_events
            VALUES ('6.7', 'Heavenlit Prophecy', 'EN', 1,
                    '2026-07-01 06:00:00', '2026-07-21 17:59:00', 500,
                    '[10000035,10000058,10000071,10000086,10000109,11502,13511,14509,14513,14518]', '[]');
            """);

        DateTime now = new(2026, 7, 10, 12, 0, 0);
        GachaEventInfo banner = await metadata.GachaEvents.SingleAsync(
            g => g.From < now && g.To > now && g.Type == GachaConfigType.ActivityCity);

        Assert.Equal(
            new[] { 10000035, 10000058, 10000071, 10000086, 10000109, 11502, 13511, 14509, 14513, 14518 },
            banner.GetUpOrangeItems());
    }
}
