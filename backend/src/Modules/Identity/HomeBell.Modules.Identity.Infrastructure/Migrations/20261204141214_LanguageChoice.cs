using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBell.Modules.Identity.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class LanguageChoice : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "locale",
                schema: "identity",
                table: "user_account",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(10)",
                oldMaxLength: 10);

            // No app sent a language before ADR-0022, so "en" was the column default, not a choice: clear it so each
            // school's default language applies until the person chooses.
            migrationBuilder.Sql("UPDATE identity.user_account SET locale = NULL WHERE locale = 'en';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("UPDATE identity.user_account SET locale = 'en' WHERE locale IS NULL;");
            migrationBuilder.AlterColumn<string>(
                name: "locale",
                schema: "identity",
                table: "user_account",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "en",
                oldClrType: typeof(string),
                oldType: "character varying(10)",
                oldMaxLength: 10,
                oldNullable: true);
        }
    }
}
