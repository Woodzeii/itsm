using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace itsm.Application.Common.Models;

/// <summary>Request payload for creating a ticket.</summary>
public sealed record CreateTicketRequest
{
    [Required, StringLength(300, MinimumLength = 1)]
    public required string Title { get; init; }

    [Required, StringLength(10000, MinimumLength = 1)]
    public required string Description { get; init; }

    [Range(1, int.MaxValue)]
    public required int TypeId { get; init; }

    [Required, StringLength(50, MinimumLength = 1)]
    public required string Priority { get; init; }

    public int? AssetId { get; init; }

    /// <summary>Пользователь, от лица которого создается заявка. По умолчанию — автор заявки.</summary>
    public int? RequesterId { get; init; }

    public JsonElement? CustomFieldsData { get; init; }
}

public sealed record PortalTicketTypeResponse(int Id, string Name, bool IsRepair = false);

public sealed record RepairAssetOptionResponse(
    int Id,
    string? InventoryNumber,
    string? SerialNumber,
    string Name,
    string AssetClassCode,
    string AssetClassName,
    int? AssignedUserId);

/// <summary>Пользователь, которого можно указать заявителем при создании заявки.</summary>
public sealed record RequesterOptionResponse(
    int Id,
    string Username,
    string FullName,
    string? Department,
    string? Email);

/// <summary>Request payload for updating a ticket.</summary>
public sealed record UpdateTicketRequest
{
    [StringLength(50, MinimumLength = 1)]
    public string? Priority { get; init; }

    public JsonElement AssigneeId { get; init; }

    public JsonElement? CustomFieldsData { get; init; }
}

/// <summary>Request payload for changing a ticket status.</summary>
public sealed record ChangeTicketStatusRequest
{
    [Range(1, int.MaxValue)]
    public required int StatusId { get; init; }

    [StringLength(10000)]
    public string? RepairResolution { get; init; }

    public RepairOutcome? RepairOutcome { get; init; }

    [Range(1, int.MaxValue)]
    public int? RepairToUserId { get; init; }

    [StringLength(64)]
    public string? RepairToWarehouseCode { get; init; }
}

/// <summary>Request payload for a portal requester to accept or return a ticket under review.</summary>
public sealed record ReviewPortalTicketRequest
{
    public required bool Accepted { get; init; }

    [StringLength(10000)]
    public string? Comment { get; init; }
}

/// <summary>Possible asset lifecycle outcomes after completing a repair ticket.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<RepairOutcome>))]
public enum RepairOutcome
{
    ReturnToExploitation,
    TransferToWarehouse,
    Retire
}

internal sealed class RepairOutcomeJsonConverter : JsonStringEnumConverter<RepairOutcome>
{
    public RepairOutcomeJsonConverter() : base(allowIntegerValues: false)
    {
    }
}

/// <summary>Request payload for assigning a ticket to an engineer.</summary>
public sealed record AssignTicketRequest
{
    [Range(1, int.MaxValue)]
    public required int AssigneeId { get; init; }
}

/// <summary>Request payload for adding a message to a ticket.</summary>
public sealed record CreateTicketMessageRequest
{
    [Required, StringLength(10000, MinimumLength = 1)]
    public required string MessageBody { get; init; }

    public bool IsInternal { get; init; }

    public IReadOnlyList<string>? Attachments { get; init; }
}

/// <summary>Ticket details returned by the API.</summary>
public sealed record TicketResponse(
    int Id,
    string TicketNumber,
    string Title,
    string? Description,
    int TypeId,
    string TypeName,
    int StatusId,
    string StatusName,
    string? Priority,
    int? CriticalityLevelId,
    int? ServiceId,
    int CreatorId,
    string CreatorName,
    int? RequesterId,
    string? RequesterName,
    int? AssigneeId,
    string? AssigneeName,
    int? AssigneeGroupId,
    int? AssetId,
    JsonElement? CustomFieldsData,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? SlaReactionDeadline,
    DateTimeOffset? SlaResolutionDeadline,
    DateTimeOffset? SlaReactionStartedAt,
    DateTimeOffset? SlaResolutionStartedAt,
    DateTimeOffset? ActualReactionTime,
    DateTimeOffset? ActualResolutionTime,
    DateTimeOffset? SlaReactionBreachedAt,
    DateTimeOffset? SlaResolutionBreachedAt,
    decimal? SlaReactionElapsedMinutes,
    decimal? SlaResolutionElapsedMinutes,
    bool IsSlaPaused,
    string? EscalationState = null);

/// <summary>A message and its author returned for a ticket.</summary>
public sealed record TicketMessageResponse(
    int Id,
    int TicketId,
    int AuthorId,
    string AuthorName,
    string MessageBody,
    bool IsInternal,
    string? SourceType,
    IReadOnlyList<TicketAttachmentResponse> Attachments,
    DateTimeOffset CreatedAt);

public sealed record TicketHistoryResponse(
    int Id,
    string Event,
    string Actor,
    DateTimeOffset CreatedAt);

/// <summary>Attachment metadata returned for a ticket message.</summary>
public sealed record TicketAttachmentResponse(
    int Id,
    string FileName);

/// <summary>Downloaded ticket attachment content and its safe download name.</summary>
public sealed record TicketAttachmentFile(
    Stream Content,
    string FileName);

public sealed record NotificationResponse(
    int Id,
    string Type,
    string Title,
    string? Body,
    int? TicketId,
    bool IsRead,
    DateTimeOffset CreatedAt,
    int UnreadCount);

/// <summary>Details needed to associate an uploaded file with a ticket message.</summary>
public sealed record TicketAttachmentUploadResponse(
    string Id,
    string FileName,
    long SizeBytes,
    DateTimeOffset ExpiresAt);

