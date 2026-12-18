// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.AbyssBackup;
using Snap.Hutao.Server.Model.AbyssBackup.Payload;
using Snap.Hutao.Server.Model.Entity.AbyssBackup;

namespace Snap.Hutao.Server.Service.AbyssBackup;

internal static class TheaterMapper
{
    public static void Store(AbyssRecord record, RoleCombatData source)
    {
        if (source.Schedule.ScheduleId != record.ScheduleId || !source.HasData)
        {
            throw new JsonException();
        }

        record.StartTime = source.Schedule.StartTime;
        record.EndTime = source.Schedule.EndTime;
        RoleCombatDetail detail = source.Detail;
        RoleCombatFightStatistics fight = detail.FightStatisic;
        TheaterSummary summary = new()
        {
            ScheduleType = source.Schedule.ScheduleType,
            StartDateTime = source.Schedule.StartDateTime,
            EndDateTime = source.Schedule.EndDateTime,
            HasData = source.HasData,
            HasDetailData = source.HasDetailData,
            LineupLink = detail.LineupLink,
            TotalUseTime = fight.TotalUseTime,
            IsShowBattleStats = fight.IsShowBattleStats,
            Stats = [StoreStat(source.Stat, false)],
            Reserves = detail.BackupAvatars.Select((a, i) => new TheaterReserve
            {
                Ordinal = i, AvatarId = a.AvatarId, AvatarType = a.AvatarType, Name = a.Name,
                Element = a.Element, Image = a.Image, Level = a.Level, Rarity = a.Rarity,
            }).ToList(),
        };
        record.Theater = summary;
        if (detail.DetailStat is not null)
        {
            summary.Stats.Add(StoreStat(detail.DetailStat, true));
        }

        AddMetric(summary, TheaterMetric.MaxDefeat, fight.MaxDefeatAvatar);
        AddMetric(summary, TheaterMetric.MaxDamage, fight.MaxDamageAvatar);
        AddMetric(summary, TheaterMetric.MaxTakeDamage, fight.MaxTakeDamageAvatar);
        AddMetric(summary, TheaterMetric.CoinConsumed, fight.TotalCoinConsumed);
        for (int i = 0; i < fight.ShortestAvatarList.Count; i++)
        {
            AddMetric(summary, TheaterMetric.Shortest, fight.ShortestAvatarList[i], i);
        }

        // Definitions are private to this record. RoundId alone is not unique for special rounds.
        Dictionary<RoleCombatBuff, TheaterCard> cards = [];
        Dictionary<string, TheaterEffect> effects = new(StringComparer.Ordinal);
        foreach (RoleCombatRoundData item in detail.RoundsData)
        {
            AbyssBattle battle = new()
            {
                Ordinal = record.Battles.Count,
                FinishedAt = item.FinishTime,
                Avatars = item.Avatars.Select((a, slot) => new BattleAvatar
                {
                    Slot = slot, AvatarId = a.AvatarId, SourceType = a.AvatarType, Name = a.Name,
                    Element = a.Element, Icon = a.Image, Level = a.Level, Rarity = a.Rarity,
                }).ToList(),
            };
            record.Battles.Add(battle);
            TheaterRound round = new()
            {
                Ordinal = summary.Rounds.Count,
                Battle = battle,
                RoundId = item.RoundId,
                IsGetMedal = item.IsGetMedal,
                FinishDateTime = item.FinishDateTime,
                IsTarot = item.IsTarot,
                TarotSerialNo = item.TarotSerialNo,
                TotalLevel = item.SplendourBuff.Summary.TotalLevel,
                Description = item.SplendourBuff.Summary.Desc,
                Enemies = item.Enemies.Select((e, i) => new TheaterEnemy { Ordinal = i, Name = e.Name, Level = e.Level, Icon = e.Icon }).ToList(),
            };
            summary.Rounds.Add(round);
            AddCards(cards, round, item.ChoiceCards, true);
            AddCards(cards, round, item.Buffs, false);
            foreach (RoleCombatSplendourBuff buff in item.SplendourBuff.Buffs)
            {
                TheaterSplendour splendour = new() { Ordinal = round.Splendours.Count, Icon = buff.Icon, Name = buff.Name, Level = buff.Level };
                round.Splendours.Add(splendour);
                foreach (RoleCombatSplendourBuffLevelEffect effect in buff.LevelEffect)
                {
                    if (effect.Links is not null && effect.Links.Values.Any(link => link is null))
                    {
                        throw new JsonException();
                    }

                    string key = AbyssPayload.CanonicalKey(effect);
                    if (!effects.TryGetValue(key, out TheaterEffect? definition))
                    {
                        definition = new()
                        {
                            Icon = effect.Icon,
                            Name = effect.Name,
                            Description = effect.Desc,
                            HasLinks = effect.Links is not null,
                            Links = effect.Links?.Select(pair => new TheaterLink
                            {
                                LinkKey = pair.Key, LinkId = pair.Value.Id, Name = pair.Value.Name, Description = pair.Value.Desc,
                            }).ToList() ?? [],
                        };
                        effects.Add(key, definition);
                    }

                    splendour.Effects.Add(new() { Ordinal = splendour.Effects.Count, Effect = definition });
                }
            }
        }

        summary.Cards.AddRange(cards.Values);
        summary.Effects.AddRange(effects.Values);
    }

