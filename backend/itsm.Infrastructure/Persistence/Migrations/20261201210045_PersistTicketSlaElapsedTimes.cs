using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace itsm.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PersistTicketSlaElapsedTimes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "sla_reaction_accumulated_pause_minutes",
                schema: "public",
                table: "tickets",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "sla_reaction_elapsed_minutes",
                schema: "public",
                table: "tickets",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "sla_resolution_accumulated_pause_minutes",
                schema: "public",
                table: "tickets",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "sla_resolution_elapsed_minutes",
                schema: "public",
                table: "tickets",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "user_id",
                schema: "public",
                table: "ticket_audit_logs",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "sla_reaction_accumulated_pause_minutes",
                schema: "public",
                table: "tickets");

            migrationBuilder.DropColumn(
                name: "sla_reaction_elapsed_minutes",
                schema: "public",
                table: "tickets");

            migrationBuilder.DropColumn(
                name: "sla_resolution_accumulated_pause_minutes",
                schema: "public",
                table: "tickets");

            migrationBuilder.DropColumn(
                name: "sla_resolution_elapsed_minutes",
                schema: "public",
                table: "tickets");

            migrationBuilder.AlterColumn<int>(
                name: "user_id",
                schema: "public",
                table: "ticket_audit_logs",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);
        }
    }
}
