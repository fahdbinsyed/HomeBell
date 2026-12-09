using HomeBell.BuildingBlocks.Infrastructure.Persistence;
using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBell.Modules.Guardians.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SignInCodesAndClaims : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "state",
                schema: "guardians",
                table: "guardian_invitation",
                type: "character varying(24)",
                maxLength: 24,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(16)",
                oldMaxLength: 16);

            migrationBuilder.AddColumn<string>(
                name: "claim_app_version",
                schema: "guardians",
                table: "guardian_invitation",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "claim_completed_at",
                schema: "guardians",
                table: "guardian_invitation",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "claim_full_name",
                schema: "guardians",
                table: "guardian_invitation",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "claim_id",
                schema: "guardians",
                table: "guardian_invitation",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "claim_install_id",
                schema: "guardians",
                table: "guardian_invitation",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "claim_model",
                schema: "guardians",
                table: "guardian_invitation",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "claim_os_version",
                schema: "guardians",
                table: "guardian_invitation",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "claim_platform",
                schema: "guardians",
                table: "guardian_invitation",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "claim_terms_version",
                schema: "guardians",
                table: "guardian_invitation",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "claim_token_hash",
                schema: "guardians",
                table: "guardian_invitation",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "claimed_at",
                schema: "guardians",
                table: "guardian_invitation",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "wrong_phones",
                schema: "guardians",
                table: "guardian_invitation",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "guardian_sign_in_code",
                schema: "guardians",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    guardian_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    qr_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    number_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    code_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    state = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    tries = table.Column<int>(type: "integer", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    created_by_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    used_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    used_on_model = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_guardian_sign_in_code", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_guardian_invitation_claim_token_hash",
                schema: "guardians",
                table: "guardian_invitation",
                column: "claim_token_hash",
                unique: true,
                filter: "claim_token_hash IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_guardian_sign_in_code_code_hash",
                schema: "guardians",
                table: "guardian_sign_in_code",
                column: "code_hash",
                unique: true,
                filter: "code_hash IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_guardian_sign_in_code_expires_at",
                schema: "guardians",
                table: "guardian_sign_in_code",
                column: "expires_at");

            migrationBuilder.CreateIndex(
                name: "ix_guardian_sign_in_code_guardian_id",
                schema: "guardians",
                table: "guardian_sign_in_code",
                column: "guardian_id",
                unique: true,
                filter: "state = 'open'");

            migrationBuilder.CreateIndex(
                name: "ix_guardian_sign_in_code_qr_hash",
                schema: "guardians",
                table: "guardian_sign_in_code",
                column: "qr_hash",
                unique: true,
                filter: "qr_hash IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_guardian_sign_in_code_tenant_id_guardian_id",
                schema: "guardians",
                table: "guardian_sign_in_code",
                columns: new[] { "tenant_id", "guardian_id" });

            migrationBuilder.EnableTenantRls("guardians", "guardian_sign_in_code");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DisableTenantRls("guardians", "guardian_sign_in_code");

            migrationBuilder.DropTable(
                name: "guardian_sign_in_code",
                schema: "guardians");

            migrationBuilder.DropIndex(
                name: "ix_guardian_invitation_claim_token_hash",
                schema: "guardians",
                table: "guardian_invitation");

            migrationBuilder.DropColumn(
                name: "claim_app_version",
                schema: "guardians",
                table: "guardian_invitation");

            migrationBuilder.DropColumn(
                name: "claim_completed_at",
                schema: "guardians",
                table: "guardian_invitation");

            migrationBuilder.DropColumn(
                name: "claim_full_name",
                schema: "guardians",
                table: "guardian_invitation");

            migrationBuilder.DropColumn(
                name: "claim_id",
                schema: "guardians",
                table: "guardian_invitation");

            migrationBuilder.DropColumn(
                name: "claim_install_id",
                schema: "guardians",
                table: "guardian_invitation");

            migrationBuilder.DropColumn(
                name: "claim_model",
                schema: "guardians",
                table: "guardian_invitation");

            migrationBuilder.DropColumn(
                name: "claim_os_version",
                schema: "guardians",
                table: "guardian_invitation");

            migrationBuilder.DropColumn(
                name: "claim_platform",
                schema: "guardians",
                table: "guardian_invitation");

            migrationBuilder.DropColumn(
                name: "claim_terms_version",
                schema: "guardians",
                table: "guardian_invitation");

            migrationBuilder.DropColumn(
                name: "claim_token_hash",
                schema: "guardians",
                table: "guardian_invitation");

            migrationBuilder.DropColumn(
                name: "claimed_at",
                schema: "guardians",
                table: "guardian_invitation");

            migrationBuilder.DropColumn(
                name: "wrong_phones",
                schema: "guardians",
                table: "guardian_invitation");

            migrationBuilder.AlterColumn<string>(
                name: "state",
                schema: "guardians",
                table: "guardian_invitation",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(24)",
                oldMaxLength: 24);
        }
    }
}
