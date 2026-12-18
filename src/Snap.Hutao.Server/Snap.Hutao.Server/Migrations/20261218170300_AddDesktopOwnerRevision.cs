// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Snap.Hutao.Server.Migrations;

/// <inheritdoc />
public partial class AddDesktopOwnerRevision : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // A constant default keeps inserts by older instances working during the rollout.
        AlterColumn(migrationBuilder, add: true);
        migrationBuilder.Sql("""
            UPDATE `desktop_applications` SET `OwnerRevision` = UUID()
            WHERE `OwnerRevision` = '00000000-0000-0000-0000-000000000000';
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        AlterColumn(migrationBuilder, add: false);
    }

    private static void AlterColumn(MigrationBuilder migrationBuilder, bool add)
    {
        // MySQL may commit the DDL before EF records the migration.
        string condition = add ? "NOT EXISTS" : "EXISTS";
        string operation = add
            ? "ADD COLUMN `OwnerRevision` char(36) COLLATE ascii_general_ci NOT NULL DEFAULT ''00000000-0000-0000-0000-000000000000''"
            : "DROP COLUMN `OwnerRevision`";
        migrationBuilder.Sql($"""
            SET @hutao_owner_sql = IF({condition}(
                SELECT 1 FROM `information_schema`.`COLUMNS`
                WHERE `TABLE_SCHEMA` = DATABASE() AND `TABLE_NAME` = 'desktop_applications' AND `COLUMN_NAME` = 'OwnerRevision'
            ), 'ALTER TABLE `desktop_applications` {operation}', 'DO 0');
            PREPARE hutao_owner_stmt FROM @hutao_owner_sql;
            EXECUTE hutao_owner_stmt;
            DEALLOCATE PREPARE hutao_owner_stmt;
            """, suppressTransaction: true);
    }
}
