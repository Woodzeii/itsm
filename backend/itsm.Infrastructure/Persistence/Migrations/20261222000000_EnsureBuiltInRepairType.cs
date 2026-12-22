using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace itsm.Infrastructure.Persistence.Migrations;

[DbContext(typeof(ItsmDbContext))]
[Migration("20261222000000_EnsureBuiltInRepairType")]
public sealed class EnsureBuiltInRepairType : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            INSERT INTO ticket_types (tenant_id, code, name, is_built_in, is_portal_available, is_sla_enabled, is_archived)
            SELECT id, 'repair', 'Тикет на ремонт', true, false, true, false
            FROM tenants WHERE true
            ON CONFLICT (tenant_id, code) DO UPDATE
            SET is_built_in = true, is_portal_available = false, is_archived = false;

            INSERT INTO sla_values (ticket_type_id, criticality_level_id, reaction_time_minutes,
                resolution_time_minutes, is_disabled, updated_at)
            SELECT t.id, c.id, 60, 240, false, now()
            FROM ticket_types t
            JOIN criticality_levels c ON c.tenant_id = t.tenant_id AND c.is_active
            WHERE t.code = 'repair'
            ON CONFLICT (ticket_type_id, criticality_level_id) DO NOTHING;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Existing repair types and SLA values may already be referenced by tickets.
    }
}
