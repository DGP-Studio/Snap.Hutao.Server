// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.Entity.GachaLog;
using Snap.Hutao.Server.Model.GachaLog;
using Snap.Hutao.Server.Model.GachaLog.WebExport;
using Snap.Hutao.Server.Model.Metadata;
using Snap.Hutao.Server.Model.WebPortal;
using Snap.Hutao.Server.Service.GachaLog.WebExport;
using Xunit;

namespace Snap.Hutao.Server.Tests;

public sealed class CapturingRadianceTests
{
    private const long FirstId = 9007199254740993L;
    private const int Standard = 10000016;
    private const int FeaturedPrimary = 10000002;
    private const int FeaturedSecondary = 10000022;
    private const int ThreeStar = 11301;
    private static readonly DateTimeOffset Cutover = new(2024, 8, 28, 6, 0, 0, TimeSpan.FromHours(8));
    private static readonly Dictionary<int, int> Quality = new()
    {
        [Standard] = 5,
        [FeaturedPrimary] = 5,
        [FeaturedSecondary] = 5,
        [ThreeStar] = 3,
    };

    [Fact]
    public void ReplaysBothCharacterPoolsInExactIdOrderAndKeepsGuaranteeSeparate()
    {
        GachaBackupItem[] records =
        [
            Wish(5, FeaturedPrimary),
            Wish(3, FeaturedSecondary, GachaConfigType.SpeicalActivityAvatar),
            Wish(2, Standard),
            Wish(1, FeaturedSecondary), // Secondary UP with the primary type in an imported record.
            Wish(4, Standard, GachaConfigType.SpeicalActivityAvatar),
            Wish(0, Standard),
            Wish(6, Standard, GachaConfigType.ActivityWeapon), // No influence on character events.
        ];

        WebCapturingRadiance atThree = Estimate(records);
        Assert.Equal(WebCapturingRadiance.IncompleteHistory, atThree.Availability);
        Assert.Equal(3, atThree.Counter);
        Assert.False(atThree.Guaranteed);
        Assert.Equal(100, atThree.NextFiveStarFeaturedPercent);

        WebCapturingRadiance afterRadiance = Estimate([Wish(7, FeaturedSecondary), .. records]);
        Assert.Equal(0, afterRadiance.Counter);
        Assert.False(afterRadiance.Guaranteed);
        Assert.Equal(50, afterRadiance.NextFiveStarFeaturedPercent);
    }

    [Fact]
    public void IncludesExactUtcCutoffButUsesEarlierLossForGuaranteeOnly()
    {
        GachaBackupItem prior = Wish(0, Standard, time: Cutover.AddSeconds(-1));
        WebCapturingRadiance before = Estimate([prior]);
        Assert.Equal(0, before.Counter);
        Assert.True(before.Guaranteed);
        Assert.Equal(100, before.NextFiveStarFeaturedPercent);

        WebCapturingRadiance at = Estimate([prior, Wish(1, FeaturedPrimary, time: Cutover.ToUniversalTime())]);
        Assert.Equal(0, at.Counter);
        Assert.False(at.Guaranteed);

        WebCapturingRadiance after = Estimate([prior, Wish(1, FeaturedPrimary), Wish(2, Standard)]);
        Assert.Equal(1, after.Counter);
        Assert.True(after.Guaranteed);
        Assert.Equal(100, after.NextFiveStarFeaturedPercent);
        Assert.Equal(1, Estimate([Wish(0, Standard, time: Cutover.ToUniversalTime())]).Counter);
    }

    [Fact]
    public void NonGuaranteedWinResetsButGuaranteedWinDoesNot()
    {
        GachaBackupItem[] records = [Wish(0, Standard), Wish(1, FeaturedPrimary)];
        WebCapturingRadiance guaranteedUp = Estimate(records);
        Assert.Equal(1, guaranteedUp.Counter);
        Assert.False(guaranteedUp.Guaranteed);

        WebCapturingRadiance normalWin = Estimate([.. records, Wish(2, FeaturedSecondary)]);
        Assert.Equal(0, normalWin.Counter);
        Assert.False(normalWin.Guaranteed);
    }

