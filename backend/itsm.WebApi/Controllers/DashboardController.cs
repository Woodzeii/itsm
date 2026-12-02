using itsm.Application.Common.Models;
using itsm.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace itsm.WebApi.Controllers;

[ApiController]
[Route("api/dashboard")]
[Authorize(Roles = "admin,tenant_owner,manager,agent")]
public sealed class DashboardController(ItsmDbContext db) : ControllerBase
{
    private static readonly string[] ClosedStatusCodes = ["closed", "resolved"];

    [HttpGet("overview")]
    [EndpointSummary("Получить сводку дашборда для выбранного периода.")]
    [ProducesResponseType(typeof(DashboardOverviewResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<DashboardOverviewResponse>> GetOverview(
        [FromQuery] int periodDays = 7,
        CancellationToken ct = default)
    {
        if (periodDays is not (7 or 30 or 90))
            return BadRequest(new ProblemDetails { Title = "Период должен быть 7, 30 или 90 дней.", Status = 400 });

        var now = DateTimeOffset.UtcNow;
        var firstDay = new DateTimeOffset(now.Year, now.Month, now.Day, 0, 0, 0, TimeSpan.Zero)
            .AddDays(1 - periodDays);
        var monthStart = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);
        var isManager = User.IsInRole("manager");
        var canViewAudit = User.IsInRole("admin") || User.IsInRole("tenant_owner");

        var openTickets = db.Tickets.AsNoTracking()
            .Where(ticket => !ClosedStatusCodes.Contains(ticket.Status.Code!));
        var openCount = await openTickets.CountAsync(ct);
        var overdueCount = await openTickets.CountAsync(ticket =>
            ticket.SlaResolutionDeadline < now, ct);
        var assetCount = isManager
            ? (int?)null
            : await db.Assets.AsNoTracking()
                .CountAsync(asset => asset.LifecycleStage != "Retired", ct);

        var escalationCount = await db.TicketEscalations.AsNoTracking()
            .CountAsync(escalation => escalation.EscalatedAt >= monthStart
                && (escalation.Reason == "OnManual" || escalation.Reason.StartsWith("OnSlaBreach")), ct);

        var incomingByDay = await db.Tickets.AsNoTracking()
            .Where(ticket => ticket.CreatedAt >= firstDay)
            .GroupBy(ticket => ticket.CreatedAt.Date)
            .Select(group => new { Day = group.Key, Count = group.Count() })
            .ToDictionaryAsync(group => group.Day, group => group.Count, ct);

        var resolvedByDay = await db.Tickets.AsNoTracking()
            .Where(ticket => ticket.ActualResolutionTime >= firstDay)
            .GroupBy(ticket => ticket.ActualResolutionTime!.Value.Date)
            .Select(group => new { Day = group.Key, Count = group.Count() })
            .ToDictionaryAsync(group => group.Day, group => group.Count, ct);

        var series = Enumerable.Range(0, periodDays)
            .Select(offset =>
            {
                var day = firstDay.AddDays(offset);
                return new DashboardSeriesPoint(
                    DateOnly.FromDateTime(day.UtcDateTime),
                    incomingByDay.GetValueOrDefault(day.UtcDateTime.Date),
                    resolvedByDay.GetValueOrDefault(day.UtcDateTime.Date));
            })
            .ToArray();

        var recentTickets = await db.Tickets.AsNoTracking()
            .OrderByDescending(ticket => ticket.UpdatedAt)
            .Take(10)
            .Select(ticket => new DashboardRecentTicket(
                ticket.Id,
                ticket.TicketNumber,
                ticket.Title,
                ticket.Status.Name,
                ticket.Priority,
                ticket.Assignee == null ? null : ticket.Assignee.FullName,
                ticket.SlaResolutionDeadline,
                ticket.UpdatedAt))
            .ToArrayAsync(ct);

        var auditEntries = new List<DashboardAuditEntry>();
        if (canViewAudit)
        {
            auditEntries.AddRange(await db.AuditLogs.AsNoTracking()
                .Where(entry => entry.User != null && entry.User.TenantId == db.CurrentTenantId)
                .OrderByDescending(entry => entry.CreatedAt)
                .Take(5)
                .Select(entry => new DashboardAuditEntry(
                    entry.Id,
                    entry.User!.FullName,
                    entry.EntityType,
                    entry.EntityId,
                    entry.Action,
                    entry.CreatedAt))
                .ToArrayAsync(ct));

            auditEntries.AddRange(await db.TicketAuditLogs.AsNoTracking()
                .Where(entry => entry.Ticket.TenantId == db.CurrentTenantId)
                .OrderByDescending(entry => entry.ChangedAt)
                .Take(5)
                .Select(entry => new DashboardAuditEntry(
                    entry.Id,
                    entry.User == null ? null : entry.User.FullName,
                    "Ticket",
                    entry.TicketId,
                    entry.FieldName,
                    entry.ChangedAt))
                .ToArrayAsync(ct));

            auditEntries.AddRange(await db.AssetHistoryLogs.AsNoTracking()
                .Where(entry => entry.Asset.TenantId == db.CurrentTenantId)
                .OrderByDescending(entry => entry.ChangedAt)
                .Take(5)
                .Select(entry => new DashboardAuditEntry(
                    entry.Id,
                    entry.User == null ? null : entry.User.FullName,
                    "Asset",
                    entry.AssetId,
                    entry.ActionType,
                    entry.ChangedAt))
                .ToArrayAsync(ct));
        }

        var metrics = new List<DashboardMetric>
        {
            new("openTickets", "Открытые заявки", openCount),
            new("overdueSla", "Просроченные SLA", overdueCount),
            new("monthlyEscalations", "Эскалации за месяц", escalationCount),
        };
        if (assetCount is int assets)
            metrics.Insert(2, new DashboardMetric("trackedAssets", "Активы в учёте", assets));

        return Ok(new DashboardOverviewResponse(
            metrics,
            series,
            recentTickets,
            auditEntries.OrderByDescending(entry => entry.CreatedAt).Take(5).ToArray()));
    }
}
