using System;
using HomeBell.BuildingBlocks.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBell.Modules.Dismissal.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "dismissal");

            migrationBuilder.CreateTable(
                name: "display",
                schema: "dismissal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    zone = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    state = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    token_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    paired_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    paired_by_type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    paired_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    paired_by_name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    last_heartbeat_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    app_version = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_display", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "pairing_session",
                schema: "dismissal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    poll_secret_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    app_version = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: true),
                    display_id = table.Column<Guid>(type: "uuid", nullable: true),
                    pending_token = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pairing_session", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "pickup_request",
                schema: "dismissal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    queue_date = table.Column<DateOnly>(type: "date", nullable: false),
                    seq = table.Column<long>(type: "bigint", nullable: false),
                    state = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    student_id = table.Column<Guid>(type: "uuid", nullable: false),
                    student_first_name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    student_last_name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    student_preferred_name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    class_id = table.Column<Guid>(type: "uuid", nullable: false),
                    class_name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    section_name = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    guardian_id = table.Column<Guid>(type: "uuid", nullable: false),
                    guardian_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    guardian_name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    guardian_kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    relationship = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    sent_out_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    sent_out_by_type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    sent_out_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    sent_out_by_name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    acknowledged_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    acknowledged_by_guardian_id = table.Column<Guid>(type: "uuid", nullable: true),
                    acknowledged_by_name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    via_sent_out = table.Column<bool>(type: "boolean", nullable: true),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    exception_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    resolution = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    reminder_sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pickup_request", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "pickup_status_change",
                schema: "dismissal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    pickup_request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_state = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    to_state = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    actor_type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    actor_ref_type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: true),
                    actor_name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pickup_status_change", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "queue_event",
                schema: "dismissal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    queue_date = table.Column<DateOnly>(type: "date", nullable: false),
                    seq = table.Column<long>(type: "bigint", nullable: false),
                    type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    pickup_request_id = table.Column<Guid>(type: "uuid", nullable: true),
                    item_json = table.Column<string>(type: "jsonb", nullable: false),
                    display_item_json = table.Column<string>(type: "jsonb", nullable: true),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_queue_event", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "queue_sequence",
                schema: "dismissal",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    queue_date = table.Column<DateOnly>(type: "date", nullable: false),
                    last_seq = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_queue_sequence", x => new { x.tenant_id, x.queue_date });
                });

            migrationBuilder.CreateIndex(
                name: "ix_display_tenant_id_state",
                schema: "dismissal",
                table: "display",
                columns: new[] { "tenant_id", "state" });

            migrationBuilder.CreateIndex(
                name: "ix_display_token_hash",
                schema: "dismissal",
                table: "display",
                column: "token_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pairing_session_code",
                schema: "dismissal",
                table: "pairing_session",
                column: "code");

            migrationBuilder.CreateIndex(
                name: "ix_pickup_request_guardian_user_id",
                schema: "dismissal",
                table: "pickup_request",
                column: "guardian_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_pickup_request_state_sent_out_at",
                schema: "dismissal",
                table: "pickup_request",
                columns: new[] { "state", "sent_out_at" });

            migrationBuilder.CreateIndex(
                name: "ix_pickup_request_tenant_id_queue_date_state",
                schema: "dismissal",
                table: "pickup_request",
                columns: new[] { "tenant_id", "queue_date", "state" });

            migrationBuilder.CreateIndex(
                name: "ix_pickup_request_tenant_id_student_id_queue_date",
                schema: "dismissal",
                table: "pickup_request",
                columns: new[] { "tenant_id", "student_id", "queue_date" });

            migrationBuilder.CreateIndex(
                name: "ux_pickup_one_open",
                schema: "dismissal",
                table: "pickup_request",
                columns: new[] { "tenant_id", "student_id", "queue_date" },
                unique: true,
                filter: "state IN ('requested', 'sent_out', 'exception')");

            migrationBuilder.CreateIndex(
                name: "ix_pickup_status_change_tenant_id_pickup_request_id_at",
                schema: "dismissal",
                table: "pickup_status_change",
                columns: new[] { "tenant_id", "pickup_request_id", "at" });

            migrationBuilder.CreateIndex(
                name: "ix_queue_event_tenant_id_queue_date_seq",
                schema: "dismissal",
                table: "queue_event",
                columns: new[] { "tenant_id", "queue_date", "seq" },
                unique: true);

            // RLS (02-multitenancy §4.5). pairing_session has no tenant until a school claims the code.
            foreach (var table in new[] { "pickup_request", "pickup_status_change", "queue_event", "queue_sequence", "display" })
            {
                migrationBuilder.EnableTenantRls("dismissal", table);
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "display",
                schema: "dismissal");

            migrationBuilder.DropTable(
                name: "pairing_session",
                schema: "dismissal");

            migrationBuilder.DropTable(
                name: "pickup_request",
                schema: "dismissal");

            migrationBuilder.DropTable(
                name: "pickup_status_change",
                schema: "dismissal");

            migrationBuilder.DropTable(
                name: "queue_event",
                schema: "dismissal");

            migrationBuilder.DropTable(
                name: "queue_sequence",
                schema: "dismissal");
        }
    }
}
