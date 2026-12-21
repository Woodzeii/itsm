using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace itsm.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SeparateEscalationState : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "state",
                schema: "public",
                table: "ticket_escalations",
                type: "text",
                nullable: false,
                defaultValue: "Pending");

            migrationBuilder.Sql("""
                WITH ranked AS (
                    SELECT e.id, e.accepted_at, s.code,
                           row_number() OVER (PARTITION BY e.ticket_id ORDER BY e.escalated_at DESC, e.id DESC) AS position,
                           EXISTS (SELECT 1 FROM ticket_audit_logs l WHERE l.ticket_id = e.ticket_id
                               AND l.field_name = 'escalationRejected' AND l.old_value = e.id::text) AS rejected
                    FROM ticket_escalations e JOIN tickets t ON t.id = e.ticket_id
                    JOIN ticket_statuses s ON s.id = t.status_id
                )
                UPDATE ticket_escalations e SET state = CASE
                    WHEN r.rejected THEN 'Rejected'
                    WHEN r.position > 1 OR r.code = 'closed' THEN 'Completed'
                    WHEN r.accepted_at IS NOT NULL THEN 'Controlled'
                    WHEN r.code = 'escalated' THEN 'Pending'
                    ELSE 'Completed' END
                FROM ranked r WHERE e.id = r.id;

                UPDATE tickets t SET status_id = COALESCE(
                    (SELECT s.id FROM ticket_audit_logs l JOIN ticket_statuses s
                       ON s.id::text = CASE WHEN l.new_value = t.status_id::text THEN l.old_value ELSE l.new_value END
                     WHERE l.ticket_id = t.id AND l.field_name = 'statusId'
                       AND s.tenant_id = t.tenant_id AND s.code NOT IN ('closed','escalated')
                     ORDER BY l.changed_at DESC, l.id DESC LIMIT 1),
                    (SELECT s.id FROM ticket_statuses s WHERE s.tenant_id = t.tenant_id
                       AND s.code IN ('new','in_progress','pending')
                     ORDER BY (s.code = CASE WHEN t.sla_resolution_started_at IS NOT NULL THEN 'in_progress'
                         WHEN t.assignee_id IS NOT NULL THEN 'pending' ELSE 'new' END) DESC, s.sort_order LIMIT 1)),
                    priority = COALESCE((SELECT c.name FROM criticality_levels c WHERE c.id = t.criticality_level_id), t.priority)
                FROM ticket_statuses old WHERE old.id = t.status_id AND old.code = 'escalated';
                """);

            migrationBuilder.CreateIndex(
                name: "ix_ticket_escalations_ticket_id_state",
                schema: "public",
                table: "ticket_escalations",
                columns: new[] { "ticket_id", "state" },
                unique: true,
                filter: "state = 'Pending'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE tickets t SET status_id = s.id FROM ticket_statuses s
                WHERE s.tenant_id = t.tenant_id AND s.code = 'escalated'
                  AND EXISTS (SELECT 1 FROM ticket_escalations e WHERE e.ticket_id = t.id AND e.state = 'Pending');
                """);

            migrationBuilder.DropIndex(
                name: "ix_ticket_escalations_ticket_id_state",
                schema: "public",
                table: "ticket_escalations");

            migrationBuilder.DropColumn(
                name: "state",
                schema: "public",
                table: "ticket_escalations");
        }
    }
}
