// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Snap.Hutao.Server.Migrations;

/// <inheritdoc />
public partial class AddBenefitGrants : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "benefit_grants",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                ActorId = table.Column<int>(type: "int", nullable: false),
                UserId = table.Column<int>(type: "int", nullable: true),
                Service = table.Column<uint>(type: "int unsigned", nullable: false),
                Days = table.Column<int>(type: "int", nullable: false),
                CreatedAt = table.Column<long>(type: "bigint", nullable: false),
                AffectedUsers = table.Column<int>(type: "int", nullable: false),
                ExpiresAt = table.Column<long>(type: "bigint", nullable: true),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_benefit_grants", grant => grant.Id);
            })
            .Annotation("MySql:CharSet", "utf8mb4");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "benefit_grants");
    }
}
