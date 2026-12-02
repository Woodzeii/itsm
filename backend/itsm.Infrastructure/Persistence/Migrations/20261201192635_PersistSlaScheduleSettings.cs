using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace itsm.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PersistSlaScheduleSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "sla_mode",
                schema: "public",
                table: "tenants",
                type: "text",
                nullable: false,
                defaultValue: "24/7");

            migrationBuilder.UpdateData(
                schema: "public",
                table: "tenants",
                keyColumn: "id",
                keyValue: 1,
                column: "sla_mode",
                value: "24/7");

            migrationBuilder.Sql("""
                UPDATE public.sla_values
                SET reaction_time_minutes = COALESCE(reaction_time_minutes, 60),
                    resolution_time_minutes = COALESCE(resolution_time_minutes, 240),
                    updated_at = now()
                WHERE is_disabled = false
                    AND sla_policy_id IS NULL
                    AND (reaction_time_minutes IS NULL OR resolution_time_minutes IS NULL);
                """);

            migrationBuilder.Sql("""
                INSERT INTO public.sla_values
                    (ticket_type_id, criticality_level_id, reaction_time_minutes, resolution_time_minutes, is_disabled, updated_at)
                SELECT ticket_type.id, criticality.id, 60, 240, false, now()
                FROM public.ticket_types AS ticket_type
                INNER JOIN public.criticality_levels AS criticality
                    ON criticality.tenant_id = ticket_type.tenant_id
                WHERE ticket_type.is_archived = false
                    AND criticality.is_active = true
                    AND NOT EXISTS (
                        SELECT 1
                        FROM public.sla_values AS existing
                        WHERE existing.ticket_type_id = ticket_type.id
                            AND existing.criticality_level_id = criticality.id
                    );
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "sla_mode",
                schema: "public",
                table: "tenants");
        }
    }
}
