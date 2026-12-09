// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Snap.Hutao.Server.Migrations;

/// <inheritdoc/>
public partial class AddDesktopScopeRequests : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "TargetClientId",
            table: "desktop_application_requests",
            type: "char(36)",
            nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Older review code would create new apps from these requests.
        migrationBuilder.Sql("DELETE FROM desktop_application_requests WHERE TargetClientId IS NOT NULL");
        migrationBuilder.DropColumn(name: "TargetClientId", table: "desktop_application_requests");
    }
}