    public static RoleCombatData Restore(AbyssRecord record)
    {
        TheaterSummary summary = record.Theater!;
        TheaterStat? detailed = summary.Stats.SingleOrDefault(s => s.IsDetail);
        return new()
        {
            HasData = summary.HasData,
            HasDetailData = summary.HasDetailData,
            Schedule = new()
            {
                ScheduleId = record.ScheduleId,
                ScheduleType = summary.ScheduleType,
                StartTime = record.StartTime,
                EndTime = record.EndTime,
                StartDateTime = summary.StartDateTime,
                EndDateTime = summary.EndDateTime,
            },
            Stat = RestoreStat(summary.Stats.Single(s => !s.IsDetail)),
            Detail = new()
            {
                DetailStat = detailed is null ? null : RestoreStat(detailed),
                LineupLink = summary.LineupLink,
                BackupAvatars = summary.Reserves.OrderBy(a => a.Ordinal).Select(a => new RoleCombatAvatar
                {
                    AvatarId = a.AvatarId, AvatarType = a.AvatarType, Name = a.Name, Element = a.Element,
                    Image = a.Image, Level = a.Level, Rarity = a.Rarity,
                }).ToList(),
                FightStatisic = new()
                {
                    MaxDefeatAvatar = GetMetrics(summary, TheaterMetric.MaxDefeat).SingleOrDefault(),
                    MaxDamageAvatar = GetMetrics(summary, TheaterMetric.MaxDamage).SingleOrDefault(),
                    MaxTakeDamageAvatar = GetMetrics(summary, TheaterMetric.MaxTakeDamage).SingleOrDefault(),
                    TotalCoinConsumed = GetMetrics(summary, TheaterMetric.CoinConsumed).SingleOrDefault(),
                    ShortestAvatarList = GetMetrics(summary, TheaterMetric.Shortest),
                    TotalUseTime = summary.TotalUseTime,
                    IsShowBattleStats = summary.IsShowBattleStats,
                },
                RoundsData = summary.Rounds.OrderBy(r => r.Ordinal).Select(RestoreRound).ToList(),
            },
        };
    }

    private static RoleCombatRoundData RestoreRound(TheaterRound round)
    {
        return new()
        {
            RoundId = round.RoundId,
            IsGetMedal = round.IsGetMedal,
            FinishTime = round.Battle.FinishedAt!.Value,
            FinishDateTime = round.FinishDateTime,
            IsTarot = round.IsTarot,
            TarotSerialNo = round.TarotSerialNo,
            Avatars = round.Battle.Avatars.OrderBy(a => a.Slot).Select(a => new RoleCombatAvatar
            {
                AvatarId = a.AvatarId, AvatarType = a.SourceType!.Value, Name = a.Name!, Element = a.Element!,
                Image = a.Icon, Level = a.Level, Rarity = a.Rarity,
            }).ToList(),
            ChoiceCards = GetCards(round, true),
            Buffs = GetCards(round, false),
            Enemies = round.Enemies.OrderBy(e => e.Ordinal).Select(e => new RoleCombatEnemy { Name = e.Name, Icon = e.Icon, Level = e.Level }).ToList(),
            SplendourBuff = new()
            {
                Summary = new() { TotalLevel = round.TotalLevel, Desc = round.Description },
                Buffs = round.Splendours.OrderBy(s => s.Ordinal).Select(s => new RoleCombatSplendourBuff
                {
                    Name = s.Name,
                    Icon = s.Icon,
                    Level = s.Level,
                    LevelEffect = s.Effects.OrderBy(e => e.Ordinal).Select(e => new RoleCombatSplendourBuffLevelEffect
                    {
                        Name = e.Effect.Name,
                        Icon = e.Effect.Icon,
                        Desc = e.Effect.Description,
                        Links = e.Effect.HasLinks ? e.Effect.Links.ToDictionary(l => l.LinkKey, l => new RoleCombatSplendourBuffLink
                        {
                            Id = l.LinkId, Name = l.Name, Desc = l.Description,
                        }) : null,
                    }).ToList(),
                }).ToList(),
            },
        };
    }

