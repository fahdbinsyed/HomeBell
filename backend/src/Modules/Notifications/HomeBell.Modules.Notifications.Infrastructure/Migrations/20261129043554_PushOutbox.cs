using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBell.Modules.Notifications.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PushOutbox : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "pushed_at",
                schema: "notifications",
                table: "notification",
                type: "timestamp with time zone",
                nullable: true);

            // Notifications that existed before push delivery are never pushed.
            migrationBuilder.Sql("UPDATE notifications.notification SET pushed_at = created_at;");

            migrationBuilder.CreateIndex(
                name: "ix_notification_push_outbox",
                schema: "notifications",
                table: "notification",
                column: "created_at",
                filter: "pushed_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_notification_push_outbox",
                schema: "notifications",
                table: "notification");

            migrationBuilder.DropColumn(
                name: "pushed_at",
                schema: "notifications",
                table: "notification");
        }
    }
}
