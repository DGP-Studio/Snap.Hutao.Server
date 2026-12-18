// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Snap.Hutao.Server.Migrations;

/// <summary>Stores the maintainer override for web Discord registration.</summary>
public partial class AddWebDiscordSettings : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "web_discord_settings",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false),
                Revision = table.Column<Guid>(type: "char(36)", nullable: false),
                Enabled = table.Column<bool>(type: "tinyint(1)", nullable: true),
            },
            constraints: table => table.PrimaryKey("PK_web_discord_settings", x => x.Id));
        migrationBuilder.InsertData("web_discord_settings", new[] { "Id", "Revision" }, new object[] { 1, Guid.Empty });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("web_discord_settings");
    }
}
