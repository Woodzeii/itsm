using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace itsm.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RemoveBackwardTicketStatusTransition : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                schema: "public",
                table: "ticket_status_transitions",
                keyColumn: "id",
                keyValue: 5);

            migrationBuilder.Sql("""
                DELETE FROM public.ticket_status_transitions AS transition
                USING public.ticket_statuses AS source, public.ticket_statuses AS target
                WHERE transition.from_status_id = source.id
                    AND transition.to_status_id = target.id
                    AND source.code = 'review'
                    AND target.code = 'pending'
                    AND source.tenant_id = target.tenant_id;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                schema: "public",
                table: "ticket_status_transitions",
                columns: new[] { "id", "created_at", "from_status_id", "required_role_code", "to_status_id" },
                values: new object[] { 5, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), 4, null, 2 });
        }
    }
}
