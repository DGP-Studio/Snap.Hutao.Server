// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.AbyssBackup;
using Snap.Hutao.Server.Model.AbyssBackup.Payload;
using Snap.Hutao.Server.Model.Entity.AbyssBackup;

namespace Snap.Hutao.Server.Service.AbyssBackup;

internal static class SpiralMapper
{
    public static void Store(AbyssRecord record, SpiralAbyss source)
    {
        if (source.ScheduleId != record.ScheduleId || source.TotalBattleTimes < 0 || source.TotalWinTimes < 0 || source.TotalStar < 0)
        {
            throw new JsonException();
        }

        record.StartTime = source.StartTime;
        record.EndTime = source.EndTime;
        SpiralSummary summary = new()
        {
            TotalBattleTimes = source.TotalBattleTimes,
            TotalWinTimes = source.TotalWinTimes,
            MaxFloor = source.MaxFloor,
            TotalStar = source.TotalStar,
            IsUnlock = source.IsUnlock,
            IsJustSkippedFloor = source.IsJustSkippedFloor,
            SkippedFloor = source.SkippedFloor,
        };
        record.Spiral = summary;
        AddRanks(summary, SpiralRankKind.Reveal, source.RevealRank);
        AddRanks(summary, SpiralRankKind.Defeat, source.DefeatRank);
        AddRanks(summary, SpiralRankKind.Damage, source.DamageRank);
        AddRanks(summary, SpiralRankKind.TakeDamage, source.TakeDamageRank);
        AddRanks(summary, SpiralRankKind.NormalSkill, source.NormalSkillRank);
        AddRanks(summary, SpiralRankKind.EnergySkill, source.EnergySkillRank);

        foreach (SpiralAbyssFloor item in source.Floors)
        {
            SpiralFloor floor = new()
            {
                Ordinal = summary.Floors.Count,
                Index = item.Index,
                Icon = item.Icon,
                IsUnlock = item.IsUnlock,
                SettleTime = item.SettleTime,
                Star = item.Star,
                MaxStar = item.MaxStar,
                SettleDateTime = item.SettleDateTime,
                HasDisorders = item.LeyLineDisorder is not null,
                Disorders = item.LeyLineDisorder?.Select((text, i) => new SpiralDisorder { Ordinal = i, Description = text }).ToList() ?? [],
            };
            summary.Floors.Add(floor);
            foreach (SpiralAbyssLevel level in item.Levels)
            {
                SpiralChamber chamber = new()
                {
                    Ordinal = floor.Chambers.Count,
                    Index = level.Index,
                    Star = level.Star,
                    MaxStar = level.MaxStar,
                    HasTopEnemies = level.TopHalfFloorMonster is not null,
                    HasBottomEnemies = level.BottomHalfFloorMonster is not null,
                };
                floor.Chambers.Add(chamber);
                AddEnemies(chamber, 1, level.TopHalfFloorMonster);
                AddEnemies(chamber, 2, level.BottomHalfFloorMonster);
                foreach (SpiralAbyssBattle half in level.Battles)
                {
                    AbyssBattle battle = new()
                    {
                        Ordinal = record.Battles.Count,
                        FinishedAt = half.Timestamp,
                        Avatars = half.Avatars.Select((avatar, slot) => new BattleAvatar
                        {
                            Slot = slot,
                            AvatarId = avatar.Id,
                            Level = checked((uint)avatar.Level),
                            Rarity = avatar.Rarity,
                            Icon = avatar.Icon,
                        }).ToList(),
                    };
                    record.Battles.Add(battle);
                    chamber.Battles.Add(new SpiralBattle
                    {
                        Ordinal = chamber.Battles.Count,
                        Half = half.Index,
                        SettleDateTime = half.SettleDateTime,
                        Battle = battle,
                    });
                }
            }
        }
    }

