// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Snap.Hutao.Server.Migrations;

/// <inheritdoc />
public partial class AddDesktopGachaBackups : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `desktop_gacha_items` (
                `UserId` int NOT NULL,
                `Uid` varchar(10) NOT NULL,
                `Id` bigint NOT NULL,
                `GachaType` int NOT NULL,
                `QueryType` int NOT NULL,
                `ItemId` int NOT NULL,
                `Time` datetime(6) NOT NULL,
                CONSTRAINT `PK_desktop_gacha_items` PRIMARY KEY (`UserId`, `Uid`, `Id`),
                CONSTRAINT `FK_desktop_gacha_items_AspNetUsers_UserId` FOREIGN KEY (`UserId`) REFERENCES `AspNetUsers` (`Id`) ON DELETE CASCADE
            ) CHARACTER SET utf8mb4;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TABLE IF EXISTS `desktop_gacha_items`;");
    }
}
