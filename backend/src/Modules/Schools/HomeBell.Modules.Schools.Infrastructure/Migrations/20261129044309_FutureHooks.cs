using System;
using HomeBell.BuildingBlocks.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBell.Modules.Schools.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class FutureHooks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "campus_id",
                schema: "schools",
                table: "student",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "campus",
                schema: "schools",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_campus", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_campus_tenant_id_name",
                schema: "schools",
                table: "campus",
                columns: new[] { "tenant_id", "name" },
                unique: true);
            migrationBuilder.EnableTenantRls("schools", "campus");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DisableTenantRls("schools", "campus");

            migrationBuilder.DropTable(
                name: "campus",
                schema: "schools");

            migrationBuilder.DropColumn(
                name: "campus_id",
                schema: "schools",
                table: "student");
        }
    }
}