    public static SpiralAbyss Restore(AbyssRecord record)
    {
        SpiralSummary summary = record.Spiral!;
        return new()
        {
            ScheduleId = record.ScheduleId,
            StartTime = record.StartTime,
            EndTime = record.EndTime,
            TotalBattleTimes = summary.TotalBattleTimes,
            TotalWinTimes = summary.TotalWinTimes,
            MaxFloor = summary.MaxFloor,
            TotalStar = summary.TotalStar,
            IsUnlock = summary.IsUnlock,
            IsJustSkippedFloor = summary.IsJustSkippedFloor,
            SkippedFloor = summary.SkippedFloor,
            RevealRank = GetRanks(summary, SpiralRankKind.Reveal),
            DefeatRank = GetRanks(summary, SpiralRankKind.Defeat),
            DamageRank = GetRanks(summary, SpiralRankKind.Damage),
            TakeDamageRank = GetRanks(summary, SpiralRankKind.TakeDamage),
            NormalSkillRank = GetRanks(summary, SpiralRankKind.NormalSkill),
            EnergySkillRank = GetRanks(summary, SpiralRankKind.EnergySkill),
            Floors = summary.Floors.OrderBy(f => f.Ordinal).Select(f => new SpiralAbyssFloor
            {
                Index = f.Index,
                Icon = f.Icon,
                IsUnlock = f.IsUnlock,
                SettleTime = f.SettleTime,
                Star = f.Star,
                MaxStar = f.MaxStar,
                SettleDateTime = f.SettleDateTime,
                LeyLineDisorder = f.HasDisorders ? f.Disorders.OrderBy(d => d.Ordinal).Select(d => d.Description).ToList() : null,
                Levels = f.Chambers.OrderBy(c => c.Ordinal).Select(RestoreLevel).ToList(),
            }).ToList(),
        };
    }

    private static SpiralAbyssLevel RestoreLevel(SpiralChamber chamber)
    {
        return new()
        {
            Index = chamber.Index,
            Star = chamber.Star,
            MaxStar = chamber.MaxStar,
            TopHalfFloorMonster = chamber.HasTopEnemies ? GetEnemies(chamber, 1) : null,
            BottomHalfFloorMonster = chamber.HasBottomEnemies ? GetEnemies(chamber, 2) : null,
            Battles = chamber.Battles.OrderBy(b => b.Ordinal).Select(b => new SpiralAbyssBattle
            {
                Index = b.Half,
                Timestamp = b.Battle.FinishedAt!.Value,
                SettleDateTime = b.SettleDateTime,
                Avatars = b.Battle.Avatars.OrderBy(a => a.Slot).Select(a => new SpiralAbyssAvatar
                {
                    Id = a.AvatarId,
                    Level = checked((int)a.Level),
                    Rarity = a.Rarity,
                    Icon = a.Icon,
                }).ToList(),
            }).ToList(),
        };
    }

    private static void AddRanks(SpiralSummary summary, SpiralRankKind kind, List<SpiralAbyssRank> ranks)
    {
        summary.Rankings.AddRange(ranks.Select((r, i) => new SpiralRank
        {
            Kind = kind, Ordinal = i, AvatarId = r.AvatarId, AvatarIcon = r.AvatarIcon, Rarity = r.Rarity, Value = r.Value,
        }));
    }

    private static List<SpiralAbyssRank> GetRanks(SpiralSummary summary, SpiralRankKind kind)
    {
        return summary.Rankings.Where(r => r.Kind == kind).OrderBy(r => r.Ordinal).Select(r => new SpiralAbyssRank
        {
            AvatarId = r.AvatarId, AvatarIcon = r.AvatarIcon, Rarity = r.Rarity, Value = r.Value,
        }).ToList();
    }

    private static void AddEnemies(SpiralChamber chamber, byte half, List<SpiralAbyssMonster>? enemies)
    {
        if (enemies is not null)
        {
            chamber.Enemies.AddRange(enemies.Select((e, i) => new SpiralEnemy
            {
                Half = half, Ordinal = i, Name = e.Name, Icon = e.Icon, Level = e.Level,
            }));
        }
    }

    private static List<SpiralAbyssMonster> GetEnemies(SpiralChamber chamber, byte half)
    {
        return chamber.Enemies.Where(e => e.Half == half).OrderBy(e => e.Ordinal)
            .Select(e => new SpiralAbyssMonster { Name = e.Name, Icon = e.Icon, Level = e.Level }).ToList();
    }
}