    private static void AddCards(Dictionary<RoleCombatBuff, TheaterCard> cards, TheaterRound round, List<RoleCombatBuff> buffs, bool choice)
    {
        for (int i = 0; i < buffs.Count; i++)
        {
            RoleCombatBuff buff = buffs[i];
            RoleCombatBuff key = buff with { IsEnhanced = false };
            if (!cards.TryGetValue(key, out TheaterCard? card))
            {
                card = new() { BuffId = buff.Id, Icon = buff.Icon, Name = buff.Name, Description = buff.Desc };
                cards.Add(key, card);
            }

            round.Buffs.Add(new() { Ordinal = i, IsChoice = choice, Card = card, IsEnhanced = buff.IsEnhanced });
        }
    }

    private static List<RoleCombatBuff> GetCards(TheaterRound round, bool choice)
    {
        return round.Buffs.Where(b => b.IsChoice == choice).OrderBy(b => b.Ordinal).Select(b => new RoleCombatBuff
        {
            Id = b.Card.BuffId, Name = b.Card.Name, Icon = b.Card.Icon, Desc = b.Card.Description, IsEnhanced = b.IsEnhanced,
        }).ToList();
    }

    private static void AddMetric(TheaterSummary summary, TheaterMetric kind, RoleCombatAvatarStatistics? item, int ordinal = 0)
    {
        if (item is not null)
        {
            summary.AvatarStats.Add(new()
            {
                Kind = kind,
                Ordinal = ordinal,
                AvatarId = item.AvatarId,
                AvatarIcon = item.AvatarIcon,
                Value = item.Value,
                NumericValue = long.TryParse(item.Value, System.Globalization.CultureInfo.InvariantCulture, out long value) ? value : null,
                Rarity = item.Rarity,
            });
        }
    }

    private static List<RoleCombatAvatarStatistics> GetMetrics(TheaterSummary summary, TheaterMetric kind)
    {
        return summary.AvatarStats.Where(a => a.Kind == kind).OrderBy(a => a.Ordinal).Select(a => new RoleCombatAvatarStatistics
        {
            AvatarId = a.AvatarId, AvatarIcon = a.AvatarIcon, Value = a.Value, Rarity = a.Rarity,
        }).ToList();
    }

    private static TheaterStat StoreStat(RoleCombatStat stat, bool detail)
    {
        return new()
        {
            IsDetail = detail,
            DifficultyId = stat.DifficultyId,
            MaxRoundId = stat.MaxRoundId,
            Heraldry = stat.Heraldry,
            MedalNum = stat.MedalNum,
            CoinNum = stat.CoinNum,
            AvatarBonusNum = stat.AvatarBonusNum,
            RentCnt = stat.RentCnt,
            TarotFinishedCnt = stat.TarotFinishedCnt,
            Medals = stat.GetMedalRoundList.Select((id, i) => new TheaterMedal { Ordinal = i, RoundId = id }).ToList(),
        };
    }

    private static RoleCombatStat RestoreStat(TheaterStat stat)
    {
        return new()
        {
            DifficultyId = stat.DifficultyId,
            MaxRoundId = stat.MaxRoundId,
            Heraldry = stat.Heraldry,
            MedalNum = stat.MedalNum,
            CoinNum = stat.CoinNum,
            AvatarBonusNum = stat.AvatarBonusNum,
            RentCnt = stat.RentCnt,
            TarotFinishedCnt = stat.TarotFinishedCnt,
            GetMedalRoundList = stat.Medals.OrderBy(m => m.Ordinal).Select(m => m.RoundId).ToList(),
        };
    }
}
