using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace itsm.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TenantServiceDeskPolicies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string[]>(
                name: "report_access_roles",
                schema: "public",
                table: "tenants",
                type: "text[]",
                nullable: false,
                defaultValue: new[] { "admin", "manager" });

            migrationBuilder.AlterColumn<int>(
                name: "id",
                schema: "public",
                table: "password_policies",
                type: "integer",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer")
                .OldAnnotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn);

            migrationBuilder.Sql("""
                INSERT INTO password_policies (id, min_length, require_digit, require_uppercase, require_lowercase,
                    require_special, expiration_days, max_failed_attempts, lockout_minutes, updated_at)
                SELECT t.id, p.min_length, p.require_digit, p.require_uppercase, p.require_lowercase,
                    p.require_special, p.expiration_days, p.max_failed_attempts, p.lockout_minutes, p.updated_at
                FROM tenants t CROSS JOIN password_policies p WHERE p.id = 1
                ON CONFLICT (id) DO NOTHING;
                """);

            migrationBuilder.UpdateData(
                schema: "public",
                table: "tenants",
                keyColumn: "id",
                keyValue: 1,
                column: "report_access_roles",
                value: new[] { "admin", "manager" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "report_access_roles",
                schema: "public",
                table: "tenants");

            migrationBuilder.AlterColumn<int>(
                name: "id",
                schema: "public",
                table: "password_policies",
                type: "integer",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer")
                .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn);
        }
    }
}
