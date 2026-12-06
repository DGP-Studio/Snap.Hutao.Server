// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Snap.Hutao.Server.Migrations;

/// <inheritdoc />
public partial class ConfigureClientUserAgentEndpoints : Migration
{
    private const string CreateRollbackTable = """
        CREATE TABLE IF NOT EXISTS `client_user_agent_endpoint_rollback` (
            `Id` int NOT NULL PRIMARY KEY,
            `EnabledEndpointsJson` longtext NOT NULL
        ) CHARACTER SET utf8mb4;
        """;

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ExecuteForEndpointColumn(migrationBuilder, """
            ALTER TABLE `client_user_agent_policy` ADD COLUMN `EnabledEndpointsJson` longtext CHARACTER SET utf8mb4 NULL
            """, columnExists: false, suppressTransaction: true);

        migrationBuilder.Sql(CreateRollbackTable, suppressTransaction: true);
        migrationBuilder.Sql("""
            UPDATE `client_user_agent_policy` AS policy
            INNER JOIN `client_user_agent_endpoint_rollback` AS backup ON backup.`Id` = policy.`Id`
            SET policy.`EnabledEndpointsJson` = backup.`EnabledEndpointsJson`, policy.`Revision` = UUID()
            WHERE NOT (CAST(policy.`EnabledEndpointsJson` AS BINARY) <=> CAST(backup.`EnabledEndpointsJson` AS BINARY));
            """);

        // A null endpoint list preserves the original global behavior on configured databases.
        migrationBuilder.Sql("""
            UPDATE `client_user_agent_policy`
            SET `Enabled` = 1,
                `EnabledEndpointsJson` = '["GET /GachaLog/Delete","GET /GachaLog/EndIds","GET /GachaLog/Entries","GET /GachaLog/LimitedRetrieve","POST /GachaLog/Retrieve","POST /GachaLog/Upload"]',
                `Revision` = 'a5c6929a-2115-4649-86d4-c2007ac03f2e',
                `RulesJson` = '[{"Id":"298a7384-79dc-40ab-a707-90b825101df8","ClientName":"Snap Hutao","Mode":"Any"}]'
            WHERE `Id` = 1 AND `Enabled` = 0 AND `Revision` = '00000000-0000-0000-0000-000000000000' AND `RulesJson` = '[]'
                AND `EnabledEndpointsJson` IS NULL;
            """);
        migrationBuilder.Sql("DROP TABLE IF EXISTS `client_user_agent_endpoint_rollback`;", suppressTransaction: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(CreateRollbackTable, suppressTransaction: true);
        ExecuteForEndpointColumn(migrationBuilder, """
            REPLACE INTO `client_user_agent_endpoint_rollback` (`Id`, `EnabledEndpointsJson`)
            SELECT `Id`, `EnabledEndpointsJson` FROM `client_user_agent_policy`
            WHERE `Id` = 1 AND `EnabledEndpointsJson` IS NOT NULL
            """, columnExists: true);

        // Older servers cannot represent an enabled policy scoped to specific endpoints.
        ExecuteForEndpointColumn(migrationBuilder, """
            UPDATE `client_user_agent_policy`
            SET `Enabled` = 0, `Revision` = UUID()
            WHERE `Id` = 1 AND `EnabledEndpointsJson` IS NOT NULL
            """, columnExists: true);

        ExecuteForEndpointColumn(migrationBuilder, """
            ALTER TABLE `client_user_agent_policy` DROP COLUMN `EnabledEndpointsJson`
            """, columnExists: true, suppressTransaction: true);
    }

    private static void ExecuteForEndpointColumn(MigrationBuilder migrationBuilder, string sql, bool columnExists, bool suppressTransaction = false)
    {
        // MySQL commits DDL before EF records the migration. Check the actual schema when retrying.
        string condition = columnExists ? "EXISTS" : "NOT EXISTS";
        string escapedSql = sql.Replace("'", "''", StringComparison.Ordinal);
        migrationBuilder.Sql($"""
            SET @hutao_ua_endpoint_sql = IF({condition} (
                SELECT 1 FROM `information_schema`.`COLUMNS`
                WHERE `TABLE_SCHEMA` = DATABASE() AND `TABLE_NAME` = 'client_user_agent_policy' AND `COLUMN_NAME` = 'EnabledEndpointsJson'
            ), '{escapedSql}', 'SELECT 1');
            PREPARE hutao_ua_endpoint_stmt FROM @hutao_ua_endpoint_sql;
            EXECUTE hutao_ua_endpoint_stmt;
            DEALLOCATE PREPARE hutao_ua_endpoint_stmt;
            """, suppressTransaction);
    }
}