    [Fact]
    public void UnknownRarityOrMissingBannerIsNotAwardedAnEstimate()
    {
        WebCapturingRadiance unknownRarity = Estimate([Wish(0, Standard), Wish(1, 10000119)]);
        Assert.Equal(WebCapturingRadiance.UnknownClassification, unknownRarity.Availability);
        Assert.Null(unknownRarity.Counter);
        Assert.Null(unknownRarity.Guaranteed);
        Assert.Null(unknownRarity.NextFiveStarFeaturedPercent);

        WebCapturingRadiance missingBanner = GachaRadianceCalculator.Calculate([Wish(0, FeaturedPrimary)], Quality, []);
        Assert.Equal(WebCapturingRadiance.UnknownClassification, missingBanner.Availability);
        Assert.Null(missingBanner.Counter);

        GachaEventInfo[] partial = [Banner(GachaConfigType.ActivityAvatar, FeaturedPrimary)];
        WebCapturingRadiance unknownSecondBanner = GachaRadianceCalculator.Calculate([Wish(0, FeaturedSecondary)], Quality, partial);
        Assert.Equal(WebCapturingRadiance.UnknownClassification, unknownSecondBanner.Availability);
    }

    [Fact]
    public void MissingFiveStarHasNoInferredState()
    {
        WebCapturingRadiance estimate = Estimate([Wish(0, ThreeStar), Wish(1, Standard, GachaConfigType.Standard)]);
        Assert.Equal(WebCapturingRadiance.NoCharacterHistory, estimate.Availability);
        Assert.Null(estimate.NextFiveStarFeaturedPercent);
    }

    [Fact]
    public void ContradictoryTimelineDoesNotMislabelAStandardAsGuaranteed()
    {
        WebCapturingRadiance consecutiveStandards = Estimate([Wish(0, Standard), Wish(1, Standard)]);
        Assert.Equal(WebCapturingRadiance.IncompleteHistory, consecutiveStandards.Availability);
        Assert.Null(consecutiveStandards.Counter);
        Assert.Null(consecutiveStandards.Guaranteed);
        Assert.Null(consecutiveStandards.NextFiveStarFeaturedPercent);

        WebCapturingRadiance impossibleFourthLoss = Estimate([
            Wish(0, Standard), Wish(1, FeaturedPrimary), Wish(2, Standard), Wish(3, FeaturedPrimary),
            Wish(4, Standard), Wish(5, FeaturedPrimary), Wish(6, Standard),
        ]);
        Assert.Equal(WebCapturingRadiance.IncompleteHistory, impossibleFourthLoss.Availability);
        Assert.Null(impossibleFourthLoss.Counter);
    }

