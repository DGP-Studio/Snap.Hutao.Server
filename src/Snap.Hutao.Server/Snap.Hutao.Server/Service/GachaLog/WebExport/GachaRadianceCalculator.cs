// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.GachaLog;
using Snap.Hutao.Server.Model.Metadata;
using Snap.Hutao.Server.Model.WebPortal;
using Snap.Hutao.Server.Service.GachaLog.Statistics;

namespace Snap.Hutao.Server.Service.GachaLog.WebExport;

internal static class GachaRadianceCalculator
{
    private const int CounterLimit = 3;
    private static readonly DateTimeOffset RadianceFrom = new(2024, 8, 27, 22, 0, 0, TimeSpan.Zero);

    private enum FiveStarOutcome
    {
        Unknown,
        Featured,
        Standard,
    }

    public static DateTime GetBannerTime(DateTimeOffset time)
    {
        // The historical banner table stores CN game-wall-clock values, not UTC instants.
        return time.ToOffset(TimeSpan.FromHours(8)).DateTime;
    }

    public static WebCapturingRadiance Calculate(
        IReadOnlyList<GachaBackupItem> records,
        IReadOnlyDictionary<int, int> quality,
        IReadOnlyList<GachaEventInfo> events)
    {
        List<Banner> banners = [];
        foreach (GachaEventInfo item in events.Where(item => IsCharacterEvent(item.Type)))
        {
            try
            {
                HashSet<int> featured = item.GetUpOrangeItems().ToHashSet();
                if (item.From <= item.To && featured.Count > 0)
                {
                    banners.Add(new(item.Type, item.From, item.To, featured));
                }
            }
            catch (JsonException)
            {
                // An invalid banner row is not evidence that an item was a standard loss.
            }
        }

        int counter = 0;
        bool guaranteed = false;
        bool seenFiveStar = false;
        bool postCutover = false;
        foreach (GachaBackupItem record in records.Where(record => IsCharacterEvent(record.GachaType)).OrderBy(record => record.Id))
        {
            if (!quality.TryGetValue(record.ItemId, out int rank) || rank is < 3 or > 5)
            {
                return new() { Availability = WebCapturingRadiance.UnknownClassification };
            }

            if (rank != 5)
            {
                continue;
            }

            FiveStarOutcome outcome = Classify(record, banners);
            if (outcome is FiveStarOutcome.Unknown)
            {
                return new() { Availability = WebCapturingRadiance.UnknownClassification };
            }

            bool counted = record.Time >= RadianceFrom;
            if (postCutover && !counted)
            {
                // An older instant after a later one in numeric-ID order cannot safely establish this state.
                return new() { Availability = WebCapturingRadiance.IncompleteHistory };
            }

            seenFiveStar = true;
            postCutover |= counted;
            if (guaranteed)
            {
                if (outcome is not FiveStarOutcome.Featured)
                {
                    // Do not label a second standard five-star "guaranteed" and lose the actual guarantee flag.
                    return new() { Availability = WebCapturingRadiance.IncompleteHistory };
                }

                guaranteed = false;
            }
            else if (outcome is FiveStarOutcome.Featured)
            {
                if (counted)
                {
                    counter = 0;
                }
            }
            else
            {
                if (counted && counter == CounterLimit)
                {
                    return new() { Availability = WebCapturingRadiance.IncompleteHistory };
                }

                guaranteed = true;
                if (counted)
                {
                    counter++;
                }
            }
        }

        if (!seenFiveStar)
        {
            return new() { Availability = WebCapturingRadiance.NoCharacterHistory };
        }

        // A backup cannot attest to completeness. These values replay its observable sequence from zero.
        return new()
        {
            Availability = WebCapturingRadiance.IncompleteHistory,
            Counter = counter,
            Guaranteed = guaranteed,
            NextFiveStarFeaturedPercent = guaranteed || counter == CounterLimit ? 100 : 50,
        };
    }

    private static bool IsCharacterEvent(GachaConfigType type)
    {
        return type is GachaConfigType.ActivityAvatar or GachaConfigType.SpeicalActivityAvatar;
    }

    private static FiveStarOutcome Classify(GachaBackupItem record, IEnumerable<Banner> banners)
    {
        DateTime time = GetBannerTime(record.Time);
        bool own = false;
        bool other = false;
        foreach (Banner banner in banners)
        {
            if (time < banner.From || time > banner.To)
            {
                continue;
            }

            // Some imported records from 400 are filed as 301. They still share a single pity/counter.
            if (banner.Featured.Contains(record.ItemId))
            {
                return FiveStarOutcome.Featured;
            }

            own |= banner.Type == record.GachaType;
            other |= banner.Type != record.GachaType;
        }

        bool isAvatar = record.ItemId is >= 10000000 and < 11000000;
        if (own && isAvatar && (other || SpecializedGachaLogItems.IsAvatarStandardWishItem(record.ItemId, record.Time)))
        {
            return FiveStarOutcome.Standard;
        }

        return FiveStarOutcome.Unknown;
    }

    private sealed record Banner(GachaConfigType Type, DateTime From, DateTime To, HashSet<int> Featured);
}