/// <summary>Configured service desk head returned by the API.</summary>
public sealed record ServiceDeskHeadSettingResponse(
    int? UserId,
    string? Login,
    string? FullName);

/// <summary>Request payload for selecting the service desk head.</summary>
public sealed record SetServiceDeskHeadRequest
{
    [Range(1, int.MaxValue)]
    public required int UserId { get; init; }
}

/// <summary>Escalation policy for a ticket type.</summary>
public sealed record EscalationRuleResponse(
    int TicketTypeId,
    bool OnSlaBreach,
    bool OnManual,
    bool IsActive,
    int? ManagerUserId);

/// <summary>Request payload for changing a ticket type's escalation policy.</summary>
public sealed record UpdateEscalationRuleRequest
{
    public required bool OnSlaBreach { get; init; }
    public required bool OnManual { get; init; }
    public required bool IsActive { get; init; }
    public int? ManagerUserId { get; init; }
}

public sealed record EscalationManagerOption(int Id, string FullName, string RoleName);

public sealed record EscalationHistoryResponse(
    int Id,
    string TicketNumber,
    string TicketTitle,
    string Initiator,
    string Reason,
    string? PreviousCriticality,
    string? NewCriticality,
    IReadOnlyList<string> Recipients,
    DateTimeOffset CreatedAt,
    string? AcceptedBy,
    DateTimeOffset? AcceptedAt,
    string? State = null);

/// <summary>Ticket summary returned in an asset's ticket history.</summary>
public sealed record AssetTicketHistoryItem(
    int Id,
    string TicketNumber,
    int TypeId,
    string TypeName,
    string Title,
    int CreatorId,
    string CreatorName,
    int? RequesterId,
    string? RequesterName,
    int? AssigneeId,
    string? AssigneeName,
    int StatusId,
    string StatusName,
    int? CriticalityLevelId,
    string? CriticalityName,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ClosedAt);

public sealed record TicketLookupsResponse(
    IReadOnlyList<TicketTypeLookup> Types,
    IReadOnlyList<TicketStatusLookup> Statuses,
    IReadOnlyList<TicketStatusTransitionLookup> Transitions,
    IReadOnlyList<TicketAssigneeLookup> Assignees);

public sealed record TicketTypeLookup(int Id, string Code, string Name);

public sealed record TicketStatusLookup(int Id, string Code, string Name);

public sealed record TicketAssigneeLookup(int Id, string Name);

public sealed record TicketStatusTransitionLookup(
    int FromStatusId,
    int ToStatusId,
    string FromStatusName,
    string ToStatusName);

/// <summary>Details recorded for a manual ticket escalation.</summary>
public sealed record TicketEscalationResponse(
    int Id,
    int TicketId,
    string TicketNumber,
    int? InitiatorUserId,
    string Reason,
    int? FromCriticalityLevelId,
    int? ToCriticalityLevelId,
    IReadOnlyList<int> NotifiedUserIds,
    DateTimeOffset EscalatedAt,
    int? AcceptedByUserId = null,
    DateTimeOffset? AcceptedAt = null,
    string? Comment = null,
    string? State = null);

/// <summary>Текущий режим назначения исполнителей.</summary>
public sealed record AssignmentSettingResponse(
    string Mode,
    int? ManualAssignerUserId,
    string? ManualAssignerName,
    int ActiveAgentsCount);

/// <summary>Запрос на изменение режима назначения исполнителей.</summary>
public sealed record UpdateAssignmentSettingRequest
{
    [Required]
    [RegularExpression("^(auto|manual)$", ErrorMessage = "Режим должен быть auto или manual.")]
    public required string Mode { get; init; }
    public int? ManualAssignerUserId { get; init; }
}

/// <summary>Результат автоматического назначения исполнителя.</summary>
public sealed record AutoAssignResponse(
    int TicketId,
    int AssigneeId,
    string AssigneeName,
    int OpenTicketsCount,
    string Reason);

public sealed record AssignmentHistoryItem(
    int TicketId,
    string TicketNumber,
    string Title,
    int? PreviousAssigneeId,
    string? PreviousAssigneeName,
    int? NewAssigneeId,
    string? NewAssigneeName,
    string Strategy,
    int OpenTicketsCount,
    DateTimeOffset CreatedAt,
    string ActorName);

public sealed record AgentGroupOption(int Id, string Code, string Name, int MemberCount);

public sealed record AssignmentGroupRequest
{
    [Range(1, int.MaxValue)]
    public required int GroupId { get; init; }
}

/// <summary>Эскалированная заявка в очереди принятия.</summary>
public sealed record PendingEscalationResponse(
    int EscalationId,
    int TicketId,
    string TicketNumber,
    string Title,
    int TicketTypeId,
    string TicketTypeName,
    int StatusId,
    string StatusName,
    int? CriticalityLevelId,
    string? CriticalityName,
    int EscalationLevel,
    int? AssigneeId,
    string? AssigneeName,
    int? InitiatorUserId,
    string? InitiatorName,
    DateTimeOffset EscalatedAt,
    int? AcceptedByUserId,
    DateTimeOffset? AcceptedAt,
    string Reason,
    bool IsMaximumCriticality,
    int? ManagerUserId);

public sealed record RejectEscalationRequest(
    [Range(1, int.MaxValue)] int EscalationId,
    [Required, StringLength(1000)] string Reason);

/// <summary>Запрос на принятие эскалации.</summary>
public sealed record AcceptEscalationRequest
{
    public int? EscalationId { get; init; }
    public int? AssigneeId { get; init; }

    [StringLength(2000)]
    public string? Comment { get; init; }
}