    [Fact]
    public async Task FirstPageEstimateUsesWholeArchiveAndSeparatesIdenticalUidsByOwner()
    {
        const string SharedUid = "100000081";
        const string OtherUid = "100000082";
        using ExportTestEnvironment environment = new();
        await using SqliteConnection connection = new("Data Source=:memory:");
        await connection.OpenAsync();
        await using MetadataDbContext metadata = new(new DbContextOptionsBuilder<MetadataDbContext>().UseSqlite(connection).Options);
        await metadata.Database.EnsureCreatedAsync();
        metadata.KnownItems.AddRange(Quality.Select(pair => new KnownItem { Id = (uint)pair.Key, Quality = (uint)pair.Value }));
        metadata.GachaEvents.AddRange(Banners());
        await metadata.SaveChangesAsync();

        environment.Context.GachaItems.AddRange(new[] { Wish(0, Standard), Wish(1, FeaturedSecondary) }
            .Concat(Enumerable.Range(2, 1001).Select(i => Wish(i, ThreeStar)))
            .Select(wish => new EntityGachaItem
            {
                UserId = 1, Uid = SharedUid, Id = wish.Id, ItemId = wish.ItemId, GachaType = wish.GachaType,
                QueryType = GachaConfigType.ActivityAvatar, Time = wish.Time,
            }));
        environment.Context.DesktopGachaItems.AddRange(
            new DesktopGachaItem
            {
                UserId = 2, Uid = SharedUid, Id = FirstId, ItemId = Standard, GachaType = GachaConfigType.SpeicalActivityAvatar,
                QueryType = GachaConfigType.ActivityAvatar, Time = Cutover,
            },
            new DesktopGachaItem
            {
                UserId = 1, Uid = OtherUid, Id = FirstId, ItemId = 10000119, GachaType = GachaConfigType.ActivityAvatar,
                QueryType = GachaConfigType.ActivityAvatar, Time = Cutover,
            });
        await environment.Context.SaveChangesAsync();

        using HttpClient client = new(environment.Handler);
        GachaWebExportService service = new(environment.Context, new UpperInvariantLookupNormalizer(),
            environment.Store, environment.Mailer, new(client, environment.Settings), environment.Options, metadata);
        ExportIdentity other = new(2, "OTHER@EXAMPLE.COM");
        WebGachaRecordPage owner = Assert.IsType<WebGachaRecordPage>(
            await service.GetRecordsAsync(environment.Identity, SharedUid, null, default, includeCapturingRadiance: true));
        Assert.Equal(1000, owner.Items.Count);
        WebCapturingRadiance result = Assert.IsType<WebCapturingRadiance>(owner.CapturingRadiance);
        Assert.Equal(1, result.Counter);
        Assert.False(result.Guaranteed);
        Assert.Equal(50, result.NextFiveStarFeaturedPercent);

        WebGachaRecordPage guest = Assert.IsType<WebGachaRecordPage>(
            await service.GetRecordsAsync(other, SharedUid, null, default, includeCapturingRadiance: true));
        Assert.Single(guest.Items);
        Assert.True(guest.CapturingRadiance?.Guaranteed);
        Assert.Equal(100, guest.CapturingRadiance?.NextFiveStarFeaturedPercent);
        Assert.Null(await service.GetRecordsAsync(other, OtherUid, null, default, includeCapturingRadiance: true));

        WebGachaRecordPage continuation = Assert.IsType<WebGachaRecordPage>(
            await service.GetRecordsAsync(environment.Identity, SharedUid, FirstId + 3, default, includeCapturingRadiance: true));
        Assert.Equal(3, continuation.Items.Count);
        Assert.Null(continuation.CapturingRadiance);
        WebGachaRecordPage desktop = Assert.IsType<WebGachaRecordPage>(
            await service.GetRecordsAsync(other, SharedUid, null, default));
        Assert.Null(desktop.CapturingRadiance);
    }

    private static GachaBackupItem Wish(int index, int itemId, GachaConfigType gachaType = GachaConfigType.ActivityAvatar, DateTimeOffset? time = null)
    {
        return new() { Id = FirstId + index, ItemId = itemId, GachaType = gachaType, Time = time ?? Cutover };
    }

    private static GachaEventInfo Banner(GachaConfigType type, int featured)
    {
        return new()
        {
            Name = type.ToString(),
            Version = "test",
            Locale = "CHS",
            From = Cutover.DateTime.AddDays(-1),
            To = Cutover.DateTime.AddDays(1),
            Type = type,
            UpOrangeList = $"[{featured}]",
        };
    }

    private static GachaEventInfo[] Banners()
    {
        return [Banner(GachaConfigType.ActivityAvatar, FeaturedPrimary), Banner(GachaConfigType.SpeicalActivityAvatar, FeaturedSecondary)];
    }

    private static WebCapturingRadiance Estimate(GachaBackupItem[] records)
    {
        return GachaRadianceCalculator.Calculate(records, Quality, Banners());
    }
}