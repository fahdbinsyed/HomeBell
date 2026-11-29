using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBell.Modules.Identity.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class DeviceTransfers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "consumed_token",
                schema: "identity",
                columns: table => new
                {
                    nonce = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    purpose = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_consumed_token", x => x.nonce);
                });

            migrationBuilder.CreateTable(
                name: "cooldown_override",
                schema: "identity",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reason_code = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    granted_by_type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    granted_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    granted_by_name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    used_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cooldown_override", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "device_transfer",
                schema: "identity",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_device_id = table.Column<Guid>(type: "uuid", nullable: true),
                    to_device_id = table.Column<Guid>(type: "uuid", nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    override_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_device_transfer", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_consumed_token_at",
                schema: "identity",
                table: "consumed_token",
                column: "at");

            migrationBuilder.CreateIndex(
                name: "ix_cooldown_override_user_id_created_at",
                schema: "identity",
                table: "cooldown_override",
                columns: new[] { "user_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_device_transfer_at",
                schema: "identity",
                table: "device_transfer",
                column: "at");

            migrationBuilder.CreateIndex(
                name: "ix_device_transfer_user_id_at",
                schema: "identity",
                table: "device_transfer",
                columns: new[] { "user_id", "at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "consumed_token",
                schema: "identity");

            migrationBuilder.DropTable(
                name: "cooldown_override",
                schema: "identity");

            migrationBuilder.DropTable(
                name: "device_transfer",
                schema: "identity");
        }
    }
}
