// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.AbyssBackup;
using Snap.Hutao.Server.Model.AbyssBackup.Payload;
using Snap.Hutao.Server.Model.Entity.AbyssBackup;

namespace Snap.Hutao.Server.Service.AbyssBackup;

internal static class HardChallengeMapper
{
    public static void Store(AbyssRecord record, HardChallengeData source)
    {
        HardChallengeSchedule schedule = source.Schedule;
        if (schedule.ScheduleId != record.ScheduleId || (!source.Single.HasData && !source.Mp.HasData))
        {
            throw new JsonException();
        }

        record.StartTime = schedule.StartTime;
        record.EndTime = schedule.EndTime;
        record.Hard = new()
        {
            StartDateTime = schedule.StartDateTime,
            EndDateTime = schedule.EndDateTime,
            IsValid = schedule.IsValid,
            Name = schedule.Name,
            Modes = [StoreMode(record, source.Single, false), StoreMode(record, source.Mp, true)],
            Blings = source.Blings.Select((a, i) => new HardBling
            {
                Ordinal = i, AvatarId = a.AvatarId, Image = a.Image, Name = a.Name, Element = a.Element,
                Rarity = a.Rarity, SideIcon = a.SideIcon, IsPlus = a.IsPlus,
            }).ToList(),
        };
    }

    public static HardChallengeData Restore(AbyssRecord record)
    {
        HardSummary summary = record.Hard!;
        return new()
        {
            Schedule = new()
            {
                ScheduleId = record.ScheduleId,
                StartTime = record.StartTime,
                EndTime = record.EndTime,
                StartDateTime = summary.StartDateTime,
                EndDateTime = summary.EndDateTime,
                IsValid = summary.IsValid,
                Name = summary.Name,
            },
            Single = RestoreMode(summary.Modes.Single(m => !m.Multiplayer)),
            Mp = RestoreMode(summary.Modes.Single(m => m.Multiplayer)),
            Blings = summary.Blings.OrderBy(a => a.Ordinal).Select(a => new HardChallengeBlingAvatar
            {
                AvatarId = a.AvatarId, Image = a.Image, Name = a.Name, Element = a.Element,
                Rarity = a.Rarity, SideIcon = a.SideIcon, IsPlus = a.IsPlus,
            }).ToList(),
        };
    }

    private static HardMode StoreMode(AbyssRecord record, HardChallengeDataEntry entry, bool multiplayer)
    {
        if (entry.HasData && entry.Best is null)
        {
            throw new JsonException();
        }

        HardMode mode = new()
        {
            Multiplayer = multiplayer,
            HasData = entry.HasData,
            Difficulty = entry.Best?.Difficulty,
            BestSeconds = entry.Best?.Second,
            BestIcon = entry.Best?.Icon,
        };
        foreach (HardChallengeChallenge challenge in entry.Challenge)
        {
            AbyssBattle battle = new()
            {
                Ordinal = record.Battles.Count,
                DurationSeconds = challenge.Second,
                Avatars = challenge.Teams.Select((a, slot) => new BattleAvatar
                {
                    Slot = slot,
                    AvatarId = a.AvatarId,
                    Level = a.Level,
                    Rarity = a.Rarity,
                    Constellation = a.Rank,
                    Name = a.Name,
                    Icon = a.Image,
                    Element = a.Element,
                }).ToList(),
            };
            record.Battles.Add(battle);
            HardChallengeMonster monster = challenge.Monster;
            mode.Challenges.Add(new()
            {
                Battle = battle,
                Ordinal = mode.Challenges.Count,
                Name = challenge.Name,
                Monster = new()
                {
                    MonsterId = monster.MonsterId,
                    Name = monster.Name,
                    Level = monster.Level,
                    Icon = monster.Icon,
                    Descriptions = monster.Desc.Select((d, i) => new HardMonsterDescription { Ordinal = i, Description = d }).ToList(),
                    Tags = monster.Tags.Select((t, i) => new HardMonsterTag { Ordinal = i, Type = t.Type, Description = t.Desc }).ToList(),
                },
                BestAvatars = challenge.BestAvatar.Select((a, i) => new HardBestAvatar
                {
                    Ordinal = i, AvatarId = a.AvatarId, SideIcon = a.SideIcon, DamageValue = a.Dps, DamageType = a.Type,
                }).ToList(),
            });
        }

        return mode;
    }

    private static HardChallengeDataEntry RestoreMode(HardMode mode)
    {
        return new()
        {
            HasData = mode.HasData,
            Best = mode.Difficulty is int difficulty
                ? new HardChallengeBest { Difficulty = difficulty, Second = mode.BestSeconds!.Value, Icon = mode.BestIcon! }
                : null,
            Challenge = mode.Challenges.OrderBy(c => c.Ordinal).Select(c => new HardChallengeChallenge
            {
                Name = c.Name,
                Second = c.Battle.DurationSeconds!.Value,
                Teams = c.Battle.Avatars.OrderBy(a => a.Slot).Select(a => new HardChallengeAvatar
                {
                    AvatarId = a.AvatarId,
                    Level = a.Level,
                    Rank = a.Constellation!.Value,
                    Name = a.Name!,
                    Image = a.Icon,
                    Element = a.Element!,
                    Rarity = a.Rarity,
                }).ToList(),
                BestAvatar = c.BestAvatars.OrderBy(a => a.Ordinal).Select(a => new HardChallengeBestAvatar
                {
                    AvatarId = a.AvatarId, SideIcon = a.SideIcon, Dps = a.DamageValue, Type = a.DamageType,
                }).ToList(),
                Monster = new()
                {
                    MonsterId = c.Monster.MonsterId,
                    Name = c.Monster.Name,
                    Level = c.Monster.Level,
                    Icon = c.Monster.Icon,
                    Desc = c.Monster.Descriptions.OrderBy(d => d.Ordinal).Select(d => d.Description).ToList(),
                    Tags = c.Monster.Tags.OrderBy(t => t.Ordinal).Select(t => new HardChallengeMonsterTag { Type = t.Type, Desc = t.Description }).ToList(),
                },
            }).ToList(),
        };
    }
}
