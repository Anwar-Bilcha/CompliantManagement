using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gcmp.Migrations.SqlServer.Platform
{
    /// <inheritdoc />
    public partial class AddSecurityAndRecords : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "MfaCodeExpiresAt",
                table: "PlatformUsers",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MfaCodeHash",
                table: "PlatformUsers",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "MfaCodeSentAt",
                table: "PlatformUsers",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "MfaEnabled",
                table: "PlatformUsers",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "MfaEnrolledAt",
                table: "PlatformUsers",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "MfaFailedAttempts",
                table: "PlatformUsers",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<long>(
                name: "MfaLastTotpStep",
                table: "PlatformUsers",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MfaMethod",
                table: "PlatformUsers",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MfaPendingMethod",
                table: "PlatformUsers",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MfaPendingSecret",
                table: "PlatformUsers",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MfaRecoveryCodes",
                table: "PlatformUsers",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "MfaRequired",
                table: "PlatformUsers",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "MfaSecret",
                table: "PlatformUsers",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Hash",
                table: "PlatformAudit",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PreviousHash",
                table: "PlatformAudit",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "Sequence",
                table: "PlatformAudit",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.CreateTable(
                name: "PlatformAuditChainHeads",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    Sequence = table.Column<long>(type: "bigint", nullable: false),
                    LastHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ConcurrencyStamp = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlatformAuditChainHeads", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PlatformAudit_Sequence",
                table: "PlatformAudit",
                column: "Sequence");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PlatformAuditChainHeads");

            migrationBuilder.DropIndex(
                name: "IX_PlatformAudit_Sequence",
                table: "PlatformAudit");

            migrationBuilder.DropColumn(
                name: "MfaCodeExpiresAt",
                table: "PlatformUsers");

            migrationBuilder.DropColumn(
                name: "MfaCodeHash",
                table: "PlatformUsers");

            migrationBuilder.DropColumn(
                name: "MfaCodeSentAt",
                table: "PlatformUsers");

            migrationBuilder.DropColumn(
                name: "MfaEnabled",
                table: "PlatformUsers");

            migrationBuilder.DropColumn(
                name: "MfaEnrolledAt",
                table: "PlatformUsers");

            migrationBuilder.DropColumn(
                name: "MfaFailedAttempts",
                table: "PlatformUsers");

            migrationBuilder.DropColumn(
                name: "MfaLastTotpStep",
                table: "PlatformUsers");

            migrationBuilder.DropColumn(
                name: "MfaMethod",
                table: "PlatformUsers");

            migrationBuilder.DropColumn(
                name: "MfaPendingMethod",
                table: "PlatformUsers");

            migrationBuilder.DropColumn(
                name: "MfaPendingSecret",
                table: "PlatformUsers");

            migrationBuilder.DropColumn(
                name: "MfaRecoveryCodes",
                table: "PlatformUsers");

            migrationBuilder.DropColumn(
                name: "MfaRequired",
                table: "PlatformUsers");

            migrationBuilder.DropColumn(
                name: "MfaSecret",
                table: "PlatformUsers");

            migrationBuilder.DropColumn(
                name: "Hash",
                table: "PlatformAudit");

            migrationBuilder.DropColumn(
                name: "PreviousHash",
                table: "PlatformAudit");

            migrationBuilder.DropColumn(
                name: "Sequence",
                table: "PlatformAudit");
        }
    }
}
