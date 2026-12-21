using System.Text.Json;
using itsm.Application.Common.Interfaces;
using itsm.Application.Common.Models;
using itsm.Domain.Constants;
using itsm.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace itsm.Infrastructure.Persistence.Services;

public sealed class TicketService(ItsmDbContext db, ITicketAttachmentStorage attachmentStorage) : ITicketService
{
    private INotificationService? notificationService;

    public TicketService(
        ItsmDbContext db,
        ITicketAttachmentStorage attachmentStorage,
        INotificationService notificationService)
        : this(db, attachmentStorage)
    {
        this.notificationService = notificationService;
    }

    private const string RepairTypeCode = "repair";
    private const string ClosedStatusCode = "closed";
    private const string ReviewStatusCode = "review";
    private const string PendingStatusCode = "pending";
    private const string EscalatedStatusCode = "escalated";
    private const string InProgressStatusCode = "in_progress";
    private const long MaxAttachmentSizeBytes = 10 * 1024 * 1024;

    public async Task<IReadOnlyList<TicketResponse>> GetQueueAsync(
        bool includeClosed = false,
        string? statusCode = null,
        string? search = null,
        IReadOnlyList<string>? statusCodes = null,
        CancellationToken ct = default)
    {
        var query = TicketQuery();
        if (statusCodes is { Count: > 0 })
            query = query.Where(ticket => statusCodes.Contains(ticket.Status.Code));
        else if (!string.IsNullOrWhiteSpace(statusCode))
            query = query.Where(ticket => ticket.Status.Code == statusCode);
        else if (!includeClosed)
            query = query.Where(ticket => ticket.Status.Code != ClosedStatusCode);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = $"%{search.Trim()}%";
            query = query.Where(ticket =>
                EF.Functions.ILike(ticket.TicketNumber, term)
                || EF.Functions.ILike(ticket.Title, term)
                || EF.Functions.ILike(ticket.Creator.FullName, term)
                || (ticket.Requester != null && EF.Functions.ILike(ticket.Requester.FullName, term)));
        }

        var tickets = await query
            .OrderByDescending(ticket => ticket.CreatedAt)
            .ToListAsync(ct);

