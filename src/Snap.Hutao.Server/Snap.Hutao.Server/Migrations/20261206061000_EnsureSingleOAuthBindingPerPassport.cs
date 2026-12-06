// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Snap.Hutao.Server.Migrations;

/// <inheritdoc />
public partial class EnsureSingleOAuthBindingPerPassport : Migration
{
    private const string IndexName = "IX_OAuthBindIdentities_ProviderKind_UserId";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ExecuteIfIndex(migrationBuilder, $"ADD UNIQUE INDEX `{IndexName}` (`ProviderKind`, `UserId`)", exists: false);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ExecuteIfIndex(migrationBuilder, $"DROP INDEX `{IndexName}`", exists: true);
    }

    private static void ExecuteIfIndex(MigrationBuilder migrationBuilder, string alterTable, bool exists)
    {
        // MySQL may commit the index change before EF records the migration.
        string condition = exists ? "EXISTS" : "NOT EXISTS";
        migrationBuilder.Sql($"""
            SET @hutao_passport_oauth_sql = IF({condition} (
                SELECT 1 FROM `information_schema`.`STATISTICS`
                WHERE `TABLE_SCHEMA` = DATABASE() AND `TABLE_NAME` = 'OAuthBindIdentities' AND `INDEX_NAME` = '{IndexName}'
            ), 'ALTER TABLE `OAuthBindIdentities` {alterTable}', 'SELECT 1');
            PREPARE hutao_passport_oauth_stmt FROM @hutao_passport_oauth_sql;
            EXECUTE hutao_passport_oauth_stmt;
            DEALLOCATE PREPARE hutao_passport_oauth_stmt;
            """, suppressTransaction: true);
    }
}
