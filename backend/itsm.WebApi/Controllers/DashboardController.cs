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
        [FromQuery] string? timeZoneId = null,
        CancellationToken ct = default)
    {
        if (periodDays is not (7 or 30 or 90))
            return BadRequest(new ProblemDetails { Title = "Период должен быть неделя, месяц или 3 месяца.", Status = 400 });

        var now = DateTimeOffset.UtcNow;
        TimeZoneInfo timeZone;
        try
        {
            timeZone = string.IsNullOrWhiteSpace(timeZoneId)
                ? TimeZoneInfo.Utc
                : TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        }
        catch (TimeZoneNotFoundException)
        {
            return BadRequest(new ProblemDetails { Title = "Указан неизвестный часовой пояс.", Status = 400 });
        }
        catch (InvalidTimeZoneException)
        {
            return BadRequest(new ProblemDetails { Title = "Некорректная конфигурация часового пояса.", Status = 400 });
        }
        catch (ArgumentException)
        {
            return BadRequest(new ProblemDetails { Title = "Некорректный идентификатор часового пояса.", Status = 400 });
        }

        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, timeZone).DateTime);
        var buckets = CreateBuckets(today, periodDays);
        var monthStart = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);
        var isManager = User.IsInRole("manager");
        var canViewAudit = User.IsInRole("admin") || User.IsInRole("tenant_owner");

        var openTickets = db.Tickets.AsNoTracking()
            .Where(ticket => !ClosedStatusCodes.Contains(ticket.Status.Code!));
        var openCount = await openTickets.CountAsync(ct);
        var overdueCount = await openTickets.CountAsync(ticket =>
            ticket.SlaReactionBreachedAt != null
            || ticket.SlaResolutionBreachedAt != null
            || (ticket.ActualReactionTime != null
                && ticket.SlaReactionDeadline != null
                && ticket.ActualReactionTime > ticket.SlaReactionDeadline)
            || (ticket.ActualResolutionTime != null
                && ticket.SlaResolutionDeadline != null
                && ticket.ActualResolutionTime > ticket.SlaResolutionDeadline)
            || (ticket.SlaReactionElapsedMinutes != null
                && ticket.SlaReactionTimeMinutes != null
                && ticket.SlaReactionElapsedMinutes > ticket.SlaReactionTimeMinutes)
            || (ticket.SlaResolutionElapsedMinutes != null
                && ticket.SlaResolutionTimeMinutes != null
                && ticket.SlaResolutionElapsedMinutes > ticket.SlaResolutionTimeMinutes)
            || (!ticket.IsSlaPaused
                && ((ticket.ActualReactionTime == null && ticket.SlaReactionDeadline <= now)
                    || (ticket.ActualResolutionTime == null && ticket.SlaResolutionDeadline <= now)))
            || (ticket.IsSlaPaused
                && ticket.SlaPausedAt != null
                && ((ticket.ActualReactionTime == null && ticket.SlaReactionDeadline <= ticket.SlaPausedAt)
                    || (ticket.ActualResolutionTime == null && ticket.SlaResolutionDeadline <= ticket.SlaPausedAt))), ct);
        var assetCount = isManager
            ? (int?)null
            : await db.Assets.AsNoTracking()
                .CountAsync(asset => asset.LifecycleStage != "Retired", ct);

        var escalationCount = await db.TicketEscalations.AsNoTracking()
            .CountAsync(escalation => escalation.EscalatedAt >= monthStart
                && (escalation.Reason == "OnManual" || escalation.Reason.StartsWith("OnSlaBreach")), ct);

        var rangeStart = ToUtcStartOfDay(buckets[0].Start, timeZone);
        var rangeEnd = ToUtcStartOfDay(buckets[^1].End.AddDays(1), timeZone);
        var resolvedTickets = await db.Tickets.AsNoTracking()
            .Where(ticket => ticket.ActualResolutionTime >= rangeStart
                && ticket.ActualResolutionTime < rangeEnd)
            .Select(ticket => new
            {
                ResolvedAt = ticket.ActualResolutionTime!.Value,
                ticket.SlaResolutionBreachedAt,
                ticket.SlaResolutionDeadline,
                ticket.SlaResolutionElapsedMinutes,
                ticket.SlaResolutionTimeMinutes
            })
            .ToArrayAsync(ct);

        var bucketIndexByDate = new Dictionary<DateOnly, int>();
        for (var index = 0; index < buckets.Count; index++)
        {
            for (var date = buckets[index].Start; date <= buckets[index].End; date = date.AddDays(1))
                bucketIndexByDate.Add(date, index);
        }

        var resolvedOnTime = new int[buckets.Count];
        var resolvedOverdue = new int[buckets.Count];
        foreach (var ticket in resolvedTickets)
        {
            var localDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(ticket.ResolvedAt, timeZone).DateTime);
            if (!bucketIndexByDate.TryGetValue(localDate, out var index))
                throw new InvalidOperationException($"Дата решения заявки {ticket.ResolvedAt:O} не попала в выбранный период.");

            var isOverdue = ticket.SlaResolutionBreachedAt is not null
                || (ticket.SlaResolutionDeadline is { } deadline && ticket.ResolvedAt > deadline)
                || (ticket.SlaResolutionElapsedMinutes is { } elapsed
                    && ticket.SlaResolutionTimeMinutes is { } target
                    && elapsed > target);
            if (isOverdue)
                resolvedOverdue[index]++;
            else
                resolvedOnTime[index]++;
        }

        var series = buckets
            .Select((bucket, index) => new DashboardSeriesPoint(
                bucket.Start,
                bucket.End,
                resolvedOnTime[index],
                resolvedOverdue[index]))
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
                ticket.SlaReactionBreachedAt != null
                    || ticket.SlaResolutionBreachedAt != null
                    || (ticket.ActualReactionTime != null
                        && ticket.SlaReactionDeadline != null
                        && ticket.ActualReactionTime > ticket.SlaReactionDeadline)
                    || (ticket.ActualResolutionTime != null
                        && ticket.SlaResolutionDeadline != null
                        && ticket.ActualResolutionTime > ticket.SlaResolutionDeadline)
                    || (ticket.SlaReactionElapsedMinutes != null
                        && ticket.SlaReactionTimeMinutes != null
                        && ticket.SlaReactionElapsedMinutes > ticket.SlaReactionTimeMinutes)
                    || (ticket.SlaResolutionElapsedMinutes != null
                        && ticket.SlaResolutionTimeMinutes != null
                        && ticket.SlaResolutionElapsedMinutes > ticket.SlaResolutionTimeMinutes)
                    || (!ticket.IsSlaPaused
                        && ((ticket.ActualReactionTime == null && ticket.SlaReactionDeadline <= now)
                            || (ticket.ActualResolutionTime == null && ticket.SlaResolutionDeadline <= now)))
                    || (ticket.IsSlaPaused
                        && ticket.SlaPausedAt != null
                        && ((ticket.ActualReactionTime == null && ticket.SlaReactionDeadline <= ticket.SlaPausedAt)
                            || (ticket.ActualResolutionTime == null && ticket.SlaResolutionDeadline <= ticket.SlaPausedAt))),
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

    private static IReadOnlyList<DashboardBucket> CreateBuckets(DateOnly today, int periodDays)
    {
        if (periodDays == 7)
        {
            var firstDay = today.AddDays(-6);
            return Enumerable.Range(0, 7)
                .Select(offset =>
                {
                    var date = firstDay.AddDays(offset);
                    return new DashboardBucket(date, date);
                })
                .ToArray();
        }

        if (periodDays == 30)
        {
            var monthStart = new DateOnly(today.Year, today.Month, 1);
            var monthEnd = monthStart.AddMonths(1).AddDays(-1);
            var weeks = new List<DashboardBucket>();
            for (var start = monthStart; start <= monthEnd;)
            {
                var daysUntilSunday = ((int)DayOfWeek.Sunday - (int)start.DayOfWeek + 7) % 7;
                var end = start.AddDays(daysUntilSunday);
                if (end > monthEnd)
                    end = monthEnd;
                weeks.Add(new DashboardBucket(start, end));
                start = end.AddDays(1);
            }

            return weeks;
        }

        var firstMonth = new DateOnly(today.Year, today.Month, 1).AddMonths(-2);
        return Enumerable.Range(0, 3)
            .Select(offset =>
            {
                var start = firstMonth.AddMonths(offset);
                return new DashboardBucket(start, start.AddMonths(1).AddDays(-1));
            })
            .ToArray();
    }

    private static DateTimeOffset ToUtcStartOfDay(DateOnly date, TimeZoneInfo timeZone)
    {
        var local = date.ToDateTime(TimeOnly.MinValue);
        while (timeZone.IsInvalidTime(local))
            local = local.AddMinutes(1);

        var offset = timeZone.IsAmbiguousTime(local)
            ? timeZone.GetAmbiguousTimeOffsets(local).Max()
            : timeZone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset).ToUniversalTime();
    }

    private sealed record DashboardBucket(DateOnly Start, DateOnly End);
}
