// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Snap.Hutao.Server.Migrations;

/// <inheritdoc />
public partial class ConfigureClientUserAgentEndpoints : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "EnabledEndpointsJson",
            table: "client_user_agent_policy",
            type: "longtext",
            nullable: true)
            .Annotation("MySql:CharSet", "utf8mb4");

        // A null endpoint list preserves the original global behavior on configured databases.
        migrationBuilder.Sql("""
            UPDATE `client_user_agent_policy`
            SET `Enabled` = 1,
                `EnabledEndpointsJson` = '["GET /GachaLog/Delete","GET /GachaLog/EndIds","GET /GachaLog/Entries","GET /GachaLog/LimitedRetrieve","POST /GachaLog/Retrieve","POST /GachaLog/Upload"]',
                `Revision` = 'a5c6929a-2115-4649-86d4-c2007ac03f2e',
                `RulesJson` = '[{"Id":"298a7384-79dc-40ab-a707-90b825101df8","ClientName":"Snap Hutao","Mode":"Any"}]'
            WHERE `Id` = 1 AND `Enabled` = 0 AND `Revision` = '00000000-0000-0000-0000-000000000000' AND `RulesJson` = '[]';
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Older servers cannot represent an enabled policy scoped to specific endpoints.
        migrationBuilder.Sql("""
            UPDATE `client_user_agent_policy`
            SET `Enabled` = 0, `Revision` = UUID()
            WHERE `Id` = 1 AND `Enabled` = 1 AND `EnabledEndpointsJson` IS NOT NULL;
            """);

        migrationBuilder.DropColumn(
            name: "EnabledEndpointsJson",
            table: "client_user_agent_policy");
    }
}
