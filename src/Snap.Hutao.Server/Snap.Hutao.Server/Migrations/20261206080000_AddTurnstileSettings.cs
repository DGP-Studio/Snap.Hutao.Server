// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Snap.Hutao.Server.Migrations;

/// <summary>
/// Stores the shared website verification policy.
/// </summary>
public partial class AddTurnstileSettings : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "turnstile_settings",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false),
                Revision = table.Column<Guid>(type: "char(36)", nullable: false),
                Enabled = table.Column<bool>(type: "tinyint(1)", nullable: true),
                SiteKey = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: true)
                    .Annotation("MySql:CharSet", "utf8mb4"),
                ProtectedSecretKey = table.Column<string>(type: "longtext", nullable: true)
                    .Annotation("MySql:CharSet", "utf8mb4"),
                AllowedHostnamesJson = table.Column<string>(type: "longtext", nullable: true)
                    .Annotation("MySql:CharSet", "utf8mb4"),
            },
            constraints: table => table.PrimaryKey("PK_turnstile_settings", row => row.Id))
            .Annotation("MySql:CharSet", "utf8mb4");

        migrationBuilder.InsertData(
            table: "turnstile_settings",
            columns: new[] { "Id", "Revision" },
            values: new object[] { 1, Guid.Empty });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "turnstile_settings");
    }
}
