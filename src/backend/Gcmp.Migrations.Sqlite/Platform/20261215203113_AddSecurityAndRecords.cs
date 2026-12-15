using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gcmp.Migrations.Sqlite.Platform
{
    /// <inheritdoc />
    public partial class AddSecurityAndRecords : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "MfaCodeExpiresAt",
                table: "PlatformUsers",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MfaCodeHash",
                table: "PlatformUsers",
                type: "TEXT",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "MfaCodeSentAt",
                table: "PlatformUsers",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "MfaEnabled",
                table: "PlatformUsers",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<long>(
                name: "MfaEnrolledAt",
                table: "PlatformUsers",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "MfaFailedAttempts",
                table: "PlatformUsers",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<long>(
                name: "MfaLastTotpStep",
                table: "PlatformUsers",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MfaMethod",
                table: "PlatformUsers",
                type: "TEXT",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MfaPendingMethod",
                table: "PlatformUsers",
                type: "TEXT",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MfaPendingSecret",
                table: "PlatformUsers",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MfaRecoveryCodes",
                table: "PlatformUsers",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "MfaRequired",
                table: "PlatformUsers",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "MfaSecret",
                table: "PlatformUsers",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Hash",
                table: "PlatformAudit",
                type: "TEXT",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PreviousHash",
                table: "PlatformAudit",
                type: "TEXT",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "Sequence",
                table: "PlatformAudit",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.CreateTable(
                name: "PlatformAuditChainHeads",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false),
                    Sequence = table.Column<long>(type: "INTEGER", nullable: false),
                    LastHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    ConcurrencyStamp = table.Column<Guid>(type: "TEXT", nullable: false)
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
