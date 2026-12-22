namespace itsm.Domain.Entities;
public enum EscalationState { Pending, Controlled, Rejected, Completed }

public class TicketEscalation
{
    public EscalationState State { get; set; } = EscalationState.Pending;
    public int Id { get; set; }
    public int TicketId { get; set; }
    public int? InitiatorUserId { get; set; }
    public string Reason { get; set; } = string.Empty;
    public int? FromCriticalityLevelId { get; set; }
    public int? ToCriticalityLevelId { get; set; }
    public string? NotifiedUserIds { get; set; }
    public DateTimeOffset EscalatedAt { get; set; } = DateTimeOffset.UtcNow;

    public int? AcceptedByUserId { get; set; }
    public DateTimeOffset? AcceptedAt { get; set; }
    public string? Comment { get; set; }

    public Ticket Ticket { get; set; } = null!;
    public User? Initiator { get; set; }
    public User? AcceptedByUser { get; set; }
    public CriticalityLevel? FromCriticalityLevel { get; set; }
    public CriticalityLevel? ToCriticalityLevel { get; set; }
}