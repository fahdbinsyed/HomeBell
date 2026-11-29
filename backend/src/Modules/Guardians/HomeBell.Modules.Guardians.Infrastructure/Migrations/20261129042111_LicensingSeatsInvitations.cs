using System;
using HomeBell.BuildingBlocks.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBell.Modules.Guardians.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class LicensingSeatsInvitations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "duration_days",
                schema: "guardians",
                table: "guardian",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "invited_by_guardian_id",
                schema: "guardians",
                table: "guardian",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "license_seat_id",
                schema: "guardians",
                table: "guardian",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "valid_from",
                schema: "guardians",
                table: "guardian",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "validity_mode",
                schema: "guardians",
                table: "guardian",
                type: "character varying(24)",
                maxLength: 24,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "guardian_invitation",
                schema: "guardians",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    seat_id = table.Column<Guid>(type: "uuid", nullable: false),
                    guardian_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_by_guardian_id = table.Column<Guid>(type: "uuid", nullable: false),
                    full_name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    phone = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    relationship = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    student_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                    code_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    state = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    redeemed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    redeemed_by_user_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_guardian_invitation", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "license_seat",
                schema: "guardians",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    owner_guardian_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    state = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    term_ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    reassignments_used = table.Column<int>(type: "integer", nullable: false),
                    assigned_guardian_id = table.Column<Guid>(type: "uuid", nullable: true),
                    purchase_record_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_license_seat", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_guardian_invitation_code_hash",
                schema: "guardians",
                table: "guardian_invitation",
                column: "code_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_guardian_invitation_tenant_id_guardian_id",
                schema: "guardians",
                table: "guardian_invitation",
                columns: new[] { "tenant_id", "guardian_id" });

            migrationBuilder.CreateIndex(
                name: "ix_license_seat_purchase_record_id",
                schema: "guardians",
                table: "license_seat",
                column: "purchase_record_id",
                unique: true,
                filter: "purchase_record_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_license_seat_tenant_id_owner_guardian_id",
                schema: "guardians",
                table: "license_seat",
                columns: new[] { "tenant_id", "owner_guardian_id" });

            // RLS (02-multitenancy §4.5).
            migrationBuilder.EnableTenantRls("guardians", "license_seat");
            migrationBuilder.EnableTenantRls("guardians", "guardian_invitation");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DisableTenantRls("guardians", "guardian_invitation");
            migrationBuilder.DisableTenantRls("guardians", "license_seat");

            migrationBuilder.DropTable(
                name: "guardian_invitation",
                schema: "guardians");

            migrationBuilder.DropTable(
                name: "license_seat",
                schema: "guardians");

            migrationBuilder.DropColumn(
                name: "duration_days",
                schema: "guardians",
                table: "guardian");

            migrationBuilder.DropColumn(
                name: "invited_by_guardian_id",
                schema: "guardians",
                table: "guardian");

            migrationBuilder.DropColumn(
                name: "license_seat_id",
                schema: "guardians",
                table: "guardian");

            migrationBuilder.DropColumn(
                name: "valid_from",
                schema: "guardians",
                table: "guardian");

            migrationBuilder.DropColumn(
                name: "validity_mode",
                schema: "guardians",
                table: "guardian");
        }
    }
}