        return tickets.Select(ToResponse).ToArray();
    }

    public async Task<IReadOnlyList<TicketResponse>> GetMyTicketsAsync(int userId, CancellationToken ct = default)
    {
        var tickets = await TicketQuery()
            .Where(ticket => ticket.CreatorId == userId || ticket.RequesterId == userId)
            .OrderByDescending(ticket => ticket.CreatedAt)
            .ToListAsync(ct);

        return tickets.Select(ToResponse).ToArray();
    }

    public async Task<IReadOnlyList<PortalTicketTypeResponse>> GetPortalTicketTypesAsync(CancellationToken ct = default) =>
        await db.TicketTypes
            .AsNoTracking()
            .Where(type => !type.IsArchived && type.IsPortalAvailable && type.Code != RepairTypeCode)
            .OrderBy(type => type.Id)
            .Select(type => new PortalTicketTypeResponse(type.Id, type.Name, false))
            .ToArrayAsync(ct);

    public async Task<IReadOnlyList<RepairAssetOptionResponse>> GetRepairAssetsAsync(
        int userId,
        CancellationToken ct = default) =>
        await db.Assets
            .AsNoTracking()
            .Where(asset => asset.AssetClass != null)
            .OrderBy(asset => asset.AssetClass!.Name)
            .ThenBy(asset => asset.Name)
            .Select(asset => new RepairAssetOptionResponse(
                asset.Id,
                asset.InventoryNumber,
                asset.SerialNumber,
                asset.Name,
                asset.AssetClass!.Code,
                asset.AssetClass!.Name,
                asset.AssignedUserId))
            .ToArrayAsync(ct);

    public async Task<TicketLookupsResponse> GetLookupsAsync(CancellationToken ct = default)
    {
        var types = await db.TicketTypes
            .AsNoTracking()
            .Where(type => !type.IsArchived)
            .OrderBy(type => type.Id)
            .Select(type => new TicketTypeLookup(type.Id, type.Code ?? string.Empty, type.Name))
            .ToArrayAsync(ct);
        var statuses = await db.TicketStatuses
            .AsNoTracking()
            .OrderBy(status => status.SortOrder)
            .ThenBy(status => status.Id)
            .Select(status => new TicketStatusLookup(status.Id, status.Code ?? string.Empty, status.Name))
            .ToArrayAsync(ct);
        var transitions = await (
            from transition in db.TicketStatusTransitions.AsNoTracking()
            join source in db.TicketStatuses.AsNoTracking()
                on transition.FromStatusId equals source.Id
            join target in db.TicketStatuses.AsNoTracking()
                on transition.ToStatusId equals target.Id
            orderby source.SortOrder, target.SortOrder, transition.ToStatusId
            select new TicketStatusTransitionLookup(
                transition.FromStatusId,
                transition.ToStatusId,
                source.Name,
                target.Name))
            .ToArrayAsync(ct);
        var assignees = await db.Users
            .AsNoTracking()
            .Where(user => user.IsActive
               && user.RoleMappings.Any(mapping => mapping.Role.Code == "agent"))
            .OrderBy(user => user.FullName)
            .ThenBy(user => user.Id)
            .Select(user => new TicketAssigneeLookup(user.Id, user.FullName))
            .ToArrayAsync(ct);
        return new TicketLookupsResponse(types, statuses, transitions, assignees);
    }

    public async Task<IReadOnlyList<RequesterOptionResponse>> GetRequesterOptionsAsync(CancellationToken ct = default) =>
        await db.Users
            .AsNoTracking()
            .Where(user => user.IsActive)
            .OrderBy(user => user.FullName)
            .ThenBy(user => user.Username)
            .Select(user => new RequesterOptionResponse(
                user.Id,
                user.Username,
                user.FullName,
                user.Department,
                user.Email))
            .ToArrayAsync(ct);

    public async Task<TicketResponse?> GetByIdAsync(
        int id,
        int userId,
        bool isStaff,
        CancellationToken ct = default)
    {
        var ticket = await TicketQuery()
            .FirstOrDefaultAsync(ticket => ticket.Id == id, ct);

        if (ticket is null || (!isStaff && ticket.CreatorId != userId && ticket.RequesterId != userId))
            return null;

        return ToResponse(ticket);
    }

    public async Task<TicketResponse> CreateAsync(
        CreateTicketRequest request,
        int creatorId,
        bool isStaff,
        bool isEngineer,
        CancellationToken ct = default)
    {
        var type = await db.TicketTypes.FirstOrDefaultAsync(type => type.Id == request.TypeId && !type.IsArchived, ct)
            ?? throw new ArgumentException("Тип заявки не найден.");

        if (!isStaff && !type.IsPortalAvailable && type.Code != RepairTypeCode)
            throw new UnauthorizedAccessException("Создание заявок этого типа недоступно пользователю портала.");

        var formTemplate = await db.FormTemplates
            .AsNoTracking()
            .Where(item => item.TenantId == type.TenantId && item.TicketTypeId == type.Id)
            .OrderByDescending(item => item.UpdatedAt)
            .ThenByDescending(item => item.Id)
            .FirstOrDefaultAsync(ct);
        var commonFormTemplate = await db.FormTemplates
            .AsNoTracking()
            .Where(item => item.TenantId == type.TenantId && item.TicketTypeId == null)
            .OrderByDescending(item => item.UpdatedAt)
            .ThenByDescending(item => item.Id)
            .FirstOrDefaultAsync(ct);
        var formSchema = TicketFormSchemaComposer.Compose(
            type.Id,
            type.Name,
            commonFormTemplate?.FieldsSchema ?? TicketFormSchemaComposer.CreateCommon(),
            TicketFormSchemaComposer.CreateDefault(type),
            formTemplate?.FieldsSchema ?? TicketFormSchemaComposer.CreateDefault(type));
        var dictionaryCodes = TicketFormSchemaComposer.GetFields(formSchema)
            .Select(field => TicketFormSchemaComposer.TryGetProperty(field, "dictionaryCode", out var code)
                && code.ValueKind == JsonValueKind.String ? code.GetString() : null)
            .Where(code => !string.IsNullOrWhiteSpace(code))
            .Select(code => code!)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var dictionaries = new List<itsm.Domain.Entities.Dictionary>();
        if (dictionaryCodes.Length > 0)
        {
            dictionaries = await db.Dictionaries.AsNoTracking()
                .Include(dictionary => dictionary.Values.Where(value => !value.IsArchived))
                .Where(dictionary => dictionary.TenantId == type.TenantId
                    && !dictionary.IsArchived && dictionaryCodes.Contains(dictionary.Code))
                .ToListAsync(ct);
        }
        var dictionaryValues = new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal);
        foreach (var dictionary in dictionaries)
            dictionaryValues[dictionary.Code] = dictionary.Values.Select(value => value.Name).ToHashSet(StringComparer.Ordinal);

        if (TicketFormInputValidator.Validate(
                formSchema,
                request,
                isStaff,
                type.Code == RepairTypeCode,
                dictionaryValues) is { } validationError)
            throw new ArgumentException(validationError);

        Asset? asset = null;
        if (request.AssetId is int assetId)
        {
            asset = await db.Assets.FirstOrDefaultAsync(item => item.Id == assetId, ct)
                ?? throw new ArgumentException("Актив не найден.");
        }

        var isRepair = type.Code == RepairTypeCode;
        if (isRepair && request.AssetId is null)
            throw new ArgumentException("Для заявки на ремонт необходимо указать актив.");

        if (isRepair && !isStaff)
            throw new UnauthorizedAccessException("Создать заявку на ремонт может только сотрудник службы поддержки.");

        if (isRepair && asset!.LifecycleStage is not (AssetLifecycleStages.InStock or AssetLifecycleStages.InUse))
            throw new InvalidOperationException("Заявку на ремонт можно создать только для актива на складе или в эксплуатации.");
        if (isRepair && asset!.LifecycleStage == AssetLifecycleStages.InStock && asset.WarehouseId is null)
            throw new InvalidOperationException("Для заявки на ремонт актив на складе должен быть привязан к складу.");
        if (isRepair && asset!.LifecycleStage == AssetLifecycleStages.InUse
            && (asset.AssignedUserId is not int assignedUserId
                || !await db.Users.AnyAsync(user => user.Id == assignedUserId && user.IsActive, ct)))
            throw new InvalidOperationException("Для заявки на ремонт актив в эксплуатации должен быть закреплен за активным сотрудником.");
        if (isRepair && await db.Tickets.AnyAsync(ticket =>
                ticket.AssetId == asset!.Id
                && ticket.Type.Code == RepairTypeCode
                && ticket.Status.Code != ClosedStatusCode, ct))
            throw new InvalidOperationException("Для этого актива уже есть незакрытая заявка на ремонт.");

        var initialStatusId = await db.TicketStatuses
            .Where(status => status.Code == "new")
            .Select(status => (int?)status.Id)
            .FirstOrDefaultAsync(ct)
            ?? throw new InvalidOperationException("Не настроен начальный статус заявок.");

        var requesterId = creatorId;
        if (request.RequesterId is int requestedRequesterId)
        {
            if (!isStaff)
                throw new UnauthorizedAccessException("Указывать заявителя может только сотрудник службы поддержки.");

            var requester = await db.Users
                .Where(user => user.Id == requestedRequesterId && user.IsActive)
                .Select(user => new { user.Id })
                .FirstOrDefaultAsync(ct)
                ?? throw new ArgumentException("Заявитель не найден.");

            requesterId = requester.Id;
        }

        var now = DateTimeOffset.UtcNow;
        var tenantId = db.GetCurrentTenantId();
        var ticketNumber = await GenerateTicketNumberAsync(tenantId, ct);
        var priority = request.Priority.Trim();
        var normalizedPriority = priority.ToLowerInvariant();
        var criticality = await db.CriticalityLevels.FirstOrDefaultAsync(
            level => level.Code.ToLower() == normalizedPriority
                || level.Name.ToLower() == normalizedPriority,
            ct);

        var ticket = new Ticket
        {
            Title = request.Title.Trim(),
            Description = request.Description.Trim(),
            TypeId = type.Id,
            StatusId = initialStatusId,
            Priority = priority,
            CriticalityLevelId = criticality?.Id,
            CreatorId = creatorId,
            RequesterId = requesterId,
            TenantId = tenantId,
            TicketNumber = ticketNumber,
            AssetId = request.AssetId,
            CustomFieldsData = CloneObject(request.CustomFieldsData),
            CreatedAt = now,
            UpdatedAt = now
        };
        if (criticality is not null)
            await ConfigureSlaAsync(ticket, criticality.Id, now, ct);

        db.Tickets.Add(ticket);
        var assetHistory = new List<AssetHistoryLog>();

        if (isRepair && isStaff)
        {
            var previousStage = asset!.LifecycleStage;
            asset.LifecycleStage = AssetLifecycleStages.InRepair;
            assetHistory.Add(new AssetHistoryLog
            {
                AssetId = asset.Id,
                UserId = creatorId,
                ActionType = AssetHistoryActionTypes.TicketCreated,
                Details = JsonSerializer.Serialize(new { ticketType = RepairTypeCode }),
                Comment = ticket.Title,
                ChangedAt = now
            });
            assetHistory.Add(new AssetHistoryLog
            {
                AssetId = asset.Id,
                UserId = creatorId,
                ActionType = AssetHistoryActionTypes.StageChanged,
                OldStatus = previousStage,
                NewStatus = asset.LifecycleStage,
                Details = JsonSerializer.Serialize(new { old = previousStage, @new = asset.LifecycleStage }),
                ChangedAt = now
            });
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.SaveChangesAsync(ct);
        foreach (var history in assetHistory)
            history.TicketId = ticket.Id;
        db.AssetHistoryLogs.AddRange(assetHistory);
        db.TicketAuditLogs.Add(new TicketAuditLog
        {
            TicketId = ticket.Id,
            UserId = creatorId,
            FieldName = "created",
            NewValue = ticket.StatusId.ToString(),
            ChangedAt = now
        });
        if (await IsAutoAssignmentEnabledAsync(ct)
            && ticket.Type.Code != RepairTypeCode
            && await PickLeastLoadedAgentAsync(type.AssignmentGroupId, null, ct) is { } autoAssignee)
        {
            ticket.AssigneeId = autoAssignee.UserId;
            ticket.AssigneeGroupId = type.AssignmentGroupId;
            db.TicketAuditLogs.Add(new TicketAuditLog
            {
                TicketId = ticket.Id,
                UserId = creatorId,
                FieldName = "assigneeId",
                OldValue = null,
                NewValue = autoAssignee.UserId.ToString(),
                ChangedAt = now
            });
            db.TicketAuditLogs.Add(new TicketAuditLog
            {
                TicketId = ticket.Id,
                UserId = creatorId,
                FieldName = "autoAssigned",
                NewValue = JsonSerializer.Serialize(new
                {
                    assigneeId = autoAssignee.UserId,
                    openTickets = autoAssignee.OpenTickets,
                    strategy = "least-loaded"
                }),
                ChangedAt = now
            });
        }

        if (requesterId != creatorId)
        {
            db.TicketAuditLogs.Add(new TicketAuditLog
            {
                TicketId = ticket.Id,
                UserId = creatorId,
                FieldName = "requesterId",
                OldValue = null,
                NewValue = requesterId.ToString(),
                ChangedAt = now
            });
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        var savedTicket = await TicketQuery()
            .FirstAsync(item => item.Id == ticket.Id, ct);
        return ToResponse(savedTicket);
    }

    public async Task<TicketResponse?> UpdateAsync(
        int id,
        UpdateTicketRequest request,
        int actorId,
        CancellationToken ct = default)
    {
        var ticket = await TicketQuery().FirstOrDefaultAsync(item => item.Id == id, ct);
        if (ticket is null)
            return null;

        if (request.Priority is not null)
        {
            var priority = request.Priority.Trim();
            if (priority.Length == 0)
                throw new ArgumentException("Приоритет не может быть пустым.");

            AddAudit(ticket, actorId, "priority", ticket.Priority, priority);
            var normalizedPriority = priority.ToLowerInvariant();
            ticket.CriticalityLevel = await db.CriticalityLevels.FirstOrDefaultAsync(
                level => level.Code.ToLower() == normalizedPriority || level.Name.ToLower() == normalizedPriority, ct);
            ticket.CriticalityLevelId = ticket.CriticalityLevel?.Id;
            ticket.Priority = priority;
        }

        if (request.AssigneeId.ValueKind != JsonValueKind.Undefined)
        {
            await EnsureManualAssignerAsync(actorId, ct);
            if (ticket.Status.Code == ClosedStatusCode)
                throw new InvalidOperationException("В закрытой заявке нельзя изменить исполнителя.");

            int? assigneeId = request.AssigneeId.ValueKind switch
            {
                JsonValueKind.Null => null,
                JsonValueKind.Number when request.AssigneeId.TryGetInt32(out var parsedId) => parsedId,
                _ => throw new ArgumentException("assigneeId должен быть целым числом или null.")
            };

            if (assigneeId is int userId)
                await ValidateActiveAgentAsync(userId, ct);

            AddAudit(ticket, actorId, "assigneeId", ticket.AssigneeId?.ToString(), assigneeId?.ToString());
            ticket.AssigneeId = assigneeId;
            ticket.AssigneeGroupId = null;
            ticket.Assignee = assigneeId is int assignedUserId
                ? await db.Users.FirstAsync(user => user.Id == assignedUserId, ct)
                : null;
        }

        if (request.CustomFieldsData is JsonElement fields)
        {
            if (fields.ValueKind != JsonValueKind.Object)
                throw new ArgumentException("customFieldsData должен быть JSON-объектом.");

            AddAudit(
                ticket,
                actorId,
                "customFieldsData",
                ticket.CustomFieldsData?.GetRawText(),
                fields.GetRawText());
            ticket.CustomFieldsData = fields.Clone();
        }

        ticket.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        var updatedTicket = await TicketQuery().FirstAsync(item => item.Id == ticket.Id, ct);
        return ToResponse(updatedTicket);
    }

    public async Task<TicketResponse?> ReviewPortalTicketAsync(
        int id,
        ReviewPortalTicketRequest request,
        int actorId,
        CancellationToken ct = default)
    {
        var ticket = await TicketQuery().FirstOrDefaultAsync(item => item.Id == id, ct);
        if (ticket is null)
            return null;

        if (ticket.CreatorId != actorId && ticket.RequesterId != actorId)
            throw new UnauthorizedAccessException("Можно проверять только собственные заявки.");
        if (ticket.Status.Code != ReviewStatusCode)
            throw new InvalidOperationException("Заявку можно проверить только в статусе «Проверка».");

        var targetStatusCode = request.Accepted ? ClosedStatusCode : PendingStatusCode;
        var targetStatusId = await db.TicketStatuses
            .Where(status => status.TenantId == ticket.TenantId && status.Code == targetStatusCode)
            .Select(status => (int?)status.Id)
            .FirstOrDefaultAsync(ct)
            ?? throw new InvalidOperationException($"Статус '{targetStatusCode}' не найден.");

        var updated = await ChangeStatusAsync(
            id,
            new ChangeTicketStatusRequest { StatusId = targetStatusId },
            actorId,
            ["portal_user"],
            ct);
        if (updated is null)
            return null;

        if (!request.Accepted && !string.IsNullOrWhiteSpace(request.Comment))
        {
            await CreateMessageAsync(
                id,
                new CreateTicketMessageRequest
                {
                    MessageBody = request.Comment.Trim(),
                    IsInternal = false
                },
                actorId,
                isStaff: false,
                ct);
        }

        return updated;
    }

    public async Task<TicketResponse?> ChangeStatusAsync(
        int id,
        ChangeTicketStatusRequest request,
        int actorId,
        IReadOnlyCollection<string> roleCodes,
        CancellationToken ct = default)
    {
        var ticket = await TicketQuery().FirstOrDefaultAsync(item => item.Id == id, ct);
        if (ticket is null)
            return null;

        var targetStatus = await db.TicketStatuses.FirstOrDefaultAsync(status => status.Id == request.StatusId, ct)
            ?? throw new ArgumentException("Статус заявки не найден.");
        if (ticket.StatusId == targetStatus.Id)
            throw new InvalidOperationException("Заявка уже находится в указанном статусе.");

        var isPortalOnly = roleCodes.Count == 1
            && roleCodes.Contains("portal_user", StringComparer.Ordinal);
        var isPortalReviewTransition = isPortalOnly
            && (ticket.CreatorId == actorId || ticket.RequesterId == actorId)
            && ticket.Status.Code == ReviewStatusCode
            && targetStatus.Code is ClosedStatusCode or PendingStatusCode;
        if (isPortalOnly && !isPortalReviewTransition)
            throw new UnauthorizedAccessException("Пользователь портала может проверять только собственные заявки в статусе «Проверка».");

        var isRepair = ticket.Type.Code == RepairTypeCode;
        var canDirectlyCloseRepair = isRepair
            && targetStatus.Code == ClosedStatusCode
            && roleCodes.Any(role => role is "agent" or "admin" or "tenant_owner");

        var transition = await db.TicketStatusTransitions
            .FirstOrDefaultAsync(item => item.FromStatusId == ticket.StatusId && item.ToStatusId == targetStatus.Id, ct);
        if (transition is null && !canDirectlyCloseRepair && !isPortalReviewTransition)
            throw new InvalidOperationException("Переход между указанными статусами не разрешен.");
        if (transition?.RequiredRoleCode is not null
            && !roleCodes.Contains(transition.RequiredRoleCode, StringComparer.Ordinal)
            && !canDirectlyCloseRepair
            && !isPortalReviewTransition)
            throw new UnauthorizedAccessException("Для перехода в этот статус недостаточно прав.");
        if (isRepair && targetStatus.Code == InProgressStatusCode)
        {
            var asset = await db.Assets.FirstOrDefaultAsync(item => item.Id == ticket.AssetId, ct)
                ?? throw new InvalidOperationException("У заявки на ремонт отсутствует связанный актив.");
            if (asset.LifecycleStage != AssetLifecycleStages.InRepair)
            {
                if (asset.LifecycleStage is not (AssetLifecycleStages.InStock or AssetLifecycleStages.InUse))
                    throw new InvalidOperationException("Перед началом ремонта актив должен быть на складе или в эксплуатации.");

                var previousStage = asset.LifecycleStage;
                asset.LifecycleStage = AssetLifecycleStages.InRepair;
                db.AssetHistoryLogs.Add(new AssetHistoryLog
                {
                    AssetId = asset.Id,
                    UserId = actorId,
                    TicketId = ticket.Id,
                    ActionType = AssetHistoryActionTypes.StageChanged,
                    OldStatus = previousStage,
                    NewStatus = asset.LifecycleStage,
                    Details = JsonSerializer.Serialize(new { old = previousStage, @new = asset.LifecycleStage }),
                    Comment = "Инженер подтвердил начало ремонта.",
                    ChangedAt = DateTimeOffset.UtcNow
                });
            }
        }
        if (targetStatus.Code == ClosedStatusCode && isRepair)
        {
            if (string.IsNullOrWhiteSpace(request.RepairResolution) || request.RepairOutcome is null)
                throw new ArgumentException("При закрытии заявки на ремонт необходимо указать результат и исход ремонта.");

            var asset = await db.Assets.FirstOrDefaultAsync(item => item.Id == ticket.AssetId, ct)
                ?? throw new InvalidOperationException("У заявки на ремонт отсутствует связанный актив.");
            if (asset.LifecycleStage != AssetLifecycleStages.InRepair)
                throw new InvalidOperationException("Закрыть заявку на ремонт можно только для актива на этапе «В ремонте».");

            string newStage;
            switch (request.RepairOutcome.Value)
            {
                case RepairOutcome.ReturnToExploitation:
                    if (request.RepairToWarehouseCode is not null)
                        throw new ArgumentException("Для возврата в эксплуатацию нельзя указывать склад назначения.");

                    var existingAssigneeIsActive = asset.AssignedUserId is int existingAssigneeId
                        && await db.Users.AnyAsync(user => user.Id == existingAssigneeId && user.IsActive, ct);
                    if (existingAssigneeIsActive && request.RepairToUserId is int requestedAssigneeId
                        && requestedAssigneeId != asset.AssignedUserId)
                        throw new ArgumentException("Для возврата в эксплуатацию будет сохранен текущий сотрудник актива.");

                    var exploitationAssigneeId = existingAssigneeIsActive
                        ? asset.AssignedUserId
                        : request.RepairToUserId;
                    if (exploitationAssigneeId is not int exploitationUserId)
                        throw new ArgumentException("Для возврата в эксплуатацию укажите сотрудника.");
                    if (!existingAssigneeIsActive
                        && !await db.Users.AnyAsync(user => user.Id == exploitationUserId && user.IsActive, ct))
                        throw new ArgumentException("Сотрудник для возврата актива не найден.");

                    asset.AssignedUserId = exploitationUserId;
                    asset.WarehouseId = null;
                    newStage = AssetLifecycleStages.InUse;
                    break;

                case RepairOutcome.TransferToWarehouse:
                    if (request.RepairToUserId is not null)
                        throw new ArgumentException("Для возврата на склад нельзя указывать сотрудника.");

                    int? requestedWarehouseId = null;
                    if (request.RepairToWarehouseCode is string requestedWarehouseCode)
                    {
                        requestedWarehouseId = await db.DictionaryValues
                            .Where(value => value.Code == requestedWarehouseCode
                                && !value.IsArchived
                                && !value.Dictionary.IsArchived
                                && value.Dictionary.TenantId == db.GetCurrentTenantId()
                                && value.Dictionary.Code == "warehouses")
                            .Select(value => (int?)value.Id)
                            .FirstOrDefaultAsync(ct);
                        if (requestedWarehouseId is null)
                            throw new FieldValidationException(
                                nameof(request.RepairToWarehouseCode),
                                $"Активный склад с кодом '{requestedWarehouseCode}' не найден.");
                    }

                    var existingWarehouseIsValid = asset.WarehouseId is int existingWarehouseId
                        && await db.DictionaryValues.AnyAsync(value =>
                            value.Id == existingWarehouseId
                            && !value.IsArchived
                            && !value.Dictionary.IsArchived
                            && value.Dictionary.TenantId == db.GetCurrentTenantId()
                            && value.Dictionary.Code == "warehouses", ct);
                    if (existingWarehouseIsValid && requestedWarehouseId is int requestedId
                        && requestedId != asset.WarehouseId)
                        throw new ArgumentException("Для возврата на склад будет сохранен текущий склад актива.");

                    var warehouseId = existingWarehouseIsValid
                        ? asset.WarehouseId
                        : requestedWarehouseId;
                    if (warehouseId is not int returnWarehouseId)
                        throw new FieldValidationException(
                            nameof(request.RepairToWarehouseCode), "Для возврата на склад укажите код склада.");

                    asset.WarehouseId = returnWarehouseId;
                    asset.AssignedUserId = null;
                    newStage = AssetLifecycleStages.InStock;
                    break;

                case RepairOutcome.Retire:
                    if (request.RepairToUserId is not null || request.RepairToWarehouseCode is not null)
                        throw new ArgumentException("Для списания нельзя указывать сотрудника или склад назначения.");

                    asset.AssignedUserId = null;
                    asset.WarehouseId = null;
                    newStage = AssetLifecycleStages.Decommissioned;
                    break;

                default:
                    throw new ArgumentOutOfRangeException(nameof(request.RepairOutcome));
            }

            var oldStage = asset.LifecycleStage;
            asset.LifecycleStage = newStage;
            var assignedWarehouseCode = asset.WarehouseId is int assignedWarehouseId
                ? await db.DictionaryValues
                    .Where(value => value.Id == assignedWarehouseId
                        && value.Dictionary.TenantId == db.GetCurrentTenantId()
                        && value.Dictionary.Code == "warehouses")
                    .Select(value => value.Code)
                    .FirstOrDefaultAsync(ct)
                : null;
            db.AssetHistoryLogs.Add(new AssetHistoryLog
            {
                AssetId = asset.Id,
                UserId = actorId,
                TicketId = ticket.Id,
                ActionType = AssetHistoryActionTypes.TicketClosed,
                OldStatus = oldStage,
                NewStatus = newStage,
                Details = JsonSerializer.Serialize(new
                {
                    repairOutcome = request.RepairOutcome.Value.ToString(),
                    repairResolution = request.RepairResolution.Trim(),
                    assignedUserId = asset.AssignedUserId,
                    warehouseCode = assignedWarehouseCode
                }),
                Comment = request.RepairResolution.Trim(),
                ChangedAt = DateTimeOffset.UtcNow
            });
            db.TicketMessages.Add(new TicketMessage
            {
                TicketId = ticket.Id,
                AuthorId = actorId,
                MessageBody = request.RepairResolution.Trim(),
                IsInternal = false,
                SourceType = "system",
                CreatedAt = DateTimeOffset.UtcNow
            });
        }
        else if (request.RepairResolution is not null
            || request.RepairOutcome is not null
            || request.RepairToUserId is not null
            || request.RepairToWarehouseCode is not null)
        {
            throw new ArgumentException("Результат ремонта и назначения можно передавать только при закрытии заявки на ремонт.");
        }

        var oldStatusId = ticket.StatusId;
        var now = DateTimeOffset.UtcNow;
        RecordSlaBreaches(ticket, now);
        var wasSlaPaused = ticket.IsSlaPaused;
        if (!wasSlaPaused && targetStatus.IsSlaPausing)
        {
            ticket.SlaPausedAt = now;
        }
        else if (wasSlaPaused && !targetStatus.IsSlaPausing)
        {
            ResumeSlaTimers(ticket, now);
        }

        ticket.StatusId = targetStatus.Id;
        ticket.Status = targetStatus;
        ticket.IsSlaPaused = targetStatus.IsSlaPausing;
        ticket.SlaTimerPaused = targetStatus.IsSlaPausing;
        if (ticket.SlaReactionDeadline is not null && targetStatus.Code == InProgressStatusCode)
            StopReactionTimer(ticket, now);
        if (targetStatus.Code == InProgressStatusCode)
            StartResolutionTimer(ticket, now);
        if (targetStatus.Code == ClosedStatusCode)
            StopResolutionTimer(ticket, now);
        RecordSlaBreaches(ticket, now);
        ticket.UpdatedAt = now;
        AddAudit(ticket, actorId, "statusId", oldStatusId.ToString(), targetStatus.Id.ToString());

        await db.SaveChangesAsync(ct);
        await NotifyRecipientsAsync(
            ticket,
            actorId,
            "TicketStatusChanged",
            $"Статус заявки «{ticket.Title}» изменён на «{targetStatus.Name}».",
            ct);
        var updatedTicket = await TicketQuery().FirstAsync(item => item.Id == ticket.Id, ct);
        return ToResponse(updatedTicket);
    }

    public async Task<TicketResponse?> AssignAsync(
        int id,
        AssignTicketRequest request,
        int actorId,
        CancellationToken ct = default)
    {
        var ticket = await TicketQuery().FirstOrDefaultAsync(item => item.Id == id, ct);
        if (ticket is null)
            return null;

        await EnsureManualAssignerAsync(actorId, ct);
        if (ticket.Status.Code == ClosedStatusCode)
            throw new InvalidOperationException("В закрытой заявке нельзя изменить исполнителя.");

        await ValidateActiveAgentAsync(request.AssigneeId, ct);
        var oldAssigneeId = ticket.AssigneeId;
        ticket.AssigneeId = request.AssigneeId;
        ticket.Assignee = await db.Users.FirstAsync(user => user.Id == request.AssigneeId, ct);
        ticket.AssigneeGroupId = null;
        ticket.UpdatedAt = DateTimeOffset.UtcNow;
        AddAudit(ticket, actorId, "assigneeId", oldAssigneeId?.ToString(), request.AssigneeId.ToString());

        await db.SaveChangesAsync(ct);
        if (request.AssigneeId != actorId)
        {
            await CreateNotificationAsync(
                request.AssigneeId,
                "TicketAssigned",
                $"Вам назначена заявка «{ticket.Title}».",
                ticket.Id,
                ct);
        }
        var updatedTicket = await TicketQuery().FirstAsync(item => item.Id == ticket.Id, ct);
        return ToResponse(updatedTicket);
    }

    public async Task<AutoAssignResponse?> AutoAssignAsync(int id, int actorId, CancellationToken ct = default)
    {
        var ticket = await TicketQuery().FirstOrDefaultAsync(item => item.Id == id, ct);
        if (ticket is null)
            return null;

        await EnsureManualAssignerAsync(actorId, ct);
        if (ticket.Status.Code == ClosedStatusCode)
            throw new InvalidOperationException("Закрытую заявку нельзя перераспределить.");

        var groupId = ticket.Type.AssignmentGroupId;
        var candidate = await PickLeastLoadedAgentAsync(groupId, null, ct)
            ?? throw new InvalidOperationException("Нет доступных активных инженеров для назначения.");

        var oldAssigneeId = ticket.AssigneeId;
        if (oldAssigneeId == candidate.UserId && ticket.AssigneeGroupId == groupId)
            return new AutoAssignResponse(
                ticket.Id,
                candidate.UserId,
                candidate.FullName,
                candidate.OpenTickets,
                "Наименее загруженный инженер уже назначен на заявку.");

        ticket.AssigneeId = candidate.UserId;
        ticket.Assignee = await db.Users.FirstAsync(user => user.Id == candidate.UserId, ct);
        ticket.AssigneeGroupId = groupId;
        ticket.UpdatedAt = DateTimeOffset.UtcNow;
        AddAudit(ticket, actorId, "assigneeId", oldAssigneeId?.ToString(), candidate.UserId.ToString());
        AddAudit(
            ticket,
            actorId,
            "autoAssigned",
            oldAssigneeId?.ToString(),
            JsonSerializer.Serialize(new
            {
                assigneeId = candidate.UserId,
                openTickets = candidate.OpenTickets,
                strategy = "least-loaded"
            }));

        await db.SaveChangesAsync(ct);
        return new AutoAssignResponse(
            ticket.Id,
            candidate.UserId,
            candidate.FullName,
            candidate.OpenTickets,
            "Назначен наименее загруженный инженер.");
    }

    public async Task<AssignmentSettingResponse> GetAssignmentSettingAsync(CancellationToken ct = default)
    {
        var setting = await db.AssignmentSettings
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == 1, ct);
        var manualAssignerName = setting?.ManualAssignerUserId is int manualAssignerId
            ? await db.Users.Where(user => user.Id == manualAssignerId).Select(user => user.FullName).FirstOrDefaultAsync(ct)
            : null;
        var activeAgents = await CountActiveAgentsAsync(ct);

        return new AssignmentSettingResponse(
            setting?.Mode ?? "auto",
            setting?.ManualAssignerUserId,
            manualAssignerName,
            activeAgents);
    }

    public async Task<AssignmentSettingResponse> UpdateAssignmentSettingAsync(
        UpdateAssignmentSettingRequest request,
        CancellationToken ct = default)
    {
        if (request.ManualAssignerUserId is int manualAssignerId && !await db.Users.AnyAsync(user =>
            user.Id == manualAssignerId && user.IsActive && user.RoleMappings.Any(mapping =>
                mapping.Role.Code == "admin" || mapping.Role.Code == "tenant_owner" || mapping.Role.Code == "manager"), ct))
            throw new ArgumentException("Ответственным руководителем может быть только активный администратор или менеджер.");

        var setting = await db.AssignmentSettings.FirstOrDefaultAsync(item => item.Id == 1, ct);
        if (setting is null)
        {
            setting = new AssignmentSetting { Id = 1, TenantId = db.CurrentTenantId, Mode = request.Mode, ManualAssignerUserId = request.ManualAssignerUserId };
            db.AssignmentSettings.Add(setting);
        }
        else
        {
            setting.Mode = request.Mode;
            setting.ManualAssignerUserId = request.ManualAssignerUserId;
            setting.UpdatedAt = DateTimeOffset.UtcNow;
        }

        await db.SaveChangesAsync(ct);
        return await GetAssignmentSettingAsync(ct);
    }

    private async Task EnsureManualAssignerAsync(int actorId, CancellationToken ct)
    {
        var setting = await db.AssignmentSettings.FirstOrDefaultAsync(item => item.Id == 1, ct);
        var canAssign = await db.UserRoleMappings.AnyAsync(mapping =>
            mapping.UserId == actorId
            && mapping.User.IsActive
            && (mapping.Role.Code == "admin"
                || mapping.Role.Code == "tenant_owner"
                || mapping.Role.Code == "manager"), ct);
        if (!canAssign)
            throw new UnauthorizedAccessException("Назначать исполнителя может только активный администратор, владелец тенанта или руководитель.");

        if (setting?.ManualAssignerUserId is int id && actorId != id)
            throw new UnauthorizedAccessException("Ручное назначение разрешено только ответственному руководителю.");
    }

    private async Task<bool> IsAutoAssignmentEnabledAsync(CancellationToken ct)
    {
        var mode = await db.AssignmentSettings
            .Where(item => item.Id == 1)
            .Select(item => item.Mode)
            .FirstOrDefaultAsync(ct);

        return string.Equals(mode ?? "auto", "auto", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<int> CountActiveAgentsAsync(CancellationToken ct) =>
        await db.Users.CountAsync(user => user.IsActive
            && user.RoleMappings.Any(mapping => mapping.Role.Code == "agent"), ct);

    private sealed record AgentCandidate(int UserId, string FullName, int OpenTickets);

    private async Task<AgentCandidate?> PickLeastLoadedAgentAsync(int? groupId, int? excludeUserId, CancellationToken ct)
    {
        // Группа без участников не должна блокировать назначение — откатываемся на общий пул.
        if (groupId is int knownGroupId
            && !await db.AgentGroupMembers.AnyAsync(member => member.AgentGroupId == knownGroupId, ct))
        {
            groupId = null;
        }

        return await PickLeastLoadedFromPoolAsync(groupId, excludeUserId, ct);
    }

    private async Task<AgentCandidate?> PickLeastLoadedFromPoolAsync(int? groupId, int? excludeUserId, CancellationToken ct)
    {
        var closedStatusId = await db.TicketStatuses
            .Where(status => status.Code == ClosedStatusCode)
            .Select(status => (int?)status.Id)
            .FirstOrDefaultAsync(ct);

        return await db.Users
            .AsNoTracking()
            .Where(user => user.IsActive
                && user.RoleMappings.Any(mapping => mapping.Role.Code == "agent")
                && (user.LockedUntil == null || user.LockedUntil <= DateTimeOffset.UtcNow)
                && (groupId == null || db.AgentGroupMembers.Any(member => member.AgentGroupId == groupId && member.UserId == user.Id && member.AgentGroup.TenantId == db.CurrentTenantId))
                && (excludeUserId == null || user.Id != excludeUserId))
            .Select(user => new
            {
                user.Id,
                user.FullName,
                OpenTickets = user.AssignedTickets.Count(ticket => closedStatusId == null || ticket.StatusId != closedStatusId),
                LastAssignedAt = user.AssignedTickets
                    .Where(ticket => closedStatusId == null || ticket.StatusId != closedStatusId)
                    .OrderByDescending(ticket => ticket.CreatedAt)
                    .Select(ticket => (DateTimeOffset?)ticket.CreatedAt)
                    .FirstOrDefault()
            })
            .OrderBy(agent => agent.OpenTickets)
            .ThenBy(agent => agent.LastAssignedAt ?? DateTimeOffset.MinValue)
            .ThenBy(agent => agent.Id)
            .Select(agent => new AgentCandidate(agent.Id, agent.FullName, agent.OpenTickets))
            .FirstOrDefaultAsync(ct);
    }

    public async Task<IReadOnlyList<AssignmentHistoryItem>> GetAssignmentHistoryAsync(int? assigneeId, DateTimeOffset? from, DateTimeOffset? to, CancellationToken ct = default)
    {
        var query = db.TicketAuditLogs.AsNoTracking().Where(log => log.FieldName == "autoAssigned");
        if (from is DateTimeOffset start) query = query.Where(log => log.ChangedAt >= start);
        if (to is DateTimeOffset end) query = query.Where(log => log.ChangedAt <= end);
        var logs = await query
            .Include(log => log.Ticket)
            .Include(log => log.User)
            .OrderByDescending(log => log.ChangedAt)
            .ToListAsync(ct);

        var entries = logs
            .Select(log => new
            {
                Log = log,
                Payload = ParseAssignmentPayload(log.NewValue),
                PreviousAssigneeId = ParseAssigneeId(log.OldValue)
            })
            .ToArray();

        var userIds = entries
            .SelectMany(entry => new[] { entry.Payload.AssigneeId, entry.PreviousAssigneeId })
            .Where(id => id is not null)
            .Select(id => id!.Value)
            .Distinct()
            .ToArray();
        var names = userIds.Length == 0
            ? new Dictionary<int, string>()
            : await db.Users
                .AsNoTracking()
                .Where(user => userIds.Contains(user.Id))
                .ToDictionaryAsync(user => user.Id, user => user.FullName, ct);

        return entries
            .Where(entry => assigneeId is null || entry.Payload.AssigneeId == assigneeId)
            .Select(entry => new AssignmentHistoryItem(
                entry.Log.TicketId,
                entry.Log.Ticket.TicketNumber,
                entry.Log.Ticket.Title,
                entry.PreviousAssigneeId,
                entry.PreviousAssigneeId is int previousId ? names.GetValueOrDefault(previousId) : null,
                entry.Payload.AssigneeId,
                entry.Payload.AssigneeId is int newId ? names.GetValueOrDefault(newId) : null,
                entry.Payload.Strategy,
                entry.Payload.OpenTickets,
                entry.Log.ChangedAt,
                entry.Log.User?.FullName ?? "Система"))
            .ToArray();
    }

    private static int? ParseAssigneeId(string? value) =>
        int.TryParse(value, out var parsedId) ? parsedId : null;

    private static AssignmentPayload ParseAssignmentPayload(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return new AssignmentPayload(null, 0, "least-loaded");

        try
        {
            using var document = JsonDocument.Parse(raw);
            var root = document.RootElement;

            int? assigneeId = root.TryGetProperty("assigneeId", out var assigneeProperty)
                && assigneeProperty.ValueKind == JsonValueKind.Number
                && assigneeProperty.TryGetInt32(out var parsedAssigneeId)
                    ? parsedAssigneeId
                    : null;

            var openTickets = root.TryGetProperty("openTickets", out var openTicketsProperty)
                && openTicketsProperty.ValueKind == JsonValueKind.Number
                && openTicketsProperty.TryGetInt32(out var parsedOpenTickets)
                    ? parsedOpenTickets
                    : 0;

            var strategy = root.TryGetProperty("strategy", out var strategyProperty)
                && strategyProperty.ValueKind == JsonValueKind.String
                    ? strategyProperty.GetString()
                    : null;
            strategy ??= root.TryGetProperty("reason", out var reasonProperty)
                && reasonProperty.ValueKind == JsonValueKind.String
                    ? reasonProperty.GetString()
                    : null;

            return new AssignmentPayload(assigneeId, openTickets, strategy ?? "least-loaded");
        }
        catch (JsonException)
        {
            return new AssignmentPayload(null, 0, "least-loaded");
        }
    }

    private readonly record struct AssignmentPayload(int? AssigneeId, int OpenTickets, string Strategy);

    public async Task<IReadOnlyList<AgentGroupOption>> GetAgentGroupsAsync(CancellationToken ct = default) =>
        await db.AgentGroups.AsNoTracking().OrderBy(group => group.Name).Select(group => new AgentGroupOption(group.Id, group.Code ?? "", group.Name, group.Members.Count)).ToArrayAsync(ct);

    public async Task<TicketResponse?> SetTicketAssignmentGroupAsync(int id, AssignmentGroupRequest request, int actorId, CancellationToken ct = default)
    {
        var ticket = await TicketQuery().FirstOrDefaultAsync(item => item.Id == id, ct);
        if (ticket is null) return null;
        if (!await db.AgentGroups.AnyAsync(group => group.Id == request.GroupId, ct)) throw new ArgumentException("Группа исполнителей не найдена.");
        ticket.AssigneeGroupId = request.GroupId;
        ticket.AssigneeId = null;
        AddAudit(ticket, actorId, "assigneeGroupId", null, request.GroupId.ToString());
        await db.SaveChangesAsync(ct);
        return ToResponse(await TicketQuery().FirstAsync(item => item.Id == id, ct));
    }

    public async Task ReassignTicketsFromUserAsync(int userId, int actorId, CancellationToken ct = default)
    {
        var tickets = await db.Tickets.Where(ticket => ticket.AssigneeId == userId && ticket.Status.Code != ClosedStatusCode).ToListAsync(ct);
        foreach (var ticket in tickets)
        {
            var groupId = await db.TicketTypes.Where(type => type.Id == ticket.TypeId).Select(type => type.AssignmentGroupId).FirstOrDefaultAsync(ct);
            var candidate = await PickLeastLoadedAgentAsync(groupId, userId, ct);
            ticket.AssigneeId = candidate?.UserId;
            ticket.AssigneeGroupId = candidate is null ? ticket.AssigneeGroupId : groupId;
            AddAudit(ticket, actorId, "assigneeId", userId.ToString(), candidate?.UserId.ToString());
            AddAudit(ticket, actorId, "autoAssigned", null, JsonSerializer.Serialize(new
            {
                reason = "assignee-deactivated",
                assigneeId = candidate?.UserId,
                openTickets = candidate?.OpenTickets ?? 0,
                strategy = "assignee-deactivated"
            }));
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task ReassignUnavailableTicketsAsync(CancellationToken ct = default)
    {
        var unavailable = await db.Tickets
            .Where(ticket => ticket.AssigneeId != null && ticket.Assignee != null && !ticket.Assignee.IsActive && ticket.Status.Code != ClosedStatusCode)
            .Select(ticket => ticket.AssigneeId!.Value)
            .Distinct()
            .ToArrayAsync(ct);

        foreach (var userId in unavailable)
            await ReassignTicketsFromUserAsync(userId, userId, ct);
    }

    public async Task<TicketEscalationResponse?> EscalateAsync(
        int id,
        int actorId,
        CancellationToken ct = default)
    {
        var ticket = await TicketQuery().FirstOrDefaultAsync(item => item.Id == id, ct);
        if (ticket is null)
            return null;

        if (ticket.CreatorId != actorId && ticket.AssigneeId != actorId)
            throw new UnauthorizedAccessException("Эскалировать заявку может только ее автор или исполнитель.");
        if (ticket.Status.Code == ClosedStatusCode)
            throw new InvalidOperationException("Закрытую заявку нельзя эскалировать.");
        if (ticket.Status.Code == EscalatedStatusCode)
            throw new InvalidOperationException("Заявка уже эскалирована и ожидает принятия.");

        var escalationRule = await db.EscalationRules
            .FirstOrDefaultAsync(rule => rule.TicketTypeId == ticket.TypeId, ct);
        if (escalationRule is null)
            throw new InvalidOperationException("Конфигурационная ошибка эскалации: для типа заявки не настроено правило и не выбран руководитель поддержки.");
        if (!escalationRule.IsActive || !escalationRule.OnManual)
            throw new UnauthorizedAccessException("Ручная эскалация отключена для этого типа заявки.");

        var escalation = await CreateEscalationAsync(ticket, "OnManual", actorId, ct);
        AddAudit(ticket, actorId, "escalationStarted", null, escalation.Reason);
        await db.SaveChangesAsync(ct);
        return ToEscalationResponse(escalation);
    }

    public async Task ProcessSlaEscalationsAsync(CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        await using var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct)
            : null;

        var tickets = await TicketQuery()
            .Where(ticket => !ticket.IsSlaPaused
                && ticket.Status.Code != ClosedStatusCode
                && ticket.Status.Code != EscalatedStatusCode
                && ticket.ActualResolutionTime == null
                && ticket.SlaResolutionDeadline <= now
                && !ticket.IsResolutionEscalated
                && db.EscalationRules.Any(rule =>
                    rule.TicketTypeId == ticket.TypeId
                    && rule.IsActive
                    && rule.OnSlaBreach))
            .OrderBy(ticket => ticket.Id)
            .Take(100)
            .ToListAsync(ct);

        foreach (var ticket in tickets)
        {
            RecordSlaBreaches(ticket, now);
            var previousCriticality = ticket.CriticalityLevel?.Name ?? "Не задана";
            await CreateEscalationAsync(
                ticket,
                "OnSlaBreach:resolution",
                initiatorUserId: null,
                ct: ct);
            ticket.IsResolutionEscalated = true;
            var nextCriticality = await db.CriticalityLevels
                .Where(level => level.Id == ticket.CriticalityLevelId)
                .Select(level => level.Name)
                .FirstOrDefaultAsync(ct) ?? previousCriticality;
            AddAudit(ticket, null, "automaticEscalation", previousCriticality, nextCriticality, includeUnchanged: true);
        }

        if (tickets.Count > 0)
            await db.SaveChangesAsync(ct);
        if (transaction is not null)
            await transaction.CommitAsync(ct);
    }

    private async Task<TicketEscalation> CreateEscalationAsync(
        Ticket ticket,
        string reason,
        int? initiatorUserId,
        CancellationToken ct)
    {
        var currentCriticality = ticket.CriticalityLevelId is int criticalityId
            ? await db.CriticalityLevels.FirstOrDefaultAsync(level => level.Id == criticalityId, ct)
            : null;
        var levels = await db.CriticalityLevels
            .Where(level => level.IsActive)
            .OrderBy(level => level.SortOrder)
            .ThenBy(level => level.Id)
            .ToListAsync(ct);
        var currentIndex = currentCriticality is null
            ? -1
            : levels.FindIndex(level => level.Id == currentCriticality.Id);
        CriticalityLevel? nextCriticality;
        if (currentCriticality is null)
        {
            nextCriticality = levels.FirstOrDefault();
        }
        else if (currentIndex >= 0)
        {
            nextCriticality = currentIndex + 1 < levels.Count ? levels[currentIndex + 1] : null;
        }
        else
        {
            nextCriticality = levels.FirstOrDefault(level => level.SortOrder > currentCriticality.SortOrder);
        }

        var fromCriticalityId = ticket.CriticalityLevelId;
        var toCriticalityId = nextCriticality?.Id ?? fromCriticalityId;
        var escalationRule = await db.EscalationRules
            .FirstOrDefaultAsync(rule => rule.TicketTypeId == ticket.TypeId, ct);
        var isAutomatic = reason == "OnSlaBreach:resolution";
        var isManual = reason == "OnManual";
        if (!isAutomatic && !isManual)
            throw new InvalidOperationException($"Неизвестный сценарий эскалации: '{reason}'.");
        if (escalationRule is null
            || !escalationRule.IsActive
            || (isAutomatic ? !escalationRule.OnSlaBreach : !escalationRule.OnManual))
        {
            throw new InvalidOperationException("Для типа заявки не настроено активное правило эскалации.");
        }

        if (escalationRule.ManagerUserId is not int supportHeadId)
            throw new InvalidOperationException("Конфигурационная ошибка эскалации: для типа заявки не выбран руководитель поддержки.");

        var isValidSupportHead = await db.Users.AnyAsync(user =>
            user.Id == supportHeadId
            && user.TenantId == ticket.TenantId
            && user.IsActive
            && user.RoleMappings.Any(mapping => mapping.Role.Code == "manager"), ct);
        if (!isValidSupportHead)
            throw new InvalidOperationException("Конфигурационная ошибка эскалации: выбранный руководитель поддержки должен быть активным руководителем в этом тенанте.");

        var notifiedUserIds = new List<int> { supportHeadId };
        if (toCriticalityId == fromCriticalityId)
        {
            var administrators = await db.UserRoleMappings
                .Where(mapping =>
                    (mapping.Role.Code == "admin"
                        || mapping.Role.Code == "tenant_admin"
                        || mapping.Role.Code == "tenant_owner")
                    && mapping.User.TenantId == ticket.TenantId
                    && mapping.User.IsActive)
                .Select(mapping => mapping.UserId)
                .Distinct()
                .ToListAsync(ct);
            notifiedUserIds.AddRange(administrators);
        }

        notifiedUserIds = notifiedUserIds.Distinct().OrderBy(userId => userId).ToList();

        var escalatedStatus = await db.TicketStatuses
            .FirstOrDefaultAsync(status => status.Code == EscalatedStatusCode, ct)
            ?? throw new InvalidOperationException("Не настроен статус «Эскалирована».");
        var oldStatusId = ticket.StatusId;

        var now = DateTimeOffset.UtcNow;
        if (toCriticalityId != fromCriticalityId)
        {
            ticket.CriticalityLevelId = toCriticalityId;
            ticket.Priority = nextCriticality!.Name;
            AddAudit(ticket, initiatorUserId, "criticalityLevelId", fromCriticalityId?.ToString(), toCriticalityId?.ToString());
        }
        ticket.CriticalityLevel = nextCriticality ?? currentCriticality;

        ticket.StatusId = escalatedStatus.Id;
        ticket.Status = escalatedStatus;
        AddAudit(ticket, initiatorUserId, "statusId", oldStatusId.ToString(), escalatedStatus.Id.ToString());

        ticket.EscalationLevel++;
        ticket.UpdatedAt = now;
        var escalation = new TicketEscalation
        {
            TicketId = ticket.Id,
            InitiatorUserId = initiatorUserId,
            Reason = reason,
            FromCriticalityLevelId = fromCriticalityId,
            ToCriticalityLevelId = toCriticalityId == fromCriticalityId ? null : toCriticalityId,
            NotifiedUserIds = JsonSerializer.Serialize(notifiedUserIds),
            EscalatedAt = now
        };
        db.TicketEscalations.Add(escalation);

        foreach (var recipientId in notifiedUserIds)
        {
            await CreateNotificationAsync(
                recipientId,
                "TicketEscalated",
                $"Заявка «{ticket.Title}» была эскалирована.",
                ticket.Id,
                ct);
        }

        return escalation;
    }

    private static TicketEscalationResponse ToEscalationResponse(TicketEscalation escalation) =>
        new(
            escalation.Id,
            escalation.TicketId,
            escalation.Ticket.TicketNumber,
            escalation.InitiatorUserId,
            escalation.Reason,
            escalation.FromCriticalityLevelId,
            escalation.ToCriticalityLevelId,
            ParseNotifiedUserIds(escalation.NotifiedUserIds),
            escalation.EscalatedAt,
            escalation.AcceptedByUserId,
            escalation.AcceptedAt,
            escalation.Comment);

    public async Task<IReadOnlyList<TicketEscalationResponse>?> GetTicketEscalationsAsync(int id, CancellationToken ct = default)
    {
        if (!await db.Tickets.AnyAsync(ticket => ticket.Id == id, ct))
            return null;

        var escalations = await db.TicketEscalations
            .AsNoTracking()
            .Where(escalation => escalation.TicketId == id)
            .Include(escalation => escalation.Ticket)
            .OrderByDescending(escalation => escalation.EscalatedAt)
            .ThenByDescending(escalation => escalation.Id)
            .ToListAsync(ct);

        return escalations.Select(escalation => new TicketEscalationResponse(
            escalation.Id,
            escalation.TicketId,
            escalation.Ticket.TicketNumber,
            escalation.InitiatorUserId,
            escalation.Reason,
            escalation.FromCriticalityLevelId,
            escalation.ToCriticalityLevelId,
            ParseNotifiedUserIds(escalation.NotifiedUserIds),
            escalation.EscalatedAt,
            escalation.AcceptedByUserId,
            escalation.AcceptedAt,
            escalation.Comment)).ToArray();
    }

    public async Task<IReadOnlyList<PendingEscalationResponse>?> GetPendingEscalationsAsync(CancellationToken ct = default)
    {
        var escalatedStatusId = await db.TicketStatuses
            .Where(status => status.Code == EscalatedStatusCode)
            .Select(status => (int?)status.Id)
            .FirstOrDefaultAsync(ct);
        if (escalatedStatusId is null)
            return [];

        var pending = await db.TicketEscalations
            .AsNoTracking()
            .Where(escalation => escalation.AcceptedAt == null
                && escalation.Ticket.StatusId == escalatedStatusId)
            .Include(escalation => escalation.Ticket).ThenInclude(ticket => ticket.Type)
            .Include(escalation => escalation.Ticket).ThenInclude(ticket => ticket.Status)
            .Include(escalation => escalation.Ticket).ThenInclude(ticket => ticket.Assignee)
            .Include(escalation => escalation.Ticket).ThenInclude(ticket => ticket.CriticalityLevel)
            .Include(escalation => escalation.Initiator)
            .OrderByDescending(escalation => escalation.EscalatedAt)
            .ThenByDescending(escalation => escalation.Id)
            .ToListAsync(ct);

        return pending.DistinctBy(item => item.TicketId).Select(ToPendingEscalation).ToArray();
    }

    private async Task<TicketEscalation> GetOpenEscalationAsync(Ticket ticket, CancellationToken ct)
    {
        var latest = await db.TicketEscalations
            .Include(item => item.FromCriticalityLevel)
            .Where(item => item.TicketId == ticket.Id)
            .OrderByDescending(item => item.EscalatedAt)
            .ThenByDescending(item => item.Id)
            .FirstOrDefaultAsync(ct);
        if (ticket.Status.Code != EscalatedStatusCode || latest is null || latest.AcceptedAt != null)
            throw new InvalidOperationException("Заявка не находится в статусе «Эскалирована».");
        return latest;
    }

    public async Task<bool> RejectEscalationAsync(
        int id, RejectEscalationRequest request, int actorId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Length > 1000)
            throw new InvalidOperationException("Укажите причину отклонения до 1000 символов.");

        await using var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct)
            : null;
        var ticket = await TicketQuery().FirstOrDefaultAsync(item => item.Id == id, ct);
        if (ticket is null)
            return false;
        var isAdmin = await db.Users.AnyAsync(user => user.Id == actorId
            && user.TenantId == ticket.TenantId && user.IsActive
            && user.RoleMappings.Any(mapping => mapping.Role.Code == "admin" || mapping.Role.Code == "tenant_owner"), ct);
        if (!isAdmin && (!await EscalationManagers().AnyAsync(user => user.Id == actorId, ct)
            || !await db.EscalationRules.AnyAsync(rule => rule.TicketTypeId == ticket.TypeId && rule.ManagerUserId == actorId, ct)))
            throw new UnauthorizedAccessException("Отклонить эскалацию может назначенный руководитель или администратор.");

        var escalation = await GetOpenEscalationAsync(ticket, ct);
        if (escalation.Id != request.EscalationId)
            throw new InvalidOperationException("Эскалация изменилась. Обновите список.");

        var previousStatus = await db.TicketAuditLogs
            .Where(log => log.TicketId == id && log.FieldName == "statusId" && log.ChangedAt >= escalation.EscalatedAt
                && log.NewValue == ticket.StatusId.ToString())
            .OrderBy(log => log.ChangedAt)
            .Select(log => log.OldValue)
            .FirstOrDefaultAsync(ct);
        var fallback = ticket.AssigneeId == null ? "new" : InProgressStatusCode;
        var status = int.TryParse(previousStatus, out var previousId)
            ? await db.TicketStatuses.FirstOrDefaultAsync(item => item.Id == previousId, ct)
            : null;
        status ??= await db.TicketStatuses.FirstOrDefaultAsync(item => item.Code == fallback, ct)
            ?? throw new InvalidOperationException("Не настроен статус возврата заявки.");

        AddAudit(ticket, actorId, "statusId", ticket.StatusId.ToString(), status.Id.ToString());
        ticket.Status = status;
        ticket.StatusId = status.Id;
        if (escalation.ToCriticalityLevelId is int raisedId && ticket.CriticalityLevelId == raisedId)
        {
            AddAudit(ticket, actorId, "criticalityLevelId", raisedId.ToString(), escalation.FromCriticalityLevelId?.ToString());
            ticket.CriticalityLevel = escalation.FromCriticalityLevel;
            ticket.CriticalityLevelId = escalation.FromCriticalityLevelId;
            ticket.Priority = escalation.FromCriticalityLevel?.Name ?? "Не задана";
        }
        ticket.UpdatedAt = DateTimeOffset.UtcNow;
        var reason = request.Reason.Trim();
        AddAudit(ticket, actorId, "escalationRejected", escalation.Id.ToString(), reason, includeUnchanged: true);
        await db.SaveChangesAsync(ct);
        if (transaction is not null)
            await transaction.CommitAsync(ct);
        return true;
    }

    public async Task<TicketEscalationResponse?> AcceptEscalationAsync(
        int id,
        AcceptEscalationRequest request,
        int actorId,
        bool isAdmin,
        CancellationToken ct = default)
    {
        await using var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct)
            : null;
        var ticket = await TicketQuery().FirstOrDefaultAsync(item => item.Id == id, ct);
        if (ticket is null)
            return null;
        var openEscalation = await GetOpenEscalationAsync(ticket, ct);

        var headSetting = await db.ServiceDeskHeadSettings
            .FirstOrDefaultAsync(setting => setting.Id == 1, ct);
        var isConfiguredManager = await db.EscalationRules.AnyAsync(
            rule => rule.TicketTypeId == ticket.TypeId && rule.ManagerUserId == actorId,
            ct);
        if (!isAdmin && headSetting?.UserId != actorId && !isConfiguredManager)
            throw new UnauthorizedAccessException("Принять эскалацию может только назначенный руководитель или администратор.");

        var isActiveEscalationManager = await db.Users
            .AnyAsync(user => user.Id == actorId
                && user.IsActive
                && user.RoleMappings.Any(mapping =>
                    mapping.Role.Code == "agent" || mapping.Role.Code == "manager"), ct);
        if (!isActiveEscalationManager)
            throw new UnauthorizedAccessException("Принять эскалацию может только активный инженер или менеджер.");

        var inProgressStatus = await db.TicketStatuses
            .FirstOrDefaultAsync(status => status.Code == InProgressStatusCode, ct)
            ?? throw new InvalidOperationException("Не настроен статус «В работе».");

        var now = DateTimeOffset.UtcNow;
        var oldStatusId = ticket.StatusId;
        RecordSlaBreaches(ticket, now);

        openEscalation.AcceptedByUserId = actorId;
        openEscalation.AcceptedAt = now;
        openEscalation.Comment = NormalizeComment(request.Comment);

        ticket.StatusId = inProgressStatus.Id;
        ticket.Status = inProgressStatus;
        if (ticket.SlaReactionDeadline is not null)
            StopReactionTimer(ticket, now);
        StartResolutionTimer(ticket, now);
        ticket.AssigneeId = actorId;
        ticket.Assignee = await db.Users.FirstAsync(user => user.Id == actorId, ct);
        ticket.AssigneeGroupId = null;
        ticket.UpdatedAt = now;

        AddAudit(ticket, actorId, "statusId", oldStatusId.ToString(), inProgressStatus.Id.ToString());
        AddAudit(ticket, actorId, "assigneeId", null, actorId.ToString());
        AddAudit(ticket, actorId, "escalationAccepted", null, openEscalation.Id.ToString());

        var initiatorNotified = openEscalation.InitiatorUserId is not null
            && openEscalation.InitiatorUserId != actorId;
        if (initiatorNotified)
        {
            await CreateNotificationAsync(
                openEscalation.InitiatorUserId!.Value,
                "TicketEscalationAccepted",
                $"Эскалация по заявке «{ticket.Title}» принята. Заявка передана в работу.",
                ticket.Id,
                ct);
        }

        await db.SaveChangesAsync(ct);

        if (transaction is not null)
            await transaction.CommitAsync(ct);

        return new TicketEscalationResponse(
            openEscalation.Id,
            openEscalation.TicketId,
            ticket.TicketNumber,
            openEscalation.InitiatorUserId,
            openEscalation.Reason,
            openEscalation.FromCriticalityLevelId,
            openEscalation.ToCriticalityLevelId,
            ParseNotifiedUserIds(openEscalation.NotifiedUserIds),
            openEscalation.EscalatedAt,
            openEscalation.AcceptedByUserId,
            openEscalation.AcceptedAt,
            openEscalation.Comment);
    }

    public async Task<TicketAttachmentUploadResponse?> UploadAttachmentAsync(
        int ticketId,
        int userId,
        bool isStaff,
        string fileName,
        Stream content,
        long sizeBytes,
        CancellationToken ct = default)
    {
        var ticket = await db.Tickets
            .FirstOrDefaultAsync(item => item.Id == ticketId, ct);
        if (ticket is null || (!isStaff && ticket.CreatorId != userId && ticket.RequesterId != userId))
            return null;
        if (sizeBytes is <= 0 or > MaxAttachmentSizeBytes)
            throw new ArgumentException("Размер вложения должен быть от 1 байта до 10 МБ.");

        var safeName = Path.GetFileName(fileName.Replace('\\', '/'));
        safeName = new string(safeName.Where(character => !char.IsControl(character)).ToArray()).Trim();
        if (safeName.Length == 0)
            throw new ArgumentException("Не удалось определить имя файла.");
        if (safeName.Length > 255)
            safeName = safeName[..255];

        var now = DateTimeOffset.UtcNow;
        var expiredUploads = await db.TicketAttachmentUploads
            .Where(upload => upload.ExpiresAt <= now
                && upload.Ticket.TenantId == db.GetCurrentTenantId())
            .ToListAsync(ct);
        foreach (var expiredUpload in expiredUploads)
            await attachmentStorage.DeleteAsync(expiredUpload.StorageKey, ct);
        db.TicketAttachmentUploads.RemoveRange(expiredUploads);

        var storageKey = await attachmentStorage.SaveAsync(content, ct);
        var upload = new TicketAttachmentUpload
        {
            TicketId = ticketId,
            UploadedById = userId,
            FileName = safeName,
            StorageKey = storageKey,
            SizeBytes = sizeBytes,
            UploadedAt = now,
            ExpiresAt = now.AddHours(24)
        };

        try
        {
            db.TicketAttachmentUploads.Add(upload);
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            await attachmentStorage.DeleteAsync(storageKey, CancellationToken.None);
            throw;
        }

        return new TicketAttachmentUploadResponse(
            upload.Id.ToString("N"),
            upload.FileName,
            upload.SizeBytes,
            upload.ExpiresAt);
    }

    public async Task<TicketAttachmentFile?> OpenAttachmentAsync(
        int ticketId,
        int attachmentId,
        int userId,
        bool isStaff,
        CancellationToken ct = default)
    {
        var attachment = await db.Attachments
            .Where(item => item.Id == attachmentId
                && item.TicketMessage.TicketId == ticketId
                && item.TicketMessage.Ticket.TenantId == db.GetCurrentTenantId()
                && (isStaff || ((item.TicketMessage.Ticket.CreatorId == userId || item.TicketMessage.Ticket.RequesterId == userId) && item.TicketMessage.IsInternal != true)))
            .Select(item => new { item.FileName, item.FilePath })
            .FirstOrDefaultAsync(ct);
        if (attachment is null)
            return null;

        var content = await attachmentStorage.OpenReadAsync(attachment.FilePath, ct);
        return content is null ? null : new TicketAttachmentFile(content, attachment.FileName);
    }

    public async Task<IReadOnlyList<TicketMessageResponse>?> GetMessagesAsync(
        int id,
        int userId,
        bool isStaff,
        CancellationToken ct = default,
        int? skip = null,
        int? take = null)
    {
        var ticketOwner = await db.Tickets
            .Where(ticket => ticket.Id == id)
            .Select(ticket => new { CreatorId = (int?)ticket.CreatorId, RequesterId = (int?)ticket.RequesterId })
            .FirstOrDefaultAsync(ct);
        if (ticketOwner is null || (!isStaff && ticketOwner.CreatorId != userId && ticketOwner.RequesterId != userId))
            return null;

        var messagesQuery = db.TicketMessages
            .Where(message => message.TicketId == id && (isStaff || message.IsInternal != true))
            .Include(message => message.Author)
            .Include(message => message.Attachments);

        if (take.HasValue)
        {
            var page = await messagesQuery
                .OrderByDescending(message => message.CreatedAt)
                .ThenByDescending(message => message.Id)
                .Skip(skip ?? 0)
                .Take(take.Value)
                .ToListAsync(ct);
            page.Reverse();
            return page.Select(ToMessageResponse).ToArray();
        }

        var messages = await messagesQuery
            .OrderBy(message => message.CreatedAt)
            .ThenBy(message => message.Id)
            .ToListAsync(ct);

        return messages.Select(ToMessageResponse).ToArray();
    }

    public async Task<IReadOnlyList<TicketHistoryResponse>?> GetHistoryAsync(
        int id,
        int userId,
        bool isStaff,
        CancellationToken ct = default,
        int? skip = null,
        int? take = null)
    {
        var ticket = await db.Tickets
            .Where(item => item.Id == id && (isStaff || item.CreatorId == userId || item.RequesterId == userId))
            .Select(item => new { item.Id, item.TenantId })
            .FirstOrDefaultAsync(ct);
        if (ticket is null)
            return null;

        IQueryable<TicketAuditLog> auditQuery = db.TicketAuditLogs
            .Where(log => log.TicketId == id && log.Ticket.TenantId == ticket.TenantId)
            .Include(log => log.User);

        if (take.HasValue)
            auditQuery = auditQuery
                .OrderByDescending(log => log.ChangedAt)
                .ThenByDescending(log => log.Id)
                .Skip(skip ?? 0)
                .Take(take.Value);
        else
            auditQuery = auditQuery.OrderByDescending(log => log.ChangedAt).ThenByDescending(log => log.Id);

        var auditLogs = await auditQuery.ToListAsync(ct);

        var assignments = auditLogs.Where(log => log.FieldName == "autoAssigned")
            .ToDictionary(log => log.Id, ParseAssignment);
        var userIds = auditLogs.Where(log => log.FieldName is "assigneeId" or "requesterId")
            .SelectMany(log => new[] { log.OldValue, log.NewValue })
            .Select(value => int.TryParse(value, out var key) ? key : 0)
            .Concat(assignments.Values.Select(value => value.UserId))
            .Distinct().ToArray();
        var users = await db.Users.Where(user => user.TenantId == ticket.TenantId && userIds.Contains(user.Id))
            .ToDictionaryAsync(user => user.Id, user => user.FullName, ct);
        var statuses = await db.TicketStatuses.ToDictionaryAsync(item => item.Id, item => item.Name, ct);
        var levels = await db.CriticalityLevels.ToDictionaryAsync(item => item.Id, item => item.Name, ct);
        var groups = await db.AgentGroups.ToDictionaryAsync(item => item.Id, item => item.Name, ct);

        string DisplayValue(string field, string? value)
        {
            if (value is null)
                return "не указано";
            if (!int.TryParse(value, out var key))
                return value;
            return field switch
            {
                "statusId" => statuses.GetValueOrDefault(key, "удалённый статус"),
                "criticalityLevelId" => levels.GetValueOrDefault(key, "удалённый уровень"),
                "assigneeId" or "requesterId" => users.GetValueOrDefault(key, "недоступный пользователь"),
                "assigneeGroupId" => groups.GetValueOrDefault(key, "удалённая группа"),
                _ => value
            };
        }

        string FormatEvent(TicketAuditLog log)
        {
            if (log.FieldName == "autoAssigned")
            {
                var assignment = assignments[log.Id];
                var name = users.GetValueOrDefault(assignment.UserId, "исполнитель не назначен");
                var load = assignment.Load is int count ? $". Открытых заявок — {count}" : "";
                return $"{assignment.Strategy}: {name}{load}";
            }
            return FormatAuditEvent(log, DisplayValue(log.FieldName, log.OldValue), DisplayValue(log.FieldName, log.NewValue));
        }

        return auditLogs.Select(log => new TicketHistoryResponse(
            log.Id,
            FormatEvent(log),
            log.User?.FullName ?? "Система",
            log.ChangedAt)).ToArray();
    }

    public async Task<TicketMessageResponse?> CreateMessageAsync(
        int id,
        CreateTicketMessageRequest request,
        int authorId,
        bool isStaff,
        CancellationToken ct = default)
    {
        var ticket = await db.Tickets.FirstOrDefaultAsync(item => item.Id == id, ct);
        if (ticket is null || (!isStaff && ticket.CreatorId != authorId && ticket.RequesterId != authorId))
            return null;

        if (request.IsInternal && !isStaff)
            throw new UnauthorizedAccessException("Внутренние сообщения доступны только сотрудникам службы поддержки.");

        var uploadIds = new List<Guid>();
        foreach (var attachmentId in request.Attachments ?? [])
        {
            if (!Guid.TryParseExact(attachmentId, "N", out var parsedId))
                throw new ArgumentException("Идентификаторы вложений должны быть токенами, полученными при загрузке.");
            uploadIds.Add(parsedId);
        }
        if (uploadIds.Count != uploadIds.Distinct().Count())
            throw new ArgumentException("Нельзя прикрепить одно и то же вложение несколько раз.");

        var uploads = uploadIds.Count == 0
            ? []
            : await db.TicketAttachmentUploads
                .Where(upload => upload.TicketId == id
                    && upload.UploadedById == authorId
                    && upload.ExpiresAt > DateTimeOffset.UtcNow
                    && uploadIds.Contains(upload.Id))
                .ToListAsync(ct);
        if (uploads.Count != uploadIds.Count)
            throw new ArgumentException("Одно или несколько вложений не найдены, истекли или были загружены другим пользователем.");

        var message = new TicketMessage
        {
            TicketId = id,
            AuthorId = authorId,
            MessageBody = request.MessageBody.Trim(),
            IsInternal = request.IsInternal,
            SourceType = "web",
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.TicketMessages.Add(message);
        foreach (var upload in uploads)
        {
            db.Attachments.Add(new Attachment
            {
                TicketMessage = message,
                FileName = upload.FileName,
                FilePath = upload.StorageKey,
                ContentType = "application/octet-stream",
                SizeBytes = upload.SizeBytes,
                UploadedById = authorId,
                UploadedAt = DateTimeOffset.UtcNow
            });
        }
        db.TicketAttachmentUploads.RemoveRange(uploads);
        await db.SaveChangesAsync(ct);

        await db.Entry(message).Reference(item => item.Author).LoadAsync(ct);
        await db.Entry(message).Collection(item => item.Attachments).LoadAsync(ct);
        if (!request.IsInternal)
        {
            await db.Entry(ticket).Reference(item => item.Assignee).LoadAsync(ct);
            await NotifyRecipientsAsync(
                ticket,
                authorId,
                "TicketCommentAdded",
                $"В заявке «{ticket.Title}» добавлено новое сообщение.",
                ct);
        }
        return ToMessageResponse(message);
    }

    public async Task<IReadOnlyList<AssetTicketHistoryItem>?> GetAssetTicketHistoryAsync(
        int assetId,
        string? search,
        int? typeId,
        int? statusId,
        int? criticalityLevelId,
        int? assigneeId,
        DateOnly? dateFrom,
        DateOnly? dateTo,
        CancellationToken ct = default)
    {
        if (!await db.Assets.AnyAsync(asset => asset.Id == assetId, ct))
            return null;
        if (dateFrom > dateTo)
            throw new ArgumentException("dateFrom не может быть позже dateTo.");

        var query = TicketQuery()
            .Where(ticket => ticket.AssetId == assetId
                || db.TicketAssetMappings.Any(mapping => mapping.TicketId == ticket.Id && mapping.AssetId == assetId));

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = $"%{search.Trim()}%";
            query = query.Where(ticket =>
                EF.Functions.ILike(ticket.TicketNumber, term)
                || EF.Functions.ILike(ticket.Title, term));
        }

        if (typeId.HasValue)
            query = query.Where(ticket => ticket.TypeId == typeId.Value);
        if (statusId.HasValue)
            query = query.Where(ticket => ticket.StatusId == statusId.Value);
        if (criticalityLevelId.HasValue)
            query = query.Where(ticket => ticket.CriticalityLevelId == criticalityLevelId.Value);
        if (assigneeId.HasValue)
            query = query.Where(ticket => ticket.AssigneeId == assigneeId.Value);
        if (dateFrom.HasValue)
        {
            var start = new DateTimeOffset(dateFrom.Value.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
            query = query.Where(ticket => ticket.CreatedAt >= start);
        }
        if (dateTo.HasValue)
        {
            var endExclusive = new DateTimeOffset(dateTo.Value.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
            query = query.Where(ticket => ticket.CreatedAt < endExclusive);
        }

        var tickets = await query.OrderByDescending(ticket => ticket.CreatedAt).ToListAsync(ct);
        return tickets.Select(ticket => new AssetTicketHistoryItem(
            ticket.Id,
            ticket.TicketNumber,
            ticket.TypeId,
            ticket.Type.Name,
            ticket.Title,
            ticket.CreatorId,
            ticket.Creator.FullName,
            ticket.RequesterId,
            ticket.Requester?.FullName,
            ticket.AssigneeId,
            ticket.Assignee?.FullName,
            ticket.StatusId,
            ticket.Status.Name,
            ticket.CriticalityLevelId,
            ticket.CriticalityLevel?.Name,
            ticket.CreatedAt,
            ticket.ActualResolutionTime)).ToArray();
    }

    public async Task<ServiceDeskHeadSettingResponse?> GetServiceDeskHeadAsync(CancellationToken ct = default)
    {
        var setting = await db.ServiceDeskHeadSettings
            .Where(item => item.Id == 1)
            .Select(item => new ServiceDeskHeadSettingResponse(
                item.UserId,
                item.User.Username,
                item.User.FullName))
            .FirstOrDefaultAsync(ct);

        return setting;
    }

    public async Task<ServiceDeskHeadSettingResponse?> SetServiceDeskHeadAsync(
        SetServiceDeskHeadRequest request,
        CancellationToken ct = default)
    {
        var user = await db.Users.FirstOrDefaultAsync(item => item.Id == request.UserId, ct);
        if (user is null)
            return null;

        var isActiveAgent = user.IsActive && await db.UserRoleMappings
            .AnyAsync(mapping => mapping.UserId == user.Id && mapping.Role.Code == "agent", ct);
        if (!isActiveAgent)
            throw new ArgumentException("Руководителем службы поддержки может быть только активный инженер.");

        var setting = await db.ServiceDeskHeadSettings.FirstOrDefaultAsync(item => item.Id == 1, ct);
        if (setting is null)
        {
            setting = new ServiceDeskHeadSetting
            {
                Id = 1,
                TenantId = db.GetCurrentTenantId(),
                UserId = user.Id
            };
            db.ServiceDeskHeadSettings.Add(setting);
        }
        else
        {
            setting.UserId = user.Id;
            setting.UpdatedAt = DateTimeOffset.UtcNow;
        }

        await db.SaveChangesAsync(ct);
        return new ServiceDeskHeadSettingResponse(user.Id, user.Username, user.FullName);
    }

    public async Task<IReadOnlyList<EscalationRuleResponse>> GetEscalationRulesAsync(CancellationToken ct = default)
    {
        var ticketTypes = await db.TicketTypes
            .AsNoTracking()
            .OrderBy(type => type.Id)
            .ToListAsync(ct);
        var rules = await db.EscalationRules
            .AsNoTracking()
            .ToDictionaryAsync(rule => rule.TicketTypeId, ct);
        var managerIds = await EscalationManagers().Select(user => user.Id).ToHashSetAsync(ct);

        return ticketTypes.Select(type =>
        {
            if (rules.TryGetValue(type.Id, out var rule))
                return new EscalationRuleResponse(type.Id, rule.OnSlaBreach, rule.OnManual, rule.IsActive,
                    rule.ManagerUserId is int id && managerIds.Contains(id) ? id : null);

            return new EscalationRuleResponse(type.Id, OnSlaBreach: true, OnManual: true, IsActive: true, ManagerUserId: null);
        }).ToArray();
    }

    public async Task<EscalationRuleResponse?> SetEscalationRuleAsync(
        int ticketTypeId,
        UpdateEscalationRuleRequest request,
        CancellationToken ct = default)
    {
        if (!await db.TicketTypes.AnyAsync(type => type.Id == ticketTypeId, ct))
            return null;

        if (request.OnSlaBreach && request.ManagerUserId is null)
            throw new ArgumentException("Выберите руководителя для автоматической эскалации по SLA.");
        if (request.ManagerUserId is int managerUserId
            && !await EscalationManagers().AnyAsync(user => user.Id == managerUserId, ct))
        {
            throw new ArgumentException("Выбранный руководитель должен быть активным руководителем этого тенанта.");
        }

        var rule = await db.EscalationRules
            .FirstOrDefaultAsync(item => item.TicketTypeId == ticketTypeId, ct);
        if (rule is null)
        {
            rule = new EscalationRule { TicketTypeId = ticketTypeId };
            db.EscalationRules.Add(rule);
        }

        rule.ManagerUserId = request.ManagerUserId;
        rule.OnSlaBreach = request.OnSlaBreach;
        rule.OnManual = request.OnManual;
        rule.IsActive = request.IsActive;
        await db.SaveChangesAsync(ct);

        return new EscalationRuleResponse(
            rule.TicketTypeId,
            rule.OnSlaBreach,
            rule.OnManual,
            rule.IsActive,
            rule.ManagerUserId);
    }

    private IQueryable<User> EscalationManagers() =>
        db.Users.Where(user => user.IsActive
            && user.TenantId == db.GetCurrentTenantId()
            && user.RoleMappings.Any(mapping => mapping.Role.Code == "manager"));

    public async Task<IReadOnlyList<EscalationManagerOption>> GetEscalationManagerOptionsAsync(CancellationToken ct = default)
    {
        return await EscalationManagers()
            .OrderBy(user => user.FullName)
            .Select(user => new EscalationManagerOption(user.Id, user.FullName, "Руководитель"))
            .ToArrayAsync(ct);
    }

    public async Task<IReadOnlyList<EscalationHistoryResponse>> GetEscalationHistoryAsync(CancellationToken ct = default)
    {
        var tenantId = db.GetCurrentTenantId();
        var escalations = await db.TicketEscalations
            .AsNoTracking()
            .Where(escalation => escalation.Ticket.TenantId == tenantId)
            .Include(escalation => escalation.Ticket).ThenInclude(ticket => ticket.Type)
            .Include(escalation => escalation.Initiator)
            .Include(escalation => escalation.AcceptedByUser)
            .Include(escalation => escalation.FromCriticalityLevel)
            .Include(escalation => escalation.ToCriticalityLevel)
            .OrderByDescending(escalation => escalation.EscalatedAt)
            .ThenByDescending(escalation => escalation.Id)
            .ToArrayAsync(ct);

        var recipientIds = escalations
            .SelectMany(escalation => ParseNotifiedUserIds(escalation.NotifiedUserIds))
            .Distinct()
            .ToArray();
        var recipientNames = await db.Users
            .AsNoTracking()
            .Where(user => recipientIds.Contains(user.Id))
            .ToDictionaryAsync(user => user.Id, user => user.FullName, ct);

        return escalations.Select(escalation => new EscalationHistoryResponse(
            escalation.Id,
            escalation.Ticket.TicketNumber,
            escalation.Ticket.Title,
            escalation.Initiator?.FullName ?? "Система",
            escalation.Reason,
            escalation.FromCriticalityLevel?.Name,
            escalation.ToCriticalityLevel?.Name ?? escalation.FromCriticalityLevel?.Name,
            ParseNotifiedUserIds(escalation.NotifiedUserIds)
                .Select(id => recipientNames.TryGetValue(id, out var name) ? name : "Неизвестный получатель")
                .ToArray(),
            escalation.EscalatedAt,
            escalation.AcceptedByUser?.FullName,
            escalation.AcceptedAt)).ToArray();
    }

    public async Task<int?> ResolveTicketIdAsync(string ticketNumberOrId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(ticketNumberOrId))
            return null;

        var value = ticketNumberOrId.Trim();
        var normalized = value.ToUpperInvariant();

        var byNumber = await db.Tickets
            .AsNoTracking()
            .Where(ticket => ticket.TicketNumber == normalized)
            .Select(ticket => (int?)ticket.Id)
            .FirstOrDefaultAsync(ct);
        if (byNumber is not null)
            return byNumber;

        return int.TryParse(value, out var numericId)
            ? await db.Tickets.AsNoTracking().Where(ticket => ticket.Id == numericId).Select(ticket => (int?)ticket.Id).FirstOrDefaultAsync(ct)
            : null;
    }

    private async Task ConfigureSlaAsync(
        Ticket ticket,
        int criticalityLevelId,
        DateTimeOffset createdAt,
        CancellationToken ct)
    {
        var tenant = await db.Tenants.AsNoTracking()
            .Where(item => item.Id == ticket.TenantId)
            .Select(item => new { item.SlaEnabled, item.SlaMode })
            .FirstOrDefaultAsync(ct);
        var ticketTypeSlaEnabled = await db.TicketTypes.AsNoTracking()
            .Where(item => item.Id == ticket.TypeId)
            .Select(item => (bool?)item.IsSlaEnabled)
            .FirstOrDefaultAsync(ct);
        if (tenant is null || !tenant.SlaEnabled || ticketTypeSlaEnabled != true)
            return;

        var slaValue = await db.SlaValues.AsNoTracking().FirstOrDefaultAsync(
            value => value.TicketTypeId == ticket.TypeId
                && value.CriticalityLevelId == criticalityLevelId,
            ct);
        if (slaValue is null || slaValue.IsDisabled
            || (slaValue.SlaPolicyId is null
                && slaValue.ReactionTimeMinutes is null
                && slaValue.ResolutionTimeMinutes is null))
            return;

        if (slaValue.ReactionTimeMinutes is <= 0 || slaValue.ResolutionTimeMinutes is <= 0)
            throw new InvalidOperationException("В SLA должны быть заданы только положительные длительности.");

        SlaPolicy? policy = null;
        if (slaValue.SlaPolicyId is int configuredPolicyId)
        {
            policy = await db.SlaPolicies.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == configuredPolicyId, ct);
        }

        if (slaValue.ReactionTimeMinutes is null || slaValue.ResolutionTimeMinutes is null)
        {
            if (policy is null)
            {
                var policies = db.SlaPolicies.AsNoTracking();
                if (slaValue.ReactionTimeMinutes is int reactionMinutes)
                    policies = policies.Where(item => item.ReactionTimeMinutes == reactionMinutes);
                if (slaValue.ResolutionTimeMinutes is int resolutionMinutes)
                    policies = policies.Where(item => item.ResolutionTimeMinutes == resolutionMinutes);
                policy = await policies.OrderBy(item => item.Id).FirstOrDefaultAsync(ct);
            }
            if (policy is null)
                throw new InvalidOperationException(
                    $"Для типа заявки {ticket.TypeId} и критичности {criticalityLevelId} не найдена SLA-политика с заданными сроками.");
        }

        var reactionDuration = slaValue.ReactionTimeMinutes ?? policy!.ReactionTimeMinutes;
        var resolutionDuration = slaValue.ResolutionTimeMinutes ?? policy!.ResolutionTimeMinutes;
        if (reactionDuration <= 0 || resolutionDuration <= 0)
            throw new InvalidOperationException("Длительности реакции и решения в SLA должны быть больше нуля.");

        var scheduleType = tenant.SlaMode == "working-hours" ? "work_hours" : "24x7";
        var tenantId = db.GetCurrentTenantId();
        var schedule = await db.WorkingSchedules.AsNoTracking()
            .Where(item => item.IsActive
                && item.ScheduleType == scheduleType
                && (item.TenantId == tenantId || item.TenantId == null))
            .OrderByDescending(item => item.TenantId == tenantId)
            .ThenBy(item => item.Id)
            .FirstOrDefaultAsync(ct)
            ?? throw new InvalidOperationException($"Не найдено активное расписание SLA типа «{scheduleType}».");
        var hours = await db.WorkingHours.AsNoTracking()
            .Where(item => item.WorkingScheduleId == schedule.Id)
            .ToArrayAsync(ct);
        var exceptions = (await db.CalendarExceptions.AsNoTracking()
            .Where(item => item.TenantId == tenantId || item.TenantId == null)
            .OrderBy(item => item.ExceptionDate)
            .ToArrayAsync(ct))
            .GroupBy(item => item.ExceptionDate)
            .Select(group => group.OrderByDescending(item => item.TenantId == tenantId).First())
            .ToArray();
        var calendar = SlaCalendarCalculator.CreateSnapshot(schedule, hours, exceptions);

        ticket.SlaPolicyId = policy?.Id;
        ticket.SlaReactionTimeMinutes = reactionDuration;
        ticket.SlaResolutionTimeMinutes = resolutionDuration;
        ticket.SlaCalendarSnapshot = SlaCalendarCalculator.Serialize(calendar);
        ticket.SlaReactionStartedAt = createdAt;
        ticket.SlaReactionDeadline = SlaCalendarCalculator.AddWorkingMinutes(
            createdAt,
            reactionDuration,
            calendar);
        ticket.SlaResolutionStartedAt = null;
        ticket.SlaResolutionDeadline = null;
    }

    private static void StartResolutionTimer(Ticket ticket, DateTimeOffset startedAt)
    {
        if (ticket.SlaResolutionStartedAt is not null
            || ticket.SlaResolutionTimeMinutes is not int duration
            || ticket.SlaCalendarSnapshot is null)
            return;

        var calendar = SlaCalendarCalculator.Deserialize(ticket.SlaCalendarSnapshot);
        ticket.SlaResolutionStartedAt = startedAt;
        ticket.SlaResolutionAccumulatedPauseMinutes = 0;
        ticket.SlaResolutionDeadline = SlaCalendarCalculator.AddWorkingMinutes(
            startedAt,
            duration,
            calendar);
    }

    private static void StopReactionTimer(Ticket ticket, DateTimeOffset stoppedAt)
    {
        if (ticket.ActualReactionTime is not null || ticket.SlaReactionStartedAt is not { } startedAt)
            return;

        if (ticket.SlaCalendarSnapshot is { } snapshot)
            ticket.SlaReactionElapsedMinutes = CalculateElapsedWorkingMinutes(
                startedAt,
                stoppedAt,
                ticket.SlaReactionAccumulatedPauseMinutes,
                snapshot);
        ticket.ActualReactionTime = stoppedAt;
    }

    private static void StopResolutionTimer(Ticket ticket, DateTimeOffset stoppedAt)
    {
        if (ticket.ActualResolutionTime is not null || ticket.SlaResolutionStartedAt is not { } startedAt)
            return;

        if (ticket.SlaCalendarSnapshot is { } snapshot)
            ticket.SlaResolutionElapsedMinutes = CalculateElapsedWorkingMinutes(
                startedAt,
                stoppedAt,
                ticket.SlaResolutionAccumulatedPauseMinutes,
                snapshot);
        ticket.ActualResolutionTime = stoppedAt;
    }

    private static decimal CalculateElapsedWorkingMinutes(
        DateTimeOffset startedAt,
        DateTimeOffset stoppedAt,
        decimal accumulatedPauseMinutes,
        string calendarSnapshot)
    {
        var calendar = SlaCalendarCalculator.Deserialize(calendarSnapshot);
        var workingMinutes = (decimal)SlaCalendarCalculator.WorkingTimeBetween(
            startedAt,
            stoppedAt,
            calendar).TotalMinutes;
        return Math.Max(0, Math.Round(
            workingMinutes - accumulatedPauseMinutes,
            2,
            MidpointRounding.AwayFromZero));
    }

    private static void ResumeSlaTimers(Ticket ticket, DateTimeOffset resumedAt)
    {
        var pauseStartedAt = ticket.SlaPausedAt;
        if (pauseStartedAt is not null && ticket.SlaCalendarSnapshot is not null)
        {
            var calendar = SlaCalendarCalculator.Deserialize(ticket.SlaCalendarSnapshot);
            var pausedWorkingTime = SlaCalendarCalculator.WorkingTimeBetween(
                pauseStartedAt.Value,
                resumedAt,
                calendar);
            ticket.SlaAccumulatedPauseMinutes = checked(
                ticket.SlaAccumulatedPauseMinutes + (int)Math.Floor(pausedWorkingTime.TotalMinutes));

            if (ticket.ActualReactionTime is null && ticket.SlaReactionDeadline is { } reactionDeadline)
            {
                ticket.SlaReactionAccumulatedPauseMinutes += (decimal)pausedWorkingTime.TotalMinutes;
                if (ticket.SlaReactionBreachedAt is null && pauseStartedAt < reactionDeadline)
                    ticket.SlaReactionDeadline = SlaCalendarCalculator.AddWorkingTime(
                        reactionDeadline,
                        pausedWorkingTime,
                        calendar);
                else if (reactionDeadline <= pauseStartedAt)
                    ticket.SlaReactionBreachedAt ??= reactionDeadline;
            }

            if (ticket.ActualResolutionTime is null && ticket.SlaResolutionDeadline is { } resolutionDeadline)
            {
                ticket.SlaResolutionAccumulatedPauseMinutes += (decimal)pausedWorkingTime.TotalMinutes;
                if (ticket.SlaResolutionBreachedAt is null && pauseStartedAt < resolutionDeadline)
                    ticket.SlaResolutionDeadline = SlaCalendarCalculator.AddWorkingTime(
                        resolutionDeadline,
                        pausedWorkingTime,
                        calendar);
                else if (resolutionDeadline <= pauseStartedAt)
                    ticket.SlaResolutionBreachedAt ??= resolutionDeadline;
            }
        }

        ticket.SlaPausedAt = null;
    }

    private static void RecordSlaBreaches(Ticket ticket, DateTimeOffset at)
    {
        if (ticket.IsSlaPaused)
            return;

        if (ticket.ActualReactionTime is null
            && ticket.SlaReactionDeadline is { } reactionDeadline
            && reactionDeadline <= at)
            ticket.SlaReactionBreachedAt ??= reactionDeadline;

        if (ticket.ActualResolutionTime is null
            && ticket.SlaResolutionDeadline is { } resolutionDeadline
            && resolutionDeadline <= at)
            ticket.SlaResolutionBreachedAt ??= resolutionDeadline;
    }

    private async Task<string> GenerateTicketNumberAsync(int tenantId, CancellationToken ct)
    {
        // Коллизии маловероятны, но проверяем явно, чтобы отдать понятную ошибку,
        // а не нарушение уникального индекса.
        var taken = await db.Tickets
            .IgnoreQueryFilters()
            .Where(ticket => ticket.TenantId == tenantId)
            .Select(ticket => ticket.TicketNumber)
            .ToHashSetAsync(ct);

        return TicketNumberGenerator.GenerateUnique(taken.Contains);
    }

    private IQueryable<Ticket> TicketQuery() =>
        db.Tickets
            .Include(ticket => ticket.Type)
            .Include(ticket => ticket.Status)
            .Include(ticket => ticket.Creator)
            .Include(ticket => ticket.Requester)
            .Include(ticket => ticket.Assignee)
            .Include(ticket => ticket.CriticalityLevel);

    private async Task ValidateActiveAgentAsync(int userId, CancellationToken ct)
    {
        var isActiveAgent = await db.Users
            .AnyAsync(user => user.Id == userId && user.IsActive
                && user.RoleMappings.Any(mapping => mapping.Role.Code == "agent"), ct);
        if (!isActiveAgent)
            throw new ArgumentException("Исполнитель должен быть активным инженером технической поддержки.");
    }

    private static JsonElement? CloneObject(JsonElement? element)
    {
        if (element is not JsonElement value)
            return null;
        if (value.ValueKind != JsonValueKind.Object)
            throw new ArgumentException("customFieldsData должен быть JSON-объектом.");

        return value.Clone();
    }

    private async Task NotifyRecipientsAsync(
        Ticket ticket,
        int actorId,
        string type,
        string message,
        CancellationToken ct)
    {
        var recipientIds = new HashSet<int> { ticket.CreatorId };
        if (ticket.RequesterId is int requesterId)
            recipientIds.Add(requesterId);
        if (ticket.AssigneeId is int assigneeId)
            recipientIds.Add(assigneeId);
        recipientIds.Remove(actorId);

        foreach (var recipientId in recipientIds)
            await CreateNotificationAsync(recipientId, type, message, ticket.Id, ct);
    }

    private async Task CreateNotificationAsync(
        int userId,
        string type,
        string message,
        int? ticketId,
        CancellationToken ct)
    {
        if (notificationService is not null)
        {
            await notificationService.CreateNotification(userId, type, message, ticketId, ct);
            return;
        }

        db.Notifications.Add(new Notification
        {
            UserId = userId,
            Type = type,
            Title = message,
            Body = null,
            TicketId = ticketId,
            IsRead = false,
            CreatedAt = DateTimeOffset.UtcNow
        });
    }

    private static void AddAudit(
        Ticket ticket,
        int? userId,
        string field,
        string? oldValue,
        string? newValue,
        bool includeUnchanged = false)
    {
        if (!includeUnchanged && oldValue == newValue)
            return;

        ticket.AuditLogs.Add(new TicketAuditLog
        {
            UserId = userId,
            FieldName = field,
            OldValue = oldValue,
            NewValue = newValue,
            ChangedAt = DateTimeOffset.UtcNow
        });
    }

    private static (int UserId, int? Load, string Strategy) ParseAssignment(TicketAuditLog log)
    {
        try
        {
            using var document = JsonDocument.Parse(log.NewValue ?? "{}");
            var data = document.RootElement;
            if (data.ValueKind == JsonValueKind.Object)
            {
                var id = data.TryGetProperty("assigneeId", out var user) && int.TryParse(user.ToString(), out var key) ? key : 0;
                int? load = data.TryGetProperty("openTickets", out var tickets) && int.TryParse(tickets.ToString(), out var count) ? count : null;
                var strategy = data.TryGetProperty("strategy", out var mode) ? mode.ToString() : "";
                return (id, id == 0 ? null : load, strategy switch
                {
                    "least-loaded" => "Автораспределение по минимальной нагрузке",
                    "assignee-deactivated" => "Переназначение после отключения исполнителя",
                    _ => "Автораспределение"
                });
            }
        }
        catch (JsonException)
        {
            // Older audit entries may lack structured assignment details.
        }
        return (0, null, "Автораспределение без подробностей");
    }

    private static string FormatAuditEvent(TicketAuditLog log, string oldValue, string newValue)
    {
        if (log.FieldName == "created")
            return "Заявка создана";
        if (log.FieldName == "automaticEscalation")
            return string.Equals(log.OldValue, log.NewValue, StringComparison.Ordinal)
                ? $"Система запустила эскалацию из-за нарушения SLA. Критичность осталась максимальной: {log.NewValue}"
                : $"Система запустила эскалацию из-за нарушения SLA. Критичность повышена до {log.NewValue}";
        if (log.FieldName == "escalationStarted")
            return "Ручная эскалация запущена";
        if (log.FieldName == "escalationAccepted")
            return "Эскалация принята в работу";

        if (log.FieldName == "escalationRejected")
            return $"Эскалация отклонена. Причина: {log.NewValue}";
        if (log.FieldName == "customFieldsData")
            return "Изменены дополнительные поля заявки";

        var fieldName = log.FieldName switch
        {
            "priority" => "Приоритет",
            "statusId" => "Статус",
            "assigneeId" => "Исполнитель",
            "requesterId" => "Заявитель",
            "criticalityLevelId" => "Критичность",
            "assigneeGroupId" => "Группа исполнителей",
            _ => log.FieldName
        };
        var change = log.OldValue is null
            ? newValue
            : $"{oldValue} → {newValue}";
        var verb = log.FieldName is "criticalityLevelId" or "assigneeGroupId" ? "изменена" : "изменен";
        return $"{fieldName} {verb}: {change}";
    }

    private static TicketResponse ToResponse(Ticket ticket) => new(
        ticket.Id,
        ticket.TicketNumber,
        ticket.Title,
        ticket.Description,
        ticket.TypeId,
        ticket.Type.Name,
        ticket.StatusId,
        ticket.Status.Name,
        ticket.Status.Code == EscalatedStatusCode ? ticket.CriticalityLevel?.Name ?? ticket.Priority : ticket.Priority,
        ticket.CriticalityLevelId,
        ticket.ServiceId,
        ticket.CreatorId,
        ticket.Creator.FullName,
        ticket.RequesterId,
        ticket.Requester?.FullName,
        ticket.AssigneeId,
        ticket.Assignee?.FullName,
        ticket.AssigneeGroupId,
        ticket.AssetId,
        ticket.CustomFieldsData is JsonElement fields ? fields.Clone() : null,
        ticket.CreatedAt,
        ticket.UpdatedAt,
        ticket.SlaReactionDeadline,
        ticket.SlaResolutionDeadline,
        ticket.SlaReactionStartedAt,
        ticket.SlaResolutionStartedAt,
        ticket.ActualReactionTime,
        ticket.ActualResolutionTime,
        ticket.SlaReactionBreachedAt,
        ticket.SlaResolutionBreachedAt,
        ticket.SlaReactionElapsedMinutes,
        ticket.SlaResolutionElapsedMinutes,
        ticket.IsSlaPaused);

    private static TicketMessageResponse ToMessageResponse(TicketMessage message) => new(
        message.Id,
        message.TicketId,
        message.AuthorId,
        message.Author.FullName,
        message.MessageBody,
        message.IsInternal ?? false,
        message.SourceType,
        message.Attachments.Select(attachment => new TicketAttachmentResponse(attachment.Id, attachment.FileName)).ToArray(),
        message.CreatedAt);

    private static PendingEscalationResponse ToPendingEscalation(TicketEscalation escalation)
    {
        var ticket = escalation.Ticket;

        return new PendingEscalationResponse(
            escalation.Id,
            ticket.Id,
            ticket.TicketNumber,
            ticket.Title,
            ticket.TypeId,
            ticket.Type.Name,
            ticket.StatusId,
            ticket.Status.Name,
            ticket.CriticalityLevelId,
            ticket.CriticalityLevel?.Name,
            ticket.EscalationLevel,
            ticket.AssigneeId,
            ticket.Assignee?.FullName,
            escalation.InitiatorUserId,
            escalation.Initiator?.FullName ?? "Автоматически (SLA)",
            escalation.EscalatedAt,
            escalation.AcceptedByUserId,
            escalation.AcceptedAt);
    }

    private static string? NormalizeComment(string? comment)
    {
        if (string.IsNullOrWhiteSpace(comment))
            return null;

        return comment.Trim();
    }

    private static IReadOnlyList<int> ParseNotifiedUserIds(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return [];

        try
        {
            return JsonSerializer.Deserialize<int[]>(raw) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
