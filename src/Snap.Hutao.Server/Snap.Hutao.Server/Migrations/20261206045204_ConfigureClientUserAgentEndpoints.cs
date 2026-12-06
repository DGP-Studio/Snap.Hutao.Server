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
        migrationBuilder.AddColumn<string>(
            name: "EnabledEndpointsJson",
            table: "client_user_agent_policy",
            type: "longtext",
            nullable: true)
            .Annotation("MySql:CharSet", "utf8mb4");

        migrationBuilder.Sql(CreateRollbackTable);
        migrationBuilder.Sql("""
            UPDATE `client_user_agent_policy` AS policy
            INNER JOIN `client_user_agent_endpoint_rollback` AS backup ON backup.`Id` = policy.`Id`
            SET policy.`EnabledEndpointsJson` = backup.`EnabledEndpointsJson`, policy.`Revision` = UUID();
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
        migrationBuilder.Sql("DROP TABLE `client_user_agent_endpoint_rollback`;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(CreateRollbackTable);
        migrationBuilder.Sql("""
            REPLACE INTO `client_user_agent_endpoint_rollback` (`Id`, `EnabledEndpointsJson`)
            SELECT `Id`, `EnabledEndpointsJson` FROM `client_user_agent_policy`
            WHERE `Id` = 1 AND `EnabledEndpointsJson` IS NOT NULL;
            """);

        // Older servers cannot represent an enabled policy scoped to specific endpoints.
        migrationBuilder.Sql("""
            UPDATE `client_user_agent_policy`
            SET `Enabled` = 0, `Revision` = UUID()
            WHERE `Id` = 1 AND `EnabledEndpointsJson` IS NOT NULL;
            """);

        migrationBuilder.DropColumn(
            name: "EnabledEndpointsJson",
            table: "client_user_agent_policy");
    }
}
