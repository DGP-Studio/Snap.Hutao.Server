// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Snap.Hutao.Server.Migrations;

/// <inheritdoc />
public partial class AddDesktopApplicationAuthorization : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // MySQL commits DDL before recording the EF migration. Allow a retry after a partial upgrade.
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `desktop_applications` (
                `Id` char(36) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL,
                `Name` varchar(100) NOT NULL,
                `Publisher` varchar(100) NOT NULL,
                `ProjectUrl` varchar(512) NOT NULL,
                `RedirectUri` varchar(200) NOT NULL,
                `SubjectKey` varchar(43) NOT NULL,
                `Scopes` int NOT NULL,
                `CreatedAt` datetime(6) NOT NULL,
                `DisabledAt` datetime(6) NULL,
                CONSTRAINT `PK_desktop_applications` PRIMARY KEY (`Id`)
            ) CHARACTER SET utf8mb4;
            """);

        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `desktop_grants` (
                `Id` char(36) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL,
                `ApplicationId` char(36) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL,
                `UserId` int NOT NULL,
                `SecurityStamp` varchar(256) NOT NULL,
                `Scopes` int NOT NULL,
                `RedirectUri` varchar(208) NOT NULL,
                `Challenge` varchar(43) NOT NULL,
                `CodeHash` varchar(64) NULL,
                `CodeExpiresAt` datetime(6) NOT NULL,
                `CreatedAt` datetime(6) NOT NULL,
                `ExpiresAt` datetime(6) NOT NULL,
                `RevokedAt` datetime(6) NULL,
                CONSTRAINT `PK_desktop_grants` PRIMARY KEY (`Id`),
                CONSTRAINT `FK_desktop_grants_AspNetUsers_UserId` FOREIGN KEY (`UserId`) REFERENCES `AspNetUsers` (`Id`) ON DELETE CASCADE,
                CONSTRAINT `FK_desktop_grants_desktop_applications_ApplicationId` FOREIGN KEY (`ApplicationId`) REFERENCES `desktop_applications` (`Id`) ON DELETE CASCADE,
                KEY `IX_desktop_grants_ApplicationId` (`ApplicationId`),
                UNIQUE KEY `IX_desktop_grants_CodeHash` (`CodeHash`),
                KEY `IX_desktop_grants_ExpiresAt` (`ExpiresAt`),
                KEY `IX_desktop_grants_UserId_ApplicationId` (`UserId`, `ApplicationId`)
            ) CHARACTER SET utf8mb4;
            """);

        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `desktop_tokens` (
                `Hash` varchar(64) NOT NULL,
                `GrantId` char(36) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL,
                `IsRefresh` tinyint(1) NOT NULL,
                `ExpiresAt` datetime(6) NOT NULL,
                `ConsumedAt` datetime(6) NULL,
                CONSTRAINT `PK_desktop_tokens` PRIMARY KEY (`Hash`),
                CONSTRAINT `FK_desktop_tokens_desktop_grants_GrantId` FOREIGN KEY (`GrantId`) REFERENCES `desktop_grants` (`Id`) ON DELETE CASCADE,
                KEY `IX_desktop_tokens_ExpiresAt` (`ExpiresAt`),
                KEY `IX_desktop_tokens_GrantId` (`GrantId`)
            ) CHARACTER SET utf8mb4;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TABLE IF EXISTS `desktop_tokens`;");
        migrationBuilder.Sql("DROP TABLE IF EXISTS `desktop_grants`;");
        migrationBuilder.Sql("DROP TABLE IF EXISTS `desktop_applications`;");
    }
}
