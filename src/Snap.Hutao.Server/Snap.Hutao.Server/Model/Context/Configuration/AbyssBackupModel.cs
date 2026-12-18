// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.Entity.AbyssBackup;
using Snap.Hutao.Server.Model.Entity.Passport;

namespace Snap.Hutao.Server.Model.Context.Configuration;

internal static class AbyssBackupModel
{
    public static void Configure(ModelBuilder model)
    {
        model.Entity<AbyssArchive>().HasOne<HutaoUser>().WithMany().HasForeignKey(x => x.UserId);
        model.Entity<AbyssCreateRevision>().HasOne<HutaoUser>().WithOne().HasForeignKey<AbyssCreateRevision>(x => x.UserId);
        model.Entity<AbyssRecord>().HasOne<AbyssArchive>().WithMany().HasForeignKey(x => x.ArchiveId);
        model.Entity<AbyssRecord>().HasOne(x => x.Spiral).WithOne().HasForeignKey<SpiralSummary>(x => x.RecordId);
        model.Entity<AbyssRecord>().HasOne(x => x.Theater).WithOne().HasForeignKey<TheaterSummary>(x => x.RecordId);
        model.Entity<AbyssRecord>().HasOne(x => x.Hard).WithOne().HasForeignKey<HardSummary>(x => x.RecordId);
        model.Entity<AbyssRecord>().HasMany(x => x.Battles).WithOne().HasForeignKey(x => x.RecordId);
        model.Entity<AbyssRecord>().HasMany(x => x.Extensions).WithOne().HasForeignKey(x => x.RecordId);
        model.Entity<AbyssBattle>().HasMany(x => x.Avatars).WithOne().HasForeignKey(x => x.BattleId);
        model.Entity<SpiralSummary>().HasMany(x => x.Rankings).WithOne().HasForeignKey(x => x.RecordId);
        model.Entity<SpiralSummary>().HasMany(x => x.Floors).WithOne().HasForeignKey(x => x.RecordId);
        model.Entity<SpiralFloor>().HasMany(x => x.Disorders).WithOne().HasForeignKey(x => x.FloorId);
        model.Entity<SpiralFloor>().HasMany(x => x.Chambers).WithOne().HasForeignKey(x => x.FloorId);
        model.Entity<SpiralChamber>().HasMany(x => x.Enemies).WithOne().HasForeignKey(x => x.ChamberId);
        model.Entity<SpiralChamber>().HasMany(x => x.Battles).WithOne().HasForeignKey(x => x.ChamberId);
        model.Entity<SpiralBattle>().HasOne(x => x.Battle).WithOne().HasForeignKey<SpiralBattle>(x => x.BattleId);
        model.Entity<TheaterSummary>().HasMany(x => x.Stats).WithOne().HasForeignKey(x => x.RecordId);
        model.Entity<TheaterSummary>().HasMany(x => x.Reserves).WithOne().HasForeignKey(x => x.RecordId);
        model.Entity<TheaterSummary>().HasMany(x => x.AvatarStats).WithOne().HasForeignKey(x => x.RecordId);
        model.Entity<TheaterSummary>().HasMany(x => x.Rounds).WithOne().HasForeignKey(x => x.RecordId);
        model.Entity<TheaterSummary>().HasMany(x => x.Cards).WithOne().HasForeignKey(x => x.RecordId);
        model.Entity<TheaterSummary>().HasMany(x => x.Effects).WithOne().HasForeignKey(x => x.RecordId);
        model.Entity<TheaterStat>().HasMany(x => x.Medals).WithOne().HasForeignKey(x => x.StatId);
        model.Entity<TheaterRound>().HasOne(x => x.Battle).WithOne().HasForeignKey<TheaterRound>(x => x.BattleId);
        model.Entity<TheaterRound>().HasMany(x => x.Enemies).WithOne().HasForeignKey(x => x.BattleId);
        model.Entity<TheaterRound>().HasMany(x => x.Buffs).WithOne().HasForeignKey(x => x.BattleId);
        model.Entity<TheaterRound>().HasMany(x => x.Splendours).WithOne().HasForeignKey(x => x.BattleId);
        model.Entity<TheaterRoundBuff>().HasOne(x => x.Card).WithMany().HasForeignKey(x => x.CardId);
        model.Entity<TheaterSplendour>().HasMany(x => x.Effects).WithOne().HasForeignKey(x => x.SplendourId);
        model.Entity<TheaterEffect>().HasMany(x => x.Links).WithOne().HasForeignKey(x => x.EffectId);
        model.Entity<TheaterSplendourEffect>().HasOne(x => x.Effect).WithMany().HasForeignKey(x => x.EffectId);
        model.Entity<HardSummary>().HasMany(x => x.Modes).WithOne().HasForeignKey(x => x.RecordId);
        model.Entity<HardSummary>().HasMany(x => x.Blings).WithOne().HasForeignKey(x => x.RecordId);
        model.Entity<HardMode>().HasMany(x => x.Challenges).WithOne().HasForeignKey(x => x.ModeId);
        model.Entity<HardBattle>().HasOne(x => x.Battle).WithOne().HasForeignKey<HardBattle>(x => x.BattleId);
        model.Entity<HardBattle>().HasOne(x => x.Monster).WithOne().HasForeignKey<HardMonster>(x => x.BattleId);
        model.Entity<HardBattle>().HasMany(x => x.BestAvatars).WithOne().HasForeignKey(x => x.BattleId);
        model.Entity<HardMonster>().HasMany(x => x.Descriptions).WithOne().HasForeignKey(x => x.BattleId);
        model.Entity<HardMonster>().HasMany(x => x.Tags).WithOne().HasForeignKey(x => x.BattleId);
    }
}
