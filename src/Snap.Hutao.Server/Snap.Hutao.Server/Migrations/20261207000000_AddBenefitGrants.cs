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
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `benefit_grants` (
                `Id` char(36) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL,
                `ActorId` int NOT NULL,
                `UserId` int NULL,
                `Service` int unsigned NOT NULL,
                `Days` int NOT NULL,
                `CreatedAt` bigint NOT NULL,
                `AffectedUsers` int NOT NULL,
                `ExpiresAt` bigint NULL,
                CONSTRAINT `PK_benefit_grants` PRIMARY KEY (`Id`),
                INDEX `IX_benefit_grants_ActorId_UserId_CreatedAt` (`ActorId`, `UserId`, `CreatedAt`)
            ) DEFAULT CHARACTER SET utf8mb4;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Preserve operation IDs because the grants still affect user expiry dates after downgrading.
    }
}
