using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBell.Modules.Dismissal.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class FutureHooks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "campus_id",
                schema: "dismissal",
                table: "pickup_request",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "verification_method",
                schema: "dismissal",
                table: "pickup_request",
                type: "character varying(24)",
                maxLength: 24,
                nullable: false,
                defaultValue: "none");

            migrationBuilder.AddColumn<Guid>(
                name: "campus_id",
                schema: "dismissal",
                table: "display",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "campus_id",
                schema: "dismissal",
                table: "pickup_request");

            migrationBuilder.DropColumn(
                name: "verification_method",
                schema: "dismissal",
                table: "pickup_request");

            migrationBuilder.DropColumn(
                name: "campus_id",
                schema: "dismissal",
                table: "display");
        }
    }
}
