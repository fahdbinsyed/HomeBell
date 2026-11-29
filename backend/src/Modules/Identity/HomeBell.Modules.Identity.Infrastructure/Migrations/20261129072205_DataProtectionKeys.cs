using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBell.Modules.Identity.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class DataProtectionKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ASP.NET Data Protection key ring, shared by every API instance (DataProtectionKeyStore). Global, no RLS.
            // NEVER purge: staff TOTP secrets are encrypted with these keys; deleting a key loses those secrets.
            migrationBuilder.Sql("""
                CREATE TABLE identity.data_protection_key (
                    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    friendly_name text NOT NULL,
                    xml text NOT NULL,
                    created_at timestamptz NOT NULL DEFAULT now()
                );
                COMMENT ON TABLE identity.data_protection_key IS 'ASP.NET Data Protection keys. Never delete rows: encrypted TOTP secrets depend on them.';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TABLE IF EXISTS identity.data_protection_key;");
        }
    }
}
