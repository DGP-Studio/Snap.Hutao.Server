// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Snap.Hutao.Server.Migrations;

/// <inheritdoc />
public partial class EnsureUniqueOAuthProviderIdentity : Migration
{
    private const string IndexName = "IX_OAuthBindIdentities_ProviderKind_ProviderId";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ExecuteIfIndex(migrationBuilder, $"""
            ALTER TABLE `OAuthBindIdentities`
                MODIFY COLUMN `ProviderId` varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
                ADD UNIQUE INDEX `{IndexName}` (`ProviderKind`, `ProviderId`)
            """, exists: false);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ExecuteIfIndex(migrationBuilder, $"""
            ALTER TABLE `OAuthBindIdentities`
                DROP INDEX `{IndexName}`,
                MODIFY COLUMN `ProviderId` longtext CHARACTER SET utf8mb4 NOT NULL
            """, exists: true);
    }

    private static void ExecuteIfIndex(MigrationBuilder migrationBuilder, string sql, bool exists)
    {
        // MySQL commits both changes together before EF can write the migration history.
        string condition = exists ? "EXISTS" : "NOT EXISTS";
        migrationBuilder.Sql($"""
            SET @hutao_oauth_identity_sql = IF({condition} (
                SELECT 1 FROM `information_schema`.`STATISTICS`
                WHERE `TABLE_SCHEMA` = DATABASE() AND `TABLE_NAME` = 'OAuthBindIdentities' AND `INDEX_NAME` = '{IndexName}'
            ), '{sql}', 'SELECT 1');
            PREPARE hutao_oauth_identity_stmt FROM @hutao_oauth_identity_sql;
            EXECUTE hutao_oauth_identity_stmt;
            DEALLOCATE PREPARE hutao_oauth_identity_stmt;
            """, suppressTransaction: true);
    }
}
