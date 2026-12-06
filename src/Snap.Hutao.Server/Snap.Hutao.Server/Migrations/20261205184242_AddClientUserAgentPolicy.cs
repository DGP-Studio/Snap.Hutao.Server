// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Snap.Hutao.Server.Migrations;

/// <inheritdoc />
public partial class AddClientUserAgentPolicy : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "client_user_agent_policy",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false),
                Enabled = table.Column<bool>(type: "tinyint(1)", nullable: false),
                RulesJson = table.Column<string>(type: "longtext", nullable: false)
                    .Annotation("MySql:CharSet", "utf8mb4"),
                Revision = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_client_user_agent_policy", x => x.Id);
            })
            .Annotation("MySql:CharSet", "utf8mb4");

        migrationBuilder.InsertData(
            table: "client_user_agent_policy",
            columns: new[] { "Id", "Enabled", "Revision", "RulesJson" },
            values: new object[] { 1, false, new Guid("00000000-0000-0000-0000-000000000000"), "[]" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TABLE IF EXISTS `client_user_agent_endpoint_rollback`;");

        migrationBuilder.DropTable(
            name: "client_user_agent_policy");
    }
}
