using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBell.Modules.Identity.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class FutureHooks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "attestation_status",
                schema: "identity",
                table: "device_registration",
                type: "character varying(24)",
                maxLength: 24,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "public_key",
                schema: "identity",
                table: "device_registration",
                type: "character varying(1024)",
                maxLength: 1024,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "attestation_status",
                schema: "identity",
                table: "device_registration");

            migrationBuilder.DropColumn(
                name: "public_key",
                schema: "identity",
                table: "device_registration");
        }
    }
}
