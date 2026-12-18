// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Snap.Hutao.Server.Migrations;

/// <summary>Stores the maintainer override for web Discord registration.</summary>
public partial class AddWebDiscordSettings : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // MySQL can commit DDL before EF writes the migration history.
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `web_discord_settings` (
                `Id` int NOT NULL PRIMARY KEY,
                `Revision` char(36) NOT NULL,
                `Enabled` tinyint(1) NULL
            ) CHARACTER SET utf8mb4;
            """, suppressTransaction: true);
        migrationBuilder.Sql("""
            INSERT INTO `web_discord_settings` (`Id`, `Revision`)
            VALUES (1, '00000000-0000-0000-0000-000000000000')
            ON DUPLICATE KEY UPDATE `Id` = `Id`;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TABLE IF EXISTS `web_discord_settings`;", suppressTransaction: true);
    }
}
