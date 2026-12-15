using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gcmp.Migrations.PostgreSQL.Tenant
{
    /// <inheritdoc />
    public partial class AddNotificationDeliveryTracking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Provider",
                table: "NotificationMessages",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProviderMessageId",
                table: "NotificationMessages",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Provider",
                table: "NotificationMessages");

            migrationBuilder.DropColumn(
                name: "ProviderMessageId",
                table: "NotificationMessages");
        }
    }
}
