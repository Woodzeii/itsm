using itsm.Application.Common.Interfaces;
using itsm.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace itsm.WebApi.HostedServices;

public sealed class SlaEscalationWorker(
    IServiceScopeFactory serviceScopeFactory,
    ILogger<SlaEscalationWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await ProcessDueEscalationsAsync(stoppingToken);

        using var timer = new PeriodicTimer(Interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
            await ProcessDueEscalationsAsync(stoppingToken);
    }

    private async Task ProcessDueEscalationsAsync(CancellationToken ct)
    {
        try
        {
            await using var scope = serviceScopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ItsmDbContext>();
            var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
            var ticketService = scope.ServiceProvider.GetRequiredService<ITicketService>();
            var tenantIds = await db.Tenants
                .IgnoreQueryFilters()
                .Where(tenant => tenant.IsActive)
                .Select(tenant => tenant.Id)
                .ToArrayAsync(ct);

            foreach (var tenantId in tenantIds)
            {
                ct.ThrowIfCancellationRequested();
                tenantContext.SetCurrentTenantId(tenantId);
                db.SetTenantId(tenantId);
                try
                {
                    await ticketService.ProcessSlaEscalationsAsync(ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    logger.LogError(
                        exception,
                        "Failed to process SLA escalations for tenant {TenantId}",
                        tenantId);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to scan tenant SLA deadlines");
        }
    }
}
