using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBell.Modules.Guardians.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class GuardianLastPickup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "last_pickup_at",
                schema: "guardians",
                table: "guardian",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "last_pickup_at",
                schema: "guardians",
                table: "guardian");
        }
    }
}
