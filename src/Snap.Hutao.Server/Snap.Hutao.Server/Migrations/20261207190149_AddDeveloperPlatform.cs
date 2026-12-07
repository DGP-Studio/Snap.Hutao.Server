// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Snap.Hutao.Server.Migrations;

/// <inheritdoc />
public partial class AddDeveloperPlatform : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // MySQL commits DDL before EF records the migration. Each phase can be resumed.
        ExecuteWhenColumnExists(migrationBuilder, "Status", exists: false, """
            ALTER TABLE `license_application_records`
                ADD COLUMN `ApplicantName` varchar(100) CHARACTER SET utf8mb4 NULL,
                ADD COLUMN `GithubUsername` varchar(100) CHARACTER SET utf8mb4 NULL,
                ADD COLUMN `OpenSourceLicense` tinyint(1) NOT NULL DEFAULT 0,
                ADD COLUMN `NoGameCheating` tinyint(1) NOT NULL DEFAULT 0,
                ADD COLUMN `ResourceCopyright` tinyint(1) NOT NULL DEFAULT 0,
                ADD COLUMN `ProjectRole` varchar(32) CHARACTER SET utf8mb4 NULL,
                ADD COLUMN `RejectionReason` varchar(500) CHARACTER SET utf8mb4 NULL,
                ADD COLUMN `ReviewedAt` datetime(6) NULL,
                ADD COLUMN `ReviewerId` int NULL,
                ADD COLUMN `Status` int NOT NULL DEFAULT 0,
                ADD COLUMN `SubmittedAt` datetime(6) NULL,
                ADD INDEX `IX_license_application_records_Status_PrimaryId` (`Status`, `PrimaryId`)
            """);

        // Keep the newest pending record per account. Older duplicate submissions remain in history.
        ExecuteWhenColumnExists(migrationBuilder, "IsRevoked", exists: true, """
            UPDATE `license_application_records` AS record
            JOIN `AspNetUsers` AS user ON user.`Id` = record.`UserId`
            LEFT JOIN (
                SELECT `UserId`, MAX(`PrimaryId`) AS `LatestPending`
                FROM `license_application_records`
                WHERE `IsRevoked` = 0 AND `IsApproved` = 0
                GROUP BY `UserId`
            ) AS pending ON pending.`UserId` = record.`UserId`
            SET record.`Status` = CASE
                WHEN record.`IsRevoked` <> 0 THEN 3
                WHEN record.`IsApproved` <> 0 OR user.`IsLicensedDeveloper` <> 0 THEN 1
                WHEN record.`PrimaryId` = pending.`LatestPending` THEN 0
                ELSE 3 END
            """);

        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `desktop_application_requests` (
                `Id` char(36) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL,
                `SubmissionId` char(36) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL,
                `UserId` int NOT NULL,
                `ApplicationId` char(36) CHARACTER SET ascii COLLATE ascii_general_ci NULL,
                `Name` varchar(100) NOT NULL,
                `Publisher` varchar(100) NOT NULL,
                `ProjectUrl` varchar(512) NOT NULL,
                `RedirectUri` varchar(200) NOT NULL,
                `Scopes` int NOT NULL,
                `Status` int NOT NULL,
                `CreatedAt` datetime(6) NOT NULL,
                `ReviewedAt` datetime(6) NULL,
                `ReviewerId` int NULL,
                `RejectionReason` varchar(500) NULL,
                CONSTRAINT `PK_desktop_application_requests` PRIMARY KEY (`Id`),
                CONSTRAINT `FK_desktop_application_requests_AspNetUsers_UserId` FOREIGN KEY (`UserId`) REFERENCES `AspNetUsers` (`Id`) ON DELETE CASCADE,
                CONSTRAINT `FK_desktop_application_requests_desktop_applications_Applicatio~` FOREIGN KEY (`ApplicationId`) REFERENCES `desktop_applications` (`Id`),
                UNIQUE KEY `IX_desktop_application_requests_ApplicationId` (`ApplicationId`),
                UNIQUE KEY `IX_desktop_application_requests_UserId_SubmissionId` (`UserId`, `SubmissionId`),
                KEY `IX_desktop_application_requests_Status_CreatedAt` (`Status`, `CreatedAt`)
            ) CHARACTER SET utf8mb4;
            """);

        ExecuteWhenColumnExists(migrationBuilder, "IsRevoked", exists: true, """
            ALTER TABLE `license_application_records`
                DROP COLUMN `ApprovalCode`, DROP COLUMN `IsApproved`, DROP COLUMN `IsRevoked`
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ExecuteWhenColumnExists(migrationBuilder, "IsRevoked", exists: false, """
            ALTER TABLE `license_application_records`
                ADD COLUMN `ApprovalCode` longtext CHARACTER SET utf8mb4 NOT NULL,
                ADD COLUMN `IsApproved` tinyint(1) NOT NULL DEFAULT 0,
                ADD COLUMN `IsRevoked` tinyint(1) NOT NULL DEFAULT 0
            """);

        ExecuteWhenColumnExists(migrationBuilder, "Status", exists: true, """
            UPDATE `license_application_records`
            SET `IsApproved` = (`Status` = 1), `IsRevoked` = (`Status` IN (2, 3))
            """);

        ExecuteWhenColumnExists(migrationBuilder, "Status", exists: true, """
            ALTER TABLE `license_application_records`
                DROP INDEX `IX_license_application_records_Status_PrimaryId`,
                DROP COLUMN `ApplicantName`, DROP COLUMN `GithubUsername`, DROP COLUMN `OpenSourceLicense`,
                DROP COLUMN `NoGameCheating`, DROP COLUMN `ResourceCopyright`, DROP COLUMN `ProjectRole`,
                DROP COLUMN `RejectionReason`, DROP COLUMN `ReviewedAt`, DROP COLUMN `ReviewerId`,
                DROP COLUMN `Status`, DROP COLUMN `SubmittedAt`
            """);

        migrationBuilder.Sql("DROP TABLE IF EXISTS `desktop_application_requests`;");
    }

    private static void ExecuteWhenColumnExists(MigrationBuilder migrationBuilder, string column, bool exists, string sql)
    {
        string condition = exists ? "EXISTS" : "NOT EXISTS";
        migrationBuilder.Sql($"""
            SET @hutao_developer_platform_sql = IF({condition}(
                SELECT 1 FROM `information_schema`.`COLUMNS`
                WHERE `TABLE_SCHEMA` = DATABASE() AND `TABLE_NAME` = 'license_application_records' AND `COLUMN_NAME` = '{column}'
            ), '{sql}', 'DO 0');
            PREPARE hutao_developer_platform_stmt FROM @hutao_developer_platform_sql;
            EXECUTE hutao_developer_platform_stmt;
            DEALLOCATE PREPARE hutao_developer_platform_stmt;
            """);
    }
}
