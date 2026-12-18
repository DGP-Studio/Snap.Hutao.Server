// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Snap.Hutao.Server.Migrations;

/// <summary>Retains the current create precondition even after deleting all archives.</summary>
public partial class AddAbyssCreateRevisions : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `abyss_create_revisions` (
                `UserId` int NOT NULL,
                `Revision` char(36) COLLATE ascii_general_ci NOT NULL,
                CONSTRAINT `PK_abyss_create_revisions` PRIMARY KEY (`UserId`),
                CONSTRAINT `FK_abyss_create_revisions_AspNetUsers_UserId` FOREIGN KEY (`UserId`) REFERENCES `AspNetUsers` (`Id`) ON DELETE CASCADE
            ) CHARACTER SET=utf8mb4;
            """, suppressTransaction: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TABLE IF EXISTS `abyss_create_revisions`;", suppressTransaction: true);
    }
}
