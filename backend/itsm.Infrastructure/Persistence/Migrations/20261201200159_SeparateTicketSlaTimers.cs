using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace itsm.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SeparateTicketSlaTimers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "sla_reaction_time_minutes",
                schema: "public",
                table: "tickets",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "sla_resolution_time_minutes",
                schema: "public",
                table: "tickets",
                type: "integer",
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE public.tickets AS ticket
                SET sla_reaction_time_minutes = COALESCE(
                        sla_value.reaction_time_minutes,
                        (SELECT policy.reaction_time_minutes
                         FROM public.sla_policies AS policy
                         WHERE policy.id = COALESCE(ticket.sla_policy_id, sla_value.sla_policy_id))),
                    sla_resolution_time_minutes = COALESCE(
                        sla_value.resolution_time_minutes,
                        (SELECT policy.resolution_time_minutes
                         FROM public.sla_policies AS policy
                         WHERE policy.id = COALESCE(ticket.sla_policy_id, sla_value.sla_policy_id)))
                FROM public.sla_values AS sla_value
                WHERE sla_value.ticket_type_id = ticket.type_id
                    AND sla_value.criticality_level_id = ticket.criticality_level_id;
                """);

            migrationBuilder.Sql("""
                UPDATE public.tickets AS ticket
                SET sla_resolution_started_at = NULL,
                    sla_resolution_deadline = NULL
                FROM public.ticket_statuses AS status
                WHERE status.id = ticket.status_id
                    AND status.code IN ('new', 'pending');
                """);

            migrationBuilder.Sql("""
                INSERT INTO public.ticket_statuses
                    (tenant_id, code, name, is_sla_pausing, sort_order)
                SELECT tenant.id, defaults.code, defaults.name, defaults.is_sla_pausing, defaults.sort_order
                FROM public.tenants AS tenant
                CROSS JOIN (VALUES
                    ('new', 'Открыта', false, 1),
                    ('pending', 'Ожидает выполнения', false, 2),
                    ('in_progress', 'В работе', false, 3),
                    ('review', 'Проверка', true, 4),
                    ('closed', 'Закрыта', false, 5)
                ) AS defaults(code, name, is_sla_pausing, sort_order)
                WHERE NOT EXISTS (
                    SELECT 1
                    FROM public.ticket_statuses AS existing
                    WHERE existing.tenant_id = tenant.id
                        AND existing.code = defaults.code
                );
                """);

            migrationBuilder.Sql("""
                INSERT INTO public.ticket_status_transitions
                    (from_status_id, to_status_id, created_at)
                SELECT source.id, target.id, now()
                FROM public.ticket_statuses AS source
                INNER JOIN public.ticket_statuses AS target
                    ON target.tenant_id = source.tenant_id
                    AND target.sort_order = source.sort_order + 1
                WHERE source.code IN ('new', 'pending', 'in_progress', 'review')
                    AND target.code IN ('pending', 'in_progress', 'review', 'closed')
                    AND NOT EXISTS (
                        SELECT 1
                        FROM public.ticket_status_transitions AS existing
                        WHERE existing.from_status_id = source.id
                            AND existing.to_status_id = target.id
                    );
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "sla_reaction_time_minutes",
                schema: "public",
                table: "tickets");

            migrationBuilder.DropColumn(
                name: "sla_resolution_time_minutes",
                schema: "public",
                table: "tickets");
        }
    }
}
