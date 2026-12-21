using System.Text.Json;

namespace itsm.Domain.Entities;

public class Ticket : IMultiTenant
{
    public int Id { get; set; }
    public int TenantId { get; set; }

    /// <summary>Публичный номер заявки в формате XXX-000-00000.</summary>
    public string TicketNumber { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public int TypeId { get; set; }
    public int StatusId { get; set; }
    public string? Priority { get; set; }
    public int? CriticalityLevelId { get; set; }
    public int? ServiceId { get; set; }
    public int CreatorId { get; set; }
    public int? RequesterId { get; set; }
    public int? AssigneeId { get; set; }
    public int? AssigneeGroupId { get; set; }
    public int? AssetId { get; set; }
    public JsonElement? CustomFieldsData { get; set; }
    public int? SlaPolicyId { get; set; }
    public int? SlaReactionTimeMinutes { get; set; }
    public int? SlaResolutionTimeMinutes { get; set; }
    public decimal? SlaReactionElapsedMinutes { get; set; }
    public decimal? SlaResolutionElapsedMinutes { get; set; }
    public DateTimeOffset? SlaReactionStartedAt { get; set; }
    public DateTimeOffset? SlaResolutionStartedAt { get; set; }
    public DateTimeOffset? SlaReactionDeadline { get; set; }
    public DateTimeOffset? SlaResolutionDeadline { get; set; }
    public DateTimeOffset? SlaReactionBreachedAt { get; set; }
    public DateTimeOffset? SlaResolutionBreachedAt { get; set; }
    public bool IsReactionEscalated { get; set; } = false;
    public bool IsResolutionEscalated { get; set; } = false;
    public bool IsSlaPaused { get; set; } = false;
    public decimal SlaReactionAccumulatedPauseMinutes { get; set; } = 0;
    public decimal SlaResolutionAccumulatedPauseMinutes { get; set; } = 0;
    public DateTimeOffset? ActualReactionTime { get; set; }
    public DateTimeOffset? ActualResolutionTime { get; set; }
    public bool SlaTimerPaused { get; set; } = false;
    public DateTimeOffset? SlaPausedAt { get; set; }
    public string? SlaCalendarSnapshot { get; set; }
    public int SlaAccumulatedPauseMinutes { get; set; } = 0;
    public int EscalationLevel { get; set; } = 0;
    public string? TargetSystem { get; set; }
    public DateTimeOffset? PlannedStart { get; set; }
    public DateTimeOffset? PlannedEnd { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public TicketType Type { get; set; } = null!;
    public TicketStatus Status { get; set; } = null!;
    public CriticalityLevel? CriticalityLevel { get; set; }
    public ServiceCatalog? Service { get; set; }
    public User Creator { get; set; } = null!;
    public User? Requester { get; set; }
    public User? Assignee { get; set; }
    public AgentGroup? AssigneeGroup { get; set; }
    public SlaPolicy? SlaPolicy { get; set; }
    public Asset? Asset { get; set; }
    public ICollection<TicketAssetMapping> AssetMappings { get; set; } = new List<TicketAssetMapping>();
    public ICollection<ReleaseTicketMapping> ReleaseMappings { get; set; } = new List<ReleaseTicketMapping>();
    public ICollection<ReleaseTicketMapping> IncludedInReleases { get; set; } = new List<ReleaseTicketMapping>();
    public ICollection<TicketApproval> Approvals { get; set; } = new List<TicketApproval>();
    public ICollection<TicketMessage> Messages { get; set; } = new List<TicketMessage>();
    public ICollection<TicketEscalation> Escalations { get; set; } = new List<TicketEscalation>();
    public ICollection<TicketAuditLog> AuditLogs { get; set; } = new List<TicketAuditLog>();
}