using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace itsm.Infrastructure.Persistence.Migrations;

[DbContext(typeof(ItsmDbContext))]
[Migration("20261218003631_AddOperationalQueueIndexes")]
public partial class AddOperationalQueueIndexes : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE INDEX IF NOT EXISTS ix_assets_tenant_lifecycle
            ON public.assets (tenant_id, lifecycle_stage);

            CREATE INDEX IF NOT EXISTS ix_assets_tenant_active
            ON public.assets (tenant_id, id)
            WHERE lifecycle_stage <> 'Decommissioned';

            CREATE INDEX IF NOT EXISTS ix_tickets_tenant_created
            ON public.tickets (tenant_id, created_at DESC);

            CREATE INDEX IF NOT EXISTS ix_tickets_tenant_open
            ON public.tickets (tenant_id, created_at DESC)
            WHERE status_id <> 5;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP INDEX IF EXISTS public.ix_tickets_tenant_open;
            DROP INDEX IF EXISTS public.ix_tickets_tenant_created;
            DROP INDEX IF EXISTS public.ix_assets_tenant_active;
            DROP INDEX IF EXISTS public.ix_assets_tenant_lifecycle;
            """);
    }
}
