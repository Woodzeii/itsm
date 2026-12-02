namespace itsm.Application.Common.Models;

public sealed record DashboardMetric(string Key, string Label, int Value);

public sealed record DashboardSeriesPoint(
    DateOnly Date,
    DateOnly EndDate,
    int ResolvedOnTime,
    int ResolvedOverdue);

public sealed record DashboardRecentTicket(
    int Id,
    string TicketNumber,
    string Title,
    string Status,
    string? Priority,
    string? Assignee,
    DateTimeOffset? SlaDeadline,
    bool SlaOverdue,
    DateTimeOffset UpdatedAt);

public sealed record DashboardAuditEntry(
    int Id,
    string? UserName,
    string EntityType,
    int EntityId,
    string Action,
    DateTimeOffset CreatedAt);

public sealed record DashboardOverviewResponse(
    IReadOnlyList<DashboardMetric> Metrics,
    IReadOnlyList<DashboardSeriesPoint> Series,
    IReadOnlyList<DashboardRecentTicket> RecentTickets,
    IReadOnlyList<DashboardAuditEntry> AuditEntries);
