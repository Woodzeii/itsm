using itsm.Application.Common.Models;

namespace itsm.Application.Common.Interfaces;

public interface ITicketService
{
    Task<IReadOnlyList<TicketResponse>> GetQueueAsync(
        bool includeClosed = false,
        string? statusCode = null,
        string? search = null,
        IReadOnlyList<string>? statusCodes = null,
        CancellationToken ct = default);
    Task<int?> ResolveTicketIdAsync(string ticketNumberOrId, CancellationToken ct = default);
    Task<IReadOnlyList<TicketResponse>> GetMyTicketsAsync(int userId, CancellationToken ct = default);
    Task<IReadOnlyList<PortalTicketTypeResponse>> GetPortalTicketTypesAsync(CancellationToken ct = default);
    Task<IReadOnlyList<RepairAssetOptionResponse>> GetRepairAssetsAsync(int userId, CancellationToken ct = default);
    Task<TicketLookupsResponse> GetLookupsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<RequesterOptionResponse>> GetRequesterOptionsAsync(CancellationToken ct = default);
    Task<TicketResponse?> GetByIdAsync(int id, int userId, bool isStaff, CancellationToken ct = default);
    Task<TicketResponse> CreateAsync(CreateTicketRequest request, int creatorId, bool isStaff, bool isEngineer, CancellationToken ct = default);
    Task<TicketResponse?> UpdateAsync(int id, UpdateTicketRequest request, int actorId, CancellationToken ct = default);
    Task<TicketResponse?> ChangeStatusAsync(int id, ChangeTicketStatusRequest request, int actorId, IReadOnlyCollection<string> roleCodes, CancellationToken ct = default);
    Task<TicketResponse?> ReviewPortalTicketAsync(int id, ReviewPortalTicketRequest request, int actorId, CancellationToken ct = default);
    Task<TicketResponse?> AssignAsync(int id, AssignTicketRequest request, int actorId, CancellationToken ct = default);
    Task<AutoAssignResponse?> AutoAssignAsync(int id, int actorId, CancellationToken ct = default);
    Task<AssignmentSettingResponse> GetAssignmentSettingAsync(CancellationToken ct = default);
    Task<AssignmentSettingResponse> UpdateAssignmentSettingAsync(UpdateAssignmentSettingRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<AssignmentHistoryItem>> GetAssignmentHistoryAsync(int? assigneeId, DateTimeOffset? from, DateTimeOffset? to, CancellationToken ct = default);
    Task<IReadOnlyList<AgentGroupOption>> GetAgentGroupsAsync(CancellationToken ct = default);
    Task ReassignUnavailableTicketsAsync(CancellationToken ct = default);
    Task ProcessSlaEscalationsAsync(CancellationToken ct = default);
    Task<TicketEscalationResponse?> EscalateAsync(int id, int actorId, CancellationToken ct = default);
    Task<IReadOnlyList<TicketEscalationResponse>?> GetTicketEscalationsAsync(int id, CancellationToken ct = default);
    Task<IReadOnlyList<PendingEscalationResponse>?> GetPendingEscalationsAsync(CancellationToken ct = default);
    Task<bool> RejectEscalationAsync(int id, RejectEscalationRequest request, int actorId, CancellationToken ct = default, bool isAdmin = false);
    Task<TicketEscalationResponse?> AcceptEscalationAsync(
        int id,
        AcceptEscalationRequest request,
        int actorId,
        bool isAdmin,
        CancellationToken ct = default);
    Task<TicketAttachmentUploadResponse?> UploadAttachmentAsync(int ticketId, int userId, bool isStaff, string fileName, Stream content, long sizeBytes, CancellationToken ct = default);
    Task<TicketAttachmentFile?> OpenAttachmentAsync(int ticketId, int attachmentId, int userId, bool isStaff, CancellationToken ct = default);
    Task<IReadOnlyList<TicketHistoryResponse>?> GetHistoryAsync(int id, int userId, bool isStaff, CancellationToken ct = default, int? skip = null, int? take = null);
    Task<IReadOnlyList<TicketMessageResponse>?> GetMessagesAsync(int id, int userId, bool isStaff, CancellationToken ct = default, int? skip = null, int? take = null);
    Task<TicketMessageResponse?> CreateMessageAsync(int id, CreateTicketMessageRequest request, int authorId, bool isStaff, CancellationToken ct = default);
    Task<IReadOnlyList<AssetTicketHistoryItem>?> GetAssetTicketHistoryAsync(
        int assetId,
        string? search,
        int? typeId,
        int? statusId,
        int? criticalityLevelId,
        int? assigneeId,
        DateOnly? dateFrom,
        DateOnly? dateTo,
        CancellationToken ct = default);
    Task<ServiceDeskHeadSettingResponse?> GetServiceDeskHeadAsync(CancellationToken ct = default);
    Task<ServiceDeskHeadSettingResponse?> SetServiceDeskHeadAsync(SetServiceDeskHeadRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<EscalationRuleResponse>> GetEscalationRulesAsync(CancellationToken ct = default);
    Task<EscalationRuleResponse?> SetEscalationRuleAsync(int ticketTypeId, UpdateEscalationRuleRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<EscalationManagerOption>> GetEscalationManagerOptionsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<EscalationHistoryResponse>> GetEscalationHistoryAsync(CancellationToken ct = default);
}
