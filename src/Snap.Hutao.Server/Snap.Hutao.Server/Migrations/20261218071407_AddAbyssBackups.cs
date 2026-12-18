// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Snap.Hutao.Server.Migrations;

/// <summary>Private, per-account combat history independent of public statistics.</summary>
public partial class AddAbyssBackups : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // MySQL commits DDL before EF records the migration. Create indexes with their tables.
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `abyss_archives` (
                `Id` bigint NOT NULL AUTO_INCREMENT,
                `UserId` int NOT NULL,
                `Uid` varchar(10) CHARACTER SET utf8mb4 NOT NULL,
                `Region` tinyint unsigned NOT NULL,
                `Revision` char(36) COLLATE ascii_general_ci NOT NULL,
                `SpiralRevision` char(36) COLLATE ascii_general_ci NOT NULL,
                `TheaterRevision` char(36) COLLATE ascii_general_ci NOT NULL,
                `HardRevision` char(36) COLLATE ascii_general_ci NOT NULL,
                `CreatedAt` datetime(6) NOT NULL,
                `UpdatedAt` datetime(6) NOT NULL,
                CONSTRAINT `PK_abyss_archives` PRIMARY KEY (`Id`),
                CONSTRAINT `FK_abyss_archives_AspNetUsers_UserId` FOREIGN KEY (`UserId`) REFERENCES `AspNetUsers` (`Id`) ON DELETE CASCADE,
                UNIQUE INDEX `IX_abyss_archives_UserId_Uid` (`UserId`, `Uid`)
            ) CHARACTER SET=utf8mb4;
            """, suppressTransaction: true);
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `abyss_records` (
                `Id` bigint NOT NULL AUTO_INCREMENT,
                `ArchiveId` bigint NOT NULL,
                `Kind` tinyint unsigned NOT NULL,
                `ScheduleId` int unsigned NOT NULL,
                `StartTime` bigint NOT NULL,
                `EndTime` bigint NOT NULL,
                `SchemaVersion` int NOT NULL,
                `ContentHash` varbinary(32) NOT NULL,
                `Revision` char(36) COLLATE ascii_general_ci NOT NULL,
                `CreatedAt` datetime(6) NOT NULL,
                `UpdatedAt` datetime(6) NOT NULL,
                CONSTRAINT `PK_abyss_records` PRIMARY KEY (`Id`),
                CONSTRAINT `FK_abyss_records_abyss_archives_ArchiveId` FOREIGN KEY (`ArchiveId`) REFERENCES `abyss_archives` (`Id`) ON DELETE CASCADE,
                UNIQUE INDEX `IX_abyss_records_ArchiveId_Kind_ScheduleId` (`ArchiveId`, `Kind`, `ScheduleId`),
                INDEX `IX_abyss_records_Kind_ScheduleId` (`Kind`, `ScheduleId`)
            ) CHARACTER SET=utf8mb4;
            """, suppressTransaction: true);
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `abyss_battles` (
                `Id` bigint NOT NULL AUTO_INCREMENT,
                `RecordId` bigint NOT NULL,
                `Ordinal` int NOT NULL,
                `FinishedAt` bigint NULL,
                `DurationSeconds` int NULL,
                CONSTRAINT `PK_abyss_battles` PRIMARY KEY (`Id`),
                CONSTRAINT `FK_abyss_battles_abyss_records_RecordId` FOREIGN KEY (`RecordId`) REFERENCES `abyss_records` (`Id`) ON DELETE CASCADE,
                UNIQUE INDEX `IX_abyss_battles_RecordId_Ordinal` (`RecordId`, `Ordinal`)
            ) CHARACTER SET=utf8mb4;
            """, suppressTransaction: true);
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `abyss_extensions` (
                `Id` bigint NOT NULL AUTO_INCREMENT,
                `RecordId` bigint NOT NULL,
                `Path` longtext CHARACTER SET utf8mb4 NOT NULL,
                `Value` text CHARACTER SET utf8mb4 NOT NULL,
                CONSTRAINT `PK_abyss_extensions` PRIMARY KEY (`Id`),
                CONSTRAINT `FK_abyss_extensions_abyss_records_RecordId` FOREIGN KEY (`RecordId`) REFERENCES `abyss_records` (`Id`) ON DELETE CASCADE,
                INDEX `IX_abyss_extensions_RecordId` (`RecordId`)
            ) CHARACTER SET=utf8mb4;
            """, suppressTransaction: true);
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `abyss_hard_summaries` (
                `RecordId` bigint NOT NULL,
                `IsValid` tinyint(1) NOT NULL,
                `Name` longtext CHARACTER SET utf8mb4 NOT NULL,
                `EndDateTime_Day` int NOT NULL,
                `EndDateTime_Hour` int NOT NULL,
                `EndDateTime_Minute` int NOT NULL,
                `EndDateTime_Month` int NOT NULL,
                `EndDateTime_Second` int NOT NULL,
                `EndDateTime_Year` int NOT NULL,
                `StartDateTime_Day` int NOT NULL,
                `StartDateTime_Hour` int NOT NULL,
                `StartDateTime_Minute` int NOT NULL,
                `StartDateTime_Month` int NOT NULL,
                `StartDateTime_Second` int NOT NULL,
                `StartDateTime_Year` int NOT NULL,
                CONSTRAINT `PK_abyss_hard_summaries` PRIMARY KEY (`RecordId`),
                CONSTRAINT `FK_abyss_hard_summaries_abyss_records_RecordId` FOREIGN KEY (`RecordId`) REFERENCES `abyss_records` (`Id`) ON DELETE CASCADE
            ) CHARACTER SET=utf8mb4;
            """, suppressTransaction: true);
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `abyss_spiral_summaries` (
                `RecordId` bigint NOT NULL,
                `TotalBattleTimes` int NOT NULL,
                `TotalWinTimes` int NOT NULL,
                `MaxFloor` longtext CHARACTER SET utf8mb4 NOT NULL,
                `TotalStar` int NOT NULL,
                `IsUnlock` tinyint(1) NOT NULL,
                `IsJustSkippedFloor` tinyint(1) NULL,
                `SkippedFloor` longtext CHARACTER SET utf8mb4 NULL,
                CONSTRAINT `PK_abyss_spiral_summaries` PRIMARY KEY (`RecordId`),
                CONSTRAINT `FK_abyss_spiral_summaries_abyss_records_RecordId` FOREIGN KEY (`RecordId`) REFERENCES `abyss_records` (`Id`) ON DELETE CASCADE
            ) CHARACTER SET=utf8mb4;
            """, suppressTransaction: true);
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `abyss_theater_summaries` (
                `RecordId` bigint NOT NULL,
                `ScheduleType` int NOT NULL,
                `HasData` tinyint(1) NOT NULL,
                `HasDetailData` tinyint(1) NOT NULL,
                `LineupLink` longtext CHARACTER SET utf8mb4 NULL,
                `TotalUseTime` int NOT NULL,
                `IsShowBattleStats` tinyint(1) NOT NULL,
                `EndDateTime_Day` int NOT NULL,
                `EndDateTime_Hour` int NOT NULL,
                `EndDateTime_Minute` int NOT NULL,
                `EndDateTime_Month` int NOT NULL,
                `EndDateTime_Second` int NOT NULL,
                `EndDateTime_Year` int NOT NULL,
                `StartDateTime_Day` int NOT NULL,
                `StartDateTime_Hour` int NOT NULL,
                `StartDateTime_Minute` int NOT NULL,
                `StartDateTime_Month` int NOT NULL,
                `StartDateTime_Second` int NOT NULL,
                `StartDateTime_Year` int NOT NULL,
                CONSTRAINT `PK_abyss_theater_summaries` PRIMARY KEY (`RecordId`),
                CONSTRAINT `FK_abyss_theater_summaries_abyss_records_RecordId` FOREIGN KEY (`RecordId`) REFERENCES `abyss_records` (`Id`) ON DELETE CASCADE
            ) CHARACTER SET=utf8mb4;
            """, suppressTransaction: true);
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `abyss_battle_avatars` (
                `BattleId` bigint NOT NULL,
                `Slot` int NOT NULL,
                `AvatarId` int unsigned NOT NULL,
                `Level` int unsigned NOT NULL,
                `Rarity` int NOT NULL,
                `Constellation` int NULL,
                `SourceType` int NULL,
                `Name` longtext CHARACTER SET utf8mb4 NULL,
                `Element` longtext CHARACTER SET utf8mb4 NULL,
                `Icon` longtext CHARACTER SET utf8mb4 NOT NULL,
                CONSTRAINT `PK_abyss_battle_avatars` PRIMARY KEY (`BattleId`, `Slot`),
                CONSTRAINT `FK_abyss_battle_avatars_abyss_battles_BattleId` FOREIGN KEY (`BattleId`) REFERENCES `abyss_battles` (`Id`) ON DELETE CASCADE,
                INDEX `IX_abyss_battle_avatars_AvatarId_BattleId` (`AvatarId`, `BattleId`)
            ) CHARACTER SET=utf8mb4;
            """, suppressTransaction: true);
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `abyss_hard_bling_avatars` (
                `RecordId` bigint NOT NULL,
                `Ordinal` int NOT NULL,
                `AvatarId` int unsigned NOT NULL,
                `Name` longtext CHARACTER SET utf8mb4 NOT NULL,
                `Element` longtext CHARACTER SET utf8mb4 NOT NULL,
                `Image` longtext CHARACTER SET utf8mb4 NOT NULL,
                `Rarity` int NOT NULL,
                `IsPlus` tinyint(1) NOT NULL,
                `SideIcon` longtext CHARACTER SET utf8mb4 NULL,
                CONSTRAINT `PK_abyss_hard_bling_avatars` PRIMARY KEY (`RecordId`, `Ordinal`),
                CONSTRAINT `FK_abyss_hard_bling_avatars_abyss_hard_summaries_RecordId` FOREIGN KEY (`RecordId`) REFERENCES `abyss_hard_summaries` (`RecordId`) ON DELETE CASCADE
            ) CHARACTER SET=utf8mb4;
            """, suppressTransaction: true);
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `abyss_hard_modes` (
                `Id` bigint NOT NULL AUTO_INCREMENT,
                `RecordId` bigint NOT NULL,
                `Multiplayer` tinyint(1) NOT NULL,
                `HasData` tinyint(1) NOT NULL,
                `Difficulty` int NULL,
                `BestSeconds` int NULL,
                `BestIcon` longtext CHARACTER SET utf8mb4 NULL,
                CONSTRAINT `PK_abyss_hard_modes` PRIMARY KEY (`Id`),
                CONSTRAINT `FK_abyss_hard_modes_abyss_hard_summaries_RecordId` FOREIGN KEY (`RecordId`) REFERENCES `abyss_hard_summaries` (`RecordId`) ON DELETE CASCADE,
                UNIQUE INDEX `IX_abyss_hard_modes_RecordId_Multiplayer` (`RecordId`, `Multiplayer`)
            ) CHARACTER SET=utf8mb4;
            """, suppressTransaction: true);
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `abyss_spiral_floors` (
                `Id` bigint NOT NULL AUTO_INCREMENT,
                `RecordId` bigint NOT NULL,
                `Ordinal` int NOT NULL,
                `Index` int unsigned NOT NULL,
                `Icon` longtext CHARACTER SET utf8mb4 NOT NULL,
                `IsUnlock` tinyint(1) NOT NULL,
                `SettleTime` bigint NOT NULL,
                `Star` int NOT NULL,
                `MaxStar` int NOT NULL,
                `HasDisorders` tinyint(1) NOT NULL,
                `SettleDateTime_Day` int NULL,
                `SettleDateTime_Hour` int NULL,
                `SettleDateTime_Minute` int NULL,
                `SettleDateTime_Month` int NULL,
                `SettleDateTime_Second` int NULL,
                `SettleDateTime_Year` int NULL,
                CONSTRAINT `PK_abyss_spiral_floors` PRIMARY KEY (`Id`),
                CONSTRAINT `FK_abyss_spiral_floors_abyss_spiral_summaries_RecordId` FOREIGN KEY (`RecordId`) REFERENCES `abyss_spiral_summaries` (`RecordId`) ON DELETE CASCADE,
                INDEX `IX_abyss_spiral_floors_RecordId` (`RecordId`)
            ) CHARACTER SET=utf8mb4;
            """, suppressTransaction: true);
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `abyss_spiral_rankings` (
                `RecordId` bigint NOT NULL,
                `Kind` tinyint unsigned NOT NULL,
                `Ordinal` int NOT NULL,
                `AvatarId` int unsigned NOT NULL,
                `AvatarIcon` longtext CHARACTER SET utf8mb4 NOT NULL,
                `Value` int NOT NULL,
                `Rarity` int NOT NULL,
                CONSTRAINT `PK_abyss_spiral_rankings` PRIMARY KEY (`RecordId`, `Kind`, `Ordinal`),
                CONSTRAINT `FK_abyss_spiral_rankings_abyss_spiral_summaries_RecordId` FOREIGN KEY (`RecordId`) REFERENCES `abyss_spiral_summaries` (`RecordId`) ON DELETE CASCADE
            ) CHARACTER SET=utf8mb4;
            """, suppressTransaction: true);
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `abyss_theater_avatar_stats` (
                `RecordId` bigint NOT NULL,
                `Kind` tinyint unsigned NOT NULL,
                `Ordinal` int NOT NULL,
                `AvatarId` int unsigned NOT NULL,
                `AvatarIcon` longtext CHARACTER SET utf8mb4 NOT NULL,
                `Value` longtext CHARACTER SET utf8mb4 NOT NULL,
                `NumericValue` bigint NULL,
                `Rarity` int NOT NULL,
                CONSTRAINT `PK_abyss_theater_avatar_stats` PRIMARY KEY (`RecordId`, `Kind`, `Ordinal`),
                CONSTRAINT `FK_abyss_theater_avatar_stats_abyss_theater_summaries_RecordId` FOREIGN KEY (`RecordId`) REFERENCES `abyss_theater_summaries` (`RecordId`) ON DELETE CASCADE
            ) CHARACTER SET=utf8mb4;
            """, suppressTransaction: true);
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `abyss_theater_buff_definitions` (
                `Id` bigint NOT NULL AUTO_INCREMENT,
                `RecordId` bigint NOT NULL,
                `BuffId` int unsigned NOT NULL,
                `Icon` longtext CHARACTER SET utf8mb4 NOT NULL,
                `Name` longtext CHARACTER SET utf8mb4 NOT NULL,
                `Description` longtext CHARACTER SET utf8mb4 NOT NULL,
                CONSTRAINT `PK_abyss_theater_buff_definitions` PRIMARY KEY (`Id`),
                CONSTRAINT `FK_abyss_theater_buff_definitions_abyss_theater_summaries_Recor~` FOREIGN KEY (`RecordId`) REFERENCES `abyss_theater_summaries` (`RecordId`) ON DELETE CASCADE,
                INDEX `IX_abyss_theater_buff_definitions_RecordId` (`RecordId`)
            ) CHARACTER SET=utf8mb4;
            """, suppressTransaction: true);
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `abyss_theater_effect_definitions` (
                `Id` bigint NOT NULL AUTO_INCREMENT,
                `RecordId` bigint NOT NULL,
                `Icon` longtext CHARACTER SET utf8mb4 NOT NULL,
                `Name` longtext CHARACTER SET utf8mb4 NOT NULL,
                `Description` longtext CHARACTER SET utf8mb4 NOT NULL,
                `HasLinks` tinyint(1) NOT NULL,
                CONSTRAINT `PK_abyss_theater_effect_definitions` PRIMARY KEY (`Id`),
                CONSTRAINT `FK_abyss_theater_effect_definitions_abyss_theater_summaries_Rec~` FOREIGN KEY (`RecordId`) REFERENCES `abyss_theater_summaries` (`RecordId`) ON DELETE CASCADE,
                INDEX `IX_abyss_theater_effect_definitions_RecordId` (`RecordId`)
            ) CHARACTER SET=utf8mb4;
            """, suppressTransaction: true);
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `abyss_theater_reserves` (
                `RecordId` bigint NOT NULL,
                `Ordinal` int NOT NULL,
                `AvatarId` int unsigned NOT NULL,
                `AvatarType` int NOT NULL,
                `Name` longtext CHARACTER SET utf8mb4 NOT NULL,
                `Element` longtext CHARACTER SET utf8mb4 NOT NULL,
                `Image` longtext CHARACTER SET utf8mb4 NOT NULL,
                `Level` int unsigned NOT NULL,
                `Rarity` int NOT NULL,
                CONSTRAINT `PK_abyss_theater_reserves` PRIMARY KEY (`RecordId`, `Ordinal`),
                CONSTRAINT `FK_abyss_theater_reserves_abyss_theater_summaries_RecordId` FOREIGN KEY (`RecordId`) REFERENCES `abyss_theater_summaries` (`RecordId`) ON DELETE CASCADE,
                INDEX `IX_abyss_theater_reserves_AvatarId_RecordId` (`AvatarId`, `RecordId`)
            ) CHARACTER SET=utf8mb4;
            """, suppressTransaction: true);
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `abyss_theater_rounds` (
                `BattleId` bigint NOT NULL,
                `RecordId` bigint NOT NULL,
                `Ordinal` int NOT NULL,
                `RoundId` int unsigned NOT NULL,
                `IsGetMedal` tinyint(1) NOT NULL,
                `IsTarot` tinyint(1) NULL,
                `TarotSerialNo` int NULL,
                `TotalLevel` int unsigned NOT NULL,
                `Description` longtext CHARACTER SET utf8mb4 NOT NULL,
                `FinishDateTime_Day` int NOT NULL,
                `FinishDateTime_Hour` int NOT NULL,
                `FinishDateTime_Minute` int NOT NULL,
                `FinishDateTime_Month` int NOT NULL,
                `FinishDateTime_Second` int NOT NULL,
                `FinishDateTime_Year` int NOT NULL,
                CONSTRAINT `PK_abyss_theater_rounds` PRIMARY KEY (`BattleId`),
                CONSTRAINT `FK_abyss_theater_rounds_abyss_battles_BattleId` FOREIGN KEY (`BattleId`) REFERENCES `abyss_battles` (`Id`) ON DELETE CASCADE,
                CONSTRAINT `FK_abyss_theater_rounds_abyss_theater_summaries_RecordId` FOREIGN KEY (`RecordId`) REFERENCES `abyss_theater_summaries` (`RecordId`) ON DELETE CASCADE,
                INDEX `IX_abyss_theater_rounds_RecordId` (`RecordId`)
            ) CHARACTER SET=utf8mb4;
            """, suppressTransaction: true);
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `abyss_theater_stats` (
                `Id` bigint NOT NULL AUTO_INCREMENT,
                `RecordId` bigint NOT NULL,
                `IsDetail` tinyint(1) NOT NULL,
                `DifficultyId` int NOT NULL,
                `MaxRoundId` int unsigned NOT NULL,
                `Heraldry` int NOT NULL,
                `MedalNum` int NOT NULL,
                `CoinNum` int NOT NULL,
                `AvatarBonusNum` int NOT NULL,
                `RentCnt` int NOT NULL,
                `TarotFinishedCnt` int NULL,
                CONSTRAINT `PK_abyss_theater_stats` PRIMARY KEY (`Id`),
                CONSTRAINT `FK_abyss_theater_stats_abyss_theater_summaries_RecordId` FOREIGN KEY (`RecordId`) REFERENCES `abyss_theater_summaries` (`RecordId`) ON DELETE CASCADE,
                UNIQUE INDEX `IX_abyss_theater_stats_RecordId_IsDetail` (`RecordId`, `IsDetail`)
            ) CHARACTER SET=utf8mb4;
            """, suppressTransaction: true);
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `abyss_hard_challenges` (
                `BattleId` bigint NOT NULL,
                `ModeId` bigint NOT NULL,
                `Ordinal` int NOT NULL,
                `Name` longtext CHARACTER SET utf8mb4 NOT NULL,
                CONSTRAINT `PK_abyss_hard_challenges` PRIMARY KEY (`BattleId`),
                CONSTRAINT `FK_abyss_hard_challenges_abyss_battles_BattleId` FOREIGN KEY (`BattleId`) REFERENCES `abyss_battles` (`Id`) ON DELETE CASCADE,
                CONSTRAINT `FK_abyss_hard_challenges_abyss_hard_modes_ModeId` FOREIGN KEY (`ModeId`) REFERENCES `abyss_hard_modes` (`Id`) ON DELETE CASCADE,
                INDEX `IX_abyss_hard_challenges_ModeId` (`ModeId`)
            ) CHARACTER SET=utf8mb4;
            """, suppressTransaction: true);
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `abyss_spiral_chambers` (
                `Id` bigint NOT NULL AUTO_INCREMENT,
                `FloorId` bigint NOT NULL,
                `Ordinal` int NOT NULL,
                `Index` int unsigned NOT NULL,
                `Star` int NOT NULL,
                `MaxStar` int NOT NULL,
                `HasTopEnemies` tinyint(1) NOT NULL,
                `HasBottomEnemies` tinyint(1) NOT NULL,
                CONSTRAINT `PK_abyss_spiral_chambers` PRIMARY KEY (`Id`),
                CONSTRAINT `FK_abyss_spiral_chambers_abyss_spiral_floors_FloorId` FOREIGN KEY (`FloorId`) REFERENCES `abyss_spiral_floors` (`Id`) ON DELETE CASCADE,
                INDEX `IX_abyss_spiral_chambers_FloorId` (`FloorId`)
            ) CHARACTER SET=utf8mb4;
            """, suppressTransaction: true);
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `abyss_spiral_disorders` (
                `FloorId` bigint NOT NULL,
                `Ordinal` int NOT NULL,
                `Description` longtext CHARACTER SET utf8mb4 NOT NULL,
                CONSTRAINT `PK_abyss_spiral_disorders` PRIMARY KEY (`FloorId`, `Ordinal`),
                CONSTRAINT `FK_abyss_spiral_disorders_abyss_spiral_floors_FloorId` FOREIGN KEY (`FloorId`) REFERENCES `abyss_spiral_floors` (`Id`) ON DELETE CASCADE
            ) CHARACTER SET=utf8mb4;
            """, suppressTransaction: true);
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `abyss_theater_effect_links` (
                `EffectId` bigint NOT NULL,
                `LinkKey` int unsigned NOT NULL,
                `LinkId` int unsigned NOT NULL,
                `Name` longtext CHARACTER SET utf8mb4 NOT NULL,
                `Description` longtext CHARACTER SET utf8mb4 NOT NULL,
                CONSTRAINT `PK_abyss_theater_effect_links` PRIMARY KEY (`EffectId`, `LinkKey`),
                CONSTRAINT `FK_abyss_theater_effect_links_abyss_theater_effect_definitions_~` FOREIGN KEY (`EffectId`) REFERENCES `abyss_theater_effect_definitions` (`Id`) ON DELETE CASCADE
            ) CHARACTER SET=utf8mb4;
            """, suppressTransaction: true);
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `abyss_theater_enemies` (
                `BattleId` bigint NOT NULL,
                `Ordinal` int NOT NULL,
                `Name` longtext CHARACTER SET utf8mb4 NOT NULL,
                `Icon` longtext CHARACTER SET utf8mb4 NOT NULL,
                `Level` int unsigned NOT NULL,
                CONSTRAINT `PK_abyss_theater_enemies` PRIMARY KEY (`BattleId`, `Ordinal`),
                CONSTRAINT `FK_abyss_theater_enemies_abyss_theater_rounds_BattleId` FOREIGN KEY (`BattleId`) REFERENCES `abyss_theater_rounds` (`BattleId`) ON DELETE CASCADE
            ) CHARACTER SET=utf8mb4;
            """, suppressTransaction: true);
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `abyss_theater_round_buffs` (
                `BattleId` bigint NOT NULL,
                `IsChoice` tinyint(1) NOT NULL,
                `Ordinal` int NOT NULL,
                `CardId` bigint NOT NULL,
                `IsEnhanced` tinyint(1) NOT NULL,
                CONSTRAINT `PK_abyss_theater_round_buffs` PRIMARY KEY (`BattleId`, `IsChoice`, `Ordinal`),
                CONSTRAINT `FK_abyss_theater_round_buffs_abyss_theater_buff_definitions_Car~` FOREIGN KEY (`CardId`) REFERENCES `abyss_theater_buff_definitions` (`Id`) ON DELETE CASCADE,
                CONSTRAINT `FK_abyss_theater_round_buffs_abyss_theater_rounds_BattleId` FOREIGN KEY (`BattleId`) REFERENCES `abyss_theater_rounds` (`BattleId`) ON DELETE CASCADE,
                INDEX `IX_abyss_theater_round_buffs_CardId` (`CardId`)
            ) CHARACTER SET=utf8mb4;
            """, suppressTransaction: true);
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `abyss_theater_splendours` (
                `Id` bigint NOT NULL AUTO_INCREMENT,
                `BattleId` bigint NOT NULL,
                `Ordinal` int NOT NULL,
                `Name` longtext CHARACTER SET utf8mb4 NOT NULL,
                `Icon` longtext CHARACTER SET utf8mb4 NOT NULL,
                `Level` int NOT NULL,
                CONSTRAINT `PK_abyss_theater_splendours` PRIMARY KEY (`Id`),
                CONSTRAINT `FK_abyss_theater_splendours_abyss_theater_rounds_BattleId` FOREIGN KEY (`BattleId`) REFERENCES `abyss_theater_rounds` (`BattleId`) ON DELETE CASCADE,
                INDEX `IX_abyss_theater_splendours_BattleId` (`BattleId`)
            ) CHARACTER SET=utf8mb4;
            """, suppressTransaction: true);
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `abyss_theater_medals` (
                `StatId` bigint NOT NULL,
                `Ordinal` int NOT NULL,
                `RoundId` int NOT NULL,
                CONSTRAINT `PK_abyss_theater_medals` PRIMARY KEY (`StatId`, `Ordinal`),
                CONSTRAINT `FK_abyss_theater_medals_abyss_theater_stats_StatId` FOREIGN KEY (`StatId`) REFERENCES `abyss_theater_stats` (`Id`) ON DELETE CASCADE
            ) CHARACTER SET=utf8mb4;
            """, suppressTransaction: true);
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `abyss_hard_best_avatars` (
                `BattleId` bigint NOT NULL,
                `Ordinal` int NOT NULL,
                `AvatarId` int unsigned NOT NULL,
                `SideIcon` longtext CHARACTER SET utf8mb4 NOT NULL,
                `DamageValue` int NOT NULL,
                `DamageType` int NOT NULL,
                CONSTRAINT `PK_abyss_hard_best_avatars` PRIMARY KEY (`BattleId`, `Ordinal`),
                CONSTRAINT `FK_abyss_hard_best_avatars_abyss_hard_challenges_BattleId` FOREIGN KEY (`BattleId`) REFERENCES `abyss_hard_challenges` (`BattleId`) ON DELETE CASCADE
            ) CHARACTER SET=utf8mb4;
            """, suppressTransaction: true);
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `abyss_hard_monsters` (
                `BattleId` bigint NOT NULL,
                `MonsterId` int unsigned NOT NULL,
                `Name` longtext CHARACTER SET utf8mb4 NOT NULL,
                `Level` int unsigned NOT NULL,
                `Icon` longtext CHARACTER SET utf8mb4 NOT NULL,
                CONSTRAINT `PK_abyss_hard_monsters` PRIMARY KEY (`BattleId`),
                CONSTRAINT `FK_abyss_hard_monsters_abyss_hard_challenges_BattleId` FOREIGN KEY (`BattleId`) REFERENCES `abyss_hard_challenges` (`BattleId`) ON DELETE CASCADE,
                INDEX `IX_abyss_hard_monsters_MonsterId_BattleId` (`MonsterId`, `BattleId`)
            ) CHARACTER SET=utf8mb4;
            """, suppressTransaction: true);
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `abyss_spiral_battles` (
                `BattleId` bigint NOT NULL,
                `ChamberId` bigint NOT NULL,
                `Ordinal` int NOT NULL,
                `Half` int NOT NULL,
                `SettleDateTime_Day` int NULL,
                `SettleDateTime_Hour` int NULL,
                `SettleDateTime_Minute` int NULL,
                `SettleDateTime_Month` int NULL,
                `SettleDateTime_Second` int NULL,
                `SettleDateTime_Year` int NULL,
                CONSTRAINT `PK_abyss_spiral_battles` PRIMARY KEY (`BattleId`),
                CONSTRAINT `FK_abyss_spiral_battles_abyss_battles_BattleId` FOREIGN KEY (`BattleId`) REFERENCES `abyss_battles` (`Id`) ON DELETE CASCADE,
                CONSTRAINT `FK_abyss_spiral_battles_abyss_spiral_chambers_ChamberId` FOREIGN KEY (`ChamberId`) REFERENCES `abyss_spiral_chambers` (`Id`) ON DELETE CASCADE,
                INDEX `IX_abyss_spiral_battles_ChamberId` (`ChamberId`)
            ) CHARACTER SET=utf8mb4;
            """, suppressTransaction: true);
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `abyss_spiral_enemies` (
                `ChamberId` bigint NOT NULL,
                `Half` tinyint unsigned NOT NULL,
                `Ordinal` int NOT NULL,
                `Name` longtext CHARACTER SET utf8mb4 NOT NULL,
                `Icon` longtext CHARACTER SET utf8mb4 NOT NULL,
                `Level` int NOT NULL,
                CONSTRAINT `PK_abyss_spiral_enemies` PRIMARY KEY (`ChamberId`, `Half`, `Ordinal`),
                CONSTRAINT `FK_abyss_spiral_enemies_abyss_spiral_chambers_ChamberId` FOREIGN KEY (`ChamberId`) REFERENCES `abyss_spiral_chambers` (`Id`) ON DELETE CASCADE
            ) CHARACTER SET=utf8mb4;
            """, suppressTransaction: true);
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `abyss_theater_splendour_effects` (
                `SplendourId` bigint NOT NULL,
                `Ordinal` int NOT NULL,
                `EffectId` bigint NOT NULL,
                CONSTRAINT `PK_abyss_theater_splendour_effects` PRIMARY KEY (`SplendourId`, `Ordinal`),
                CONSTRAINT `FK_abyss_theater_splendour_effects_abyss_theater_effect_definit~` FOREIGN KEY (`EffectId`) REFERENCES `abyss_theater_effect_definitions` (`Id`) ON DELETE CASCADE,
                CONSTRAINT `FK_abyss_theater_splendour_effects_abyss_theater_splendours_Spl~` FOREIGN KEY (`SplendourId`) REFERENCES `abyss_theater_splendours` (`Id`) ON DELETE CASCADE,
                INDEX `IX_abyss_theater_splendour_effects_EffectId` (`EffectId`)
            ) CHARACTER SET=utf8mb4;
            """, suppressTransaction: true);
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `abyss_hard_monster_descriptions` (
                `BattleId` bigint NOT NULL,
                `Ordinal` int NOT NULL,
                `Description` longtext CHARACTER SET utf8mb4 NOT NULL,
                CONSTRAINT `PK_abyss_hard_monster_descriptions` PRIMARY KEY (`BattleId`, `Ordinal`),
                CONSTRAINT `FK_abyss_hard_monster_descriptions_abyss_hard_monsters_BattleId` FOREIGN KEY (`BattleId`) REFERENCES `abyss_hard_monsters` (`BattleId`) ON DELETE CASCADE
            ) CHARACTER SET=utf8mb4;
            """, suppressTransaction: true);
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `abyss_hard_monster_tags` (
                `BattleId` bigint NOT NULL,
                `Ordinal` int NOT NULL,
                `Type` int NOT NULL,
                `Description` longtext CHARACTER SET utf8mb4 NOT NULL,
                CONSTRAINT `PK_abyss_hard_monster_tags` PRIMARY KEY (`BattleId`, `Ordinal`),
                CONSTRAINT `FK_abyss_hard_monster_tags_abyss_hard_monsters_BattleId` FOREIGN KEY (`BattleId`) REFERENCES `abyss_hard_monsters` (`BattleId`) ON DELETE CASCADE
            ) CHARACTER SET=utf8mb4;
            """, suppressTransaction: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TABLE IF EXISTS `abyss_hard_monster_tags`;", suppressTransaction: true);
        migrationBuilder.Sql("DROP TABLE IF EXISTS `abyss_hard_monster_descriptions`;", suppressTransaction: true);
        migrationBuilder.Sql("DROP TABLE IF EXISTS `abyss_theater_splendour_effects`;", suppressTransaction: true);
        migrationBuilder.Sql("DROP TABLE IF EXISTS `abyss_spiral_enemies`;", suppressTransaction: true);
        migrationBuilder.Sql("DROP TABLE IF EXISTS `abyss_spiral_battles`;", suppressTransaction: true);
        migrationBuilder.Sql("DROP TABLE IF EXISTS `abyss_hard_monsters`;", suppressTransaction: true);
        migrationBuilder.Sql("DROP TABLE IF EXISTS `abyss_hard_best_avatars`;", suppressTransaction: true);
        migrationBuilder.Sql("DROP TABLE IF EXISTS `abyss_theater_medals`;", suppressTransaction: true);
        migrationBuilder.Sql("DROP TABLE IF EXISTS `abyss_theater_splendours`;", suppressTransaction: true);
        migrationBuilder.Sql("DROP TABLE IF EXISTS `abyss_theater_round_buffs`;", suppressTransaction: true);
        migrationBuilder.Sql("DROP TABLE IF EXISTS `abyss_theater_enemies`;", suppressTransaction: true);
        migrationBuilder.Sql("DROP TABLE IF EXISTS `abyss_theater_effect_links`;", suppressTransaction: true);
        migrationBuilder.Sql("DROP TABLE IF EXISTS `abyss_spiral_disorders`;", suppressTransaction: true);
        migrationBuilder.Sql("DROP TABLE IF EXISTS `abyss_spiral_chambers`;", suppressTransaction: true);
        migrationBuilder.Sql("DROP TABLE IF EXISTS `abyss_hard_challenges`;", suppressTransaction: true);
        migrationBuilder.Sql("DROP TABLE IF EXISTS `abyss_theater_stats`;", suppressTransaction: true);
        migrationBuilder.Sql("DROP TABLE IF EXISTS `abyss_theater_rounds`;", suppressTransaction: true);
        migrationBuilder.Sql("DROP TABLE IF EXISTS `abyss_theater_reserves`;", suppressTransaction: true);
        migrationBuilder.Sql("DROP TABLE IF EXISTS `abyss_theater_effect_definitions`;", suppressTransaction: true);
        migrationBuilder.Sql("DROP TABLE IF EXISTS `abyss_theater_buff_definitions`;", suppressTransaction: true);
        migrationBuilder.Sql("DROP TABLE IF EXISTS `abyss_theater_avatar_stats`;", suppressTransaction: true);
        migrationBuilder.Sql("DROP TABLE IF EXISTS `abyss_spiral_rankings`;", suppressTransaction: true);
        migrationBuilder.Sql("DROP TABLE IF EXISTS `abyss_spiral_floors`;", suppressTransaction: true);
        migrationBuilder.Sql("DROP TABLE IF EXISTS `abyss_hard_modes`;", suppressTransaction: true);
        migrationBuilder.Sql("DROP TABLE IF EXISTS `abyss_hard_bling_avatars`;", suppressTransaction: true);
        migrationBuilder.Sql("DROP TABLE IF EXISTS `abyss_battle_avatars`;", suppressTransaction: true);
        migrationBuilder.Sql("DROP TABLE IF EXISTS `abyss_theater_summaries`;", suppressTransaction: true);
        migrationBuilder.Sql("DROP TABLE IF EXISTS `abyss_spiral_summaries`;", suppressTransaction: true);
        migrationBuilder.Sql("DROP TABLE IF EXISTS `abyss_hard_summaries`;", suppressTransaction: true);
        migrationBuilder.Sql("DROP TABLE IF EXISTS `abyss_extensions`;", suppressTransaction: true);
        migrationBuilder.Sql("DROP TABLE IF EXISTS `abyss_battles`;", suppressTransaction: true);
        migrationBuilder.Sql("DROP TABLE IF EXISTS `abyss_records`;", suppressTransaction: true);
        migrationBuilder.Sql("DROP TABLE IF EXISTS `abyss_archives`;", suppressTransaction: true);
    }
}
