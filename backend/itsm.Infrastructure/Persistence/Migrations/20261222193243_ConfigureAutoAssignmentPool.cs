using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace itsm.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ConfigureAutoAssignmentPool : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int[]>(
                name: "auto_assignment_excluded_user_ids",
                schema: "public",
                table: "assignment_settings",
                type: "integer[]",
                nullable: false,
                defaultValueSql: "ARRAY[]::integer[]");

            migrationBuilder.AddColumn<string[]>(
                name: "auto_assignment_roles",
                schema: "public",
                table: "assignment_settings",
                type: "text[]",
                nullable: false,
                defaultValueSql: "ARRAY['agent']::text[]");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "auto_assignment_excluded_user_ids",
                schema: "public",
                table: "assignment_settings");

            migrationBuilder.DropColumn(
                name: "auto_assignment_roles",
                schema: "public",
                table: "assignment_settings");
        }
    }
}
