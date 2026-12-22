using System.Globalization;
using System.Text.Json;
using itsm.Application.Common.Interfaces;
using itsm.Application.Common.Models;
using itsm.Domain.Entities;
using itsm.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace itsm.Infrastructure.Persistence.Services;

public sealed class ServiceDeskSettingsService(ItsmDbContext db) : IServiceDeskSettingsService
{
    private const int MinCriticalityLevels = 3;
    private const int MaxCriticalityLevels = 5;
    private const string ClosedStatusCode = "closed";
    private const string PortalUserRoleCode = "portal_user";
    private const string HolidayDescription = "service-desk-settings";
    private const string DefaultWorkingHours = "09:00-18:00";
    private static readonly string[] DayNames = ["Вс", "Пн", "Вт", "Ср", "Чт", "Пт", "Сб"];

    public async Task<ServiceDeskSettingsDto> GetAsync(bool canManageAdminCreation, CancellationToken ct = default)
    {
        var tenant = await GetTenantAsync(ct);
        var policy = await db.PasswordPolicies.AsNoTracking().FirstOrDefaultAsync(item => item.Id == db.CurrentTenantId, ct);
        var criticalities = await LoadCriticalitiesAsync(ct);
        var ticketTypes = await GetTicketTypesAsync(ct);
        var assignment = await db.AssignmentSettings.AsNoTracking().FirstOrDefaultAsync(item => item.Id == 1, ct);
        var manualAssignerName = assignment?.ManualAssignerUserId is int manualAssignerId
            ? await db.Users.Where(user => user.Id == manualAssignerId).Select(user => user.FullName).FirstOrDefaultAsync(ct)
            : null;
        var portalAccounts = await db.Users
            .AsNoTracking()
            .Where(user => user.RoleMappings.Any(mapping => mapping.Role.Code == PortalUserRoleCode))
            .OrderBy(user => user.Username)
            .Select(user => user.Username)
            .ToArrayAsync(ct);
        var workingSchedule = await db.WorkingSchedules.AsNoTracking()
            .Where(item => item.TenantId == tenant.Id && item.ScheduleType == "work_hours" && item.IsActive)
            .OrderBy(item => item.Id)
            .FirstOrDefaultAsync(ct);
        var week = new Dictionary<string, WorkPeriodDto[]>();
        var workingHours = DefaultWorkingHours;
        IReadOnlyList<string> workingDays = ["Пн", "Вт", "Ср", "Чт", "Пт"];
        if (workingSchedule is not null)
        {
            var hours = await db.WorkingHours.AsNoTracking()
                .Where(item => item.WorkingScheduleId == workingSchedule.Id)
                .OrderBy(item => item.DayOfWeek)
                .ToArrayAsync(ct);
            if (hours.Length > 0)
            {
                var first = hours[0];
                var start = first.StartTime.ToString("HH:mm", CultureInfo.InvariantCulture);
                var end = first.EndTime.ToString("HH:mm", CultureInfo.InvariantCulture);
                workingHours = $"{start}-{end}";
                if (hours.Any(hour => hour.DayOfWeek is < 0 or > 6))
                    throw new InvalidOperationException("В сохранённом SLA-расписании указан некорректный день недели.");
                week = hours.GroupBy(hour => DayNames[hour.DayOfWeek]).ToDictionary(group => group.Key,
                    group => group.OrderBy(h => h.StartTime).Select(h =>
                        new WorkPeriodDto(h.StartTime.ToString("HH:mm"), h.EndTime.ToString("HH:mm"))).ToArray());
                workingDays = week.Keys.ToArray();
            }
        }
        var holidays = await db.CalendarExceptions.AsNoTracking()
            .Where(item => item.TenantId == tenant.Id
                && item.Description == HolidayDescription)
            .OrderBy(item => item.ExceptionDate)
            .ToArrayAsync(ct);

        var statuses = await db.TicketStatuses.AsNoTracking().Where(status => status.Code != "escalated")
            .OrderBy(status => status.SortOrder).ThenBy(status => status.Id).ToArrayAsync(ct);
        var counts = await db.Tickets.GroupBy(t => t.StatusId)
            .Select(g => new { Id = g.Key, Count = g.Count() }).ToDictionaryAsync(t => t.Id, t => t.Count, ct);
        var transitions = await db.TicketStatusTransitions.AsNoTracking()
            .Where(edge => edge.FromStatus.TenantId == tenant.Id && edge.ToStatus.TenantId == tenant.Id
                && edge.FromStatus.Code != "escalated" && edge.ToStatus.Code != "escalated")
            .Select(edge => new { edge.FromStatusId, edge.ToStatus.Name }).ToArrayAsync(ct);

        return new ServiceDeskSettingsDto
        {
            Statuses = statuses.Select(status => new WorkflowStatus(status.Id, status.Name, status.IsSlaPausing, IsSystemStatus(status), counts.GetValueOrDefault(status.Id))).ToArray(),
            StatusTransitions = statuses.ToDictionary(status => status.Name,
                status => transitions.Where(edge => edge.FromStatusId == status.Id).Select(edge => edge.Name).ToArray()),
            DisabledDeskPermissions = tenant.DisabledDeskPermissions,
            ReportAccessRoles = tenant.ReportAccessRoles,
            AllowAdminsCreateAdmins = tenant.AllowAdminsCreateAdmins,
            CanManageAdminCreation = canManageAdminCreation,
            SlaEnabled = tenant.SlaEnabled,
            SlaMode = tenant.SlaMode,
            WorkingHours = workingHours,
            WorkingDays = workingDays,
            Calendar = new WorkCalendarDto(workingSchedule?.TimeZoneId ?? "Europe/Moscow",
                DayNames.ToDictionary(day => day, day => week.GetValueOrDefault(day)
                    ?? (workingDays.Contains(day) ? [new WorkPeriodDto("09:00", "18:00")] : [])),
                holidays.Select(item => new WorkDateDto(item.ExceptionDate, !item.IsWorkDay ? [] :
                    (JsonSerializer.Deserialize<SlaWorkingInterval[]>(item.WorkingHoursJson ?? "[]", JsonSerializerOptions.Web) ?? [])
                        .Select(period => new WorkPeriodDto(FormatMinute(period.StartMinute), FormatMinute(period.EndMinute))).ToArray())).ToArray()),
            Holidays = holidays.Where(item => !item.IsWorkDay).Select(item => item.ExceptionDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).ToArray(),
            AssignmentMode = assignment?.Mode ?? "auto",
            ManualAssignerUserId = assignment?.ManualAssignerUserId,
            AutoAssignmentRoles = assignment?.AutoAssignmentRoles ?? ["agent"],
            AutoAssignmentExcludedUserIds = assignment?.AutoAssignmentExcludedUserIds ?? [],
            ManualAssignerName = manualAssignerName,
            PortalSlaFields = new PortalSlaVisibilityDto
            {
                ShowReactionTime = tenant.PortalSlaReactionVisible,
                ShowResolutionTime = tenant.PortalSlaResolutionVisible
            },
            PasswordPolicy = ToPasswordPolicyDto(policy),
            MaxCriticalityLevels = MaxCriticalityLevels,
            MinCriticalityLevels = MinCriticalityLevels,
            Criticalities = criticalities,
            TicketTypes = ticketTypes,
            ArchivedTicketTypes = await LoadTicketTypesAsync(true, ct),
            PortalAccounts = portalAccounts
        };
    }

    public async Task<ServiceDeskSettingsDto> UpdateAsync(
        UpdateServiceDeskSettingsRequest request,
        bool canManageAdminCreation,
        CancellationToken ct = default)
    {
        await using var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(ct)
            : null;

        var tenant = await GetTenantAsync(ct);

        if (request.AllowAdminsCreateAdmins is bool allowAdmins)
        {
            if (!canManageAdminCreation && allowAdmins != tenant.AllowAdminsCreateAdmins)
                throw new UnauthorizedAccessException("Настройку прав администраторов может изменять только владелец тенанта.");
            tenant.AllowAdminsCreateAdmins = allowAdmins;
        }

        if (request.DisabledDeskPermissions is { } disabled)
        {
            if (!canManageAdminCreation)
                throw new UnauthorizedAccessException("Матрицу прав изменяет только владелец тенанта.");
            string[] actions = ["queue", "assign", "priority", "accept", "reject", "users", "sla"];
            string[] rolesAllowed = ["admin", "manager", "agent"];
            var valid = actions.SelectMany(action => rolesAllowed.Select(role => $"{action}.{role}")).ToHashSet();
            if (disabled.Any(key => !valid.Contains(key)))
                throw new ArgumentException("Неизвестное действие или роль в матрице прав.");
            tenant.DisabledDeskPermissions = disabled.Distinct().Order().ToArray();
        }

        if (request.ReportAccessRoles is { } roles)
        {
            if (roles.Any(role => role is not ("admin" or "manager" or "agent")))
                throw new ArgumentException("Недопустимая роль для отчётов.");
            if (!canManageAdminCreation && !roles.Order().SequenceEqual(tenant.ReportAccessRoles.Order()))
                throw new UnauthorizedAccessException("Доступ к отчётам настраивает владелец тенанта.");
            tenant.ReportAccessRoles = roles.Distinct().ToArray();
        }

        if (request.SlaEnabled is bool slaEnabled)
            tenant.SlaEnabled = slaEnabled;

        if (request.SlaMode is string slaMode)
        {
            var mode = slaMode.Trim().ToLowerInvariant();
            if (mode is not ("24/7" or "working-hours"))
                throw new ArgumentException("Режим SLA должен быть 24/7 или working-hours.");
            tenant.SlaMode = mode;
        }

        if (request.Calendar is not null || request.WorkingHours is not null || request.WorkingDays is not null || request.Holidays is not null)
            await ApplyWorkingScheduleAsync(
                request.WorkingHours ?? DefaultWorkingHours,
                request.WorkingDays ?? ["Пн", "Вт", "Ср", "Чт", "Пт"],
                request.Holidays ?? [],
                request.Calendar,
                ct);

        if (request.AssignmentMode is not null || request.AutoAssignmentRoles is not null
            || request.AutoAssignmentExcludedUserIds is not null)
            await ApplyAssignmentSettingsAsync(request, ct);

        if (request.PortalSlaFields is { } portal)
        {
            tenant.PortalSlaReactionVisible = portal.ShowReactionTime;
            tenant.PortalSlaResolutionVisible = portal.ShowResolutionTime;
        }

        if (request.PasswordPolicy is { } passwordPolicy)
        {
            ValidatePasswordPolicy(passwordPolicy);
            var existing = await db.PasswordPolicies.FirstOrDefaultAsync(item => item.Id == db.CurrentTenantId, ct);
            if (existing is null)
            {
                existing = new PasswordPolicy { Id = db.CurrentTenantId };
                db.PasswordPolicies.Add(existing);
            }

            CopyPasswordPolicy(passwordPolicy, existing);
            existing.UpdatedAt = DateTimeOffset.UtcNow;
        }

        if (request.Statuses != null || request.StatusTransitions != null)
            await SaveWorkflowAsync(request.Statuses, request.StatusTransitions, ct);

        if (request.Criticalities is { } criticalities)
        {
            ValidateCriticalities(criticalities);
            await ApplyCriticalitiesAsync(criticalities, ct);
            await db.SaveChangesAsync(ct);
        }

        if (request.TicketTypes is { } ticketTypes)
            await ApplyTicketTypesAsync(ticketTypes, ct);

        await db.SaveChangesAsync(ct);
        if (request.Criticalities != null || request.TicketTypes != null)
        {
            await EnsureDefaultSlaValuesAsync(ct);
            await db.SaveChangesAsync(ct);
        }
        if (transaction is not null)
            await transaction.CommitAsync(ct);

        return await GetAsync(canManageAdminCreation, ct);
    }

    public async Task<PasswordPolicyDto> GetPasswordPolicyAsync(CancellationToken ct = default)
    {
        var policy = await db.PasswordPolicies.AsNoTracking().FirstOrDefaultAsync(item => item.Id == db.CurrentTenantId, ct);
        return ToPasswordPolicyDto(policy);
    }

    public async Task<PasswordPolicyDto> UpdatePasswordPolicyAsync(UpdatePasswordPolicyRequest request, CancellationToken ct = default)
    {
        ValidatePasswordPolicy(request);

        var policy = await db.PasswordPolicies.FirstOrDefaultAsync(item => item.Id == db.CurrentTenantId, ct);
        if (policy is null)
        {
            policy = new PasswordPolicy { Id = db.CurrentTenantId };
            db.PasswordPolicies.Add(policy);
        }

        CopyPasswordPolicy(request, policy);
        policy.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return ToPasswordPolicyDto(policy);
    }

    public async Task<IReadOnlyList<CriticalityLevelDto>> GetCriticalityLevelsAsync(CancellationToken ct = default) =>
        await LoadCriticalitiesAsync(ct);

    public async Task<CriticalityLevelDto> CreateCriticalityLevelAsync(CreateCriticalityLevelRequest request, CancellationToken ct = default)
    {
        var activeCount = await db.CriticalityLevels.CountAsync(level => level.IsActive, ct);
        if (activeCount >= MaxCriticalityLevels)
            throw new InvalidOperationException($"Максимальное количество уровней критичности — {MaxCriticalityLevels}.");

        var code = NormalizeCode(request.Code, "level");
        await EnsureCriticalityCodeUniqueAsync(code, null, ct);
        await EnsureCriticalityNameUniqueAsync(request.Name, null, ct);

        var level = new CriticalityLevel
        {
            TenantId = db.CurrentTenantId,
            Code = code,
            Name = request.Name.Trim(),
            SortOrder = request.SortOrder,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.CriticalityLevels.Add(level);
        await db.SaveChangesAsync(ct);
        await EnsureDefaultSlaValuesAsync(ct);
        await db.SaveChangesAsync(ct);
        return (await LoadCriticalitiesAsync(ct)).Single(item => item.Id == level.Id);
    }

    public async Task<CriticalityLevelDto> UpdateCriticalityLevelAsync(
        int id,
        UpdateCriticalityLevelRequest request,
        CancellationToken ct = default)
    {
        var level = await db.CriticalityLevels.FirstOrDefaultAsync(item => item.Id == id, ct)
            ?? throw new KeyNotFoundException("Уровень критичности не найден.");

        var activeCount = await db.CriticalityLevels.CountAsync(item => item.IsActive, ct);
        if (!request.IsActive && level.IsActive && activeCount - 1 < MinCriticalityLevels)
            throw new ArgumentException($"Должно оставаться не менее {MinCriticalityLevels} активных уровней критичности.");
        if (request.IsActive && !level.IsActive && activeCount + 1 > MaxCriticalityLevels)
            throw new InvalidOperationException($"Максимальное количество уровней критичности — {MaxCriticalityLevels}.");

        await EnsureCriticalityNameUniqueAsync(request.Name, id, ct);
        level.Name = request.Name.Trim();
        level.SortOrder = request.SortOrder;
        level.IsActive = request.IsActive;
        await db.SaveChangesAsync(ct);
        return (await LoadCriticalitiesAsync(ct)).Single(item => item.Id == id);
    }

    public async Task DeleteCriticalityLevelAsync(int id, CancellationToken ct = default)
    {
        var level = await db.CriticalityLevels.FirstOrDefaultAsync(item => item.Id == id, ct)
            ?? throw new KeyNotFoundException("Уровень критичности не найден.");

        var activeCount = await db.CriticalityLevels.CountAsync(item => item.IsActive, ct);
        if (level.IsActive && activeCount - 1 < MinCriticalityLevels)
            throw new ArgumentException($"Должно оставаться не менее {MinCriticalityLevels} активных уровней критичности.");

        var assignedTickets = await db.Tickets.CountAsync(ticket => ticket.CriticalityLevelId == id, ct);
        if (assignedTickets > 0)
            throw new InvalidOperationException(
                $"Уровень «{level.Name}» назначен хотя бы одной заявке и не может быть удалён.");

        var escalations = await db.TicketEscalations
            .CountAsync(escalation => escalation.FromCriticalityLevelId == id || escalation.ToCriticalityLevelId == id, ct);
        if (escalations > 0)
            throw new InvalidOperationException(
                $"Уровень «{level.Name}» используется в истории эскалаций и не может быть удалён.");

        var slaValues = await db.SlaValues.Where(value => value.CriticalityLevelId == id).ToArrayAsync(ct);
        db.SlaValues.RemoveRange(slaValues);
        db.CriticalityLevels.Remove(level);
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<TicketTypeDto>> GetTicketTypesAsync(CancellationToken ct = default)
        => await LoadTicketTypesAsync(false, ct);

    private async Task<IReadOnlyList<TicketTypeDto>> LoadTicketTypesAsync(bool archived, CancellationToken ct)
    {
        var types = await db.TicketTypes
            .AsNoTracking()
            .Where(type => type.IsArchived == archived)
            .OrderBy(type => type.Id)
            .ToArrayAsync(ct);
        var typeIds = types.Select(type => type.Id).ToArray();
        var slaValues = typeIds.Length == 0
            ? []
            : await db.SlaValues
                .AsNoTracking()
                .Where(value => typeIds.Contains(value.TicketTypeId))
                .OrderBy(value => value.CriticalityLevelId)
                .ToArrayAsync(ct);

        var closedStatusId = await db.TicketStatuses
            .Where(status => status.Code == ClosedStatusCode)
            .Select(status => (int?)status.Id)
            .FirstOrDefaultAsync(ct);
        var activeTicketCounts = await db.Tickets
            .Where(ticket => closedStatusId == null || ticket.StatusId != closedStatusId)
            .GroupBy(ticket => ticket.TypeId)
            .Select(group => new { TypeId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(item => item.TypeId, item => item.Count, ct);

        return types.Select(type => new TicketTypeDto
        {
            Id = type.Id,
            Code = type.Code,
            Name = type.Name,
            IsBuiltIn = type.IsBuiltIn,
            IsPortalAvailable = type.IsPortalAvailable,
            IsSlaEnabled = type.IsSlaEnabled,
            AssignmentGroupId = type.AssignmentGroupId,
            ActiveTicketCount = activeTicketCounts.GetValueOrDefault(type.Id),
            SlaValues = slaValues
                .Where(value => value.TicketTypeId == type.Id)
                .Select(ToSlaValueDto)
                .ToArray()
        }).ToArray();
    }

    public async Task<TicketTypeDto> CreateTicketTypeAsync(CreateTicketTypeRequest request, CancellationToken ct = default)
    {
        var name = request.Name.Trim();
        await EnsureTicketTypeNameUniqueAsync(name, null, ct);
        var code = NormalizeCode(request.Code, "type");
        await EnsureTicketTypeCodeUniqueAsync(code, null, ct);

        var type = new TicketType
        {
            TenantId = db.CurrentTenantId,
            Code = code,
            Name = name,
            IsBuiltIn = false,
            IsPortalAvailable = request.IsPortalAvailable,
            IsSlaEnabled = request.IsSlaEnabled
        };
        db.TicketTypes.Add(type);
        await db.SaveChangesAsync(ct);
        await EnsureDefaultSlaValuesAsync(ct);
        await db.SaveChangesAsync(ct);
        return (await GetTicketTypesAsync(ct)).Single(item => item.Id == type.Id);
    }

    public async Task<TicketTypeDto> UpdateTicketTypeAsync(int id, UpdateTicketTypeRequest request, CancellationToken ct = default)
    {
        var type = await db.TicketTypes.FirstOrDefaultAsync(item => item.Id == id && !item.IsArchived, ct)
            ?? throw new KeyNotFoundException("Тип заявки не найден.");

        var name = request.Name.Trim();
        await EnsureTicketTypeNameUniqueAsync(name, id, ct);
        type.Name = name;
        type.IsPortalAvailable = type.Code != "repair" && request.IsPortalAvailable;
        if (request.IsSlaEnabled is bool slaEnabled)
            type.IsSlaEnabled = slaEnabled;
        await db.SaveChangesAsync(ct);
        return (await GetTicketTypesAsync(ct)).Single(item => item.Id == id);
    }

    public async Task DeleteTicketTypeAsync(int id, CancellationToken ct = default) =>
        await ArchiveTicketTypeAsync(id, ct);

    public async Task<SlaSettingsDto> GetSlaSettingsAsync(CancellationToken ct = default)
    {
        var tenant = await GetTenantAsync(ct);
        return new SlaSettingsDto { IsEnabled = tenant.SlaEnabled };
    }

    public async Task<SlaSettingsDto> UpdateSlaSettingsAsync(SlaSettingsDto request, CancellationToken ct = default)
    {
        var tenant = await GetTenantAsync(ct);
        tenant.SlaEnabled = request.IsEnabled;
        await db.SaveChangesAsync(ct);
        return new SlaSettingsDto { IsEnabled = tenant.SlaEnabled, ActiveWorkingScheduleId = request.ActiveWorkingScheduleId };
    }

    public async Task<PortalSlaVisibilityDto> GetPortalSlaVisibilityAsync(CancellationToken ct = default)
    {
        var tenant = await GetTenantAsync(ct);
        return new PortalSlaVisibilityDto
        {
            ShowReactionTime = tenant.PortalSlaReactionVisible,
            ShowResolutionTime = tenant.PortalSlaResolutionVisible
        };
    }

    public async Task<PortalSlaVisibilityDto> UpdatePortalSlaVisibilityAsync(PortalSlaVisibilityDto request, CancellationToken ct = default)
    {
        var tenant = await GetTenantAsync(ct);
        tenant.PortalSlaReactionVisible = request.ShowReactionTime;
        tenant.PortalSlaResolutionVisible = request.ShowResolutionTime;
        await db.SaveChangesAsync(ct);
        return request;
    }

    public async Task SetTicketTypeSlaEnabledAsync(int ticketTypeId, bool enabled, CancellationToken ct = default)
    {
        var type = await db.TicketTypes.FirstOrDefaultAsync(item => item.Id == ticketTypeId && !item.IsArchived, ct)
            ?? throw new KeyNotFoundException("Тип заявки не найден.");
        type.IsSlaEnabled = enabled;
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<SlaValueDto>> GetSlaValuesAsync(int? ticketTypeId, CancellationToken ct = default)
    {
        var typeIds = await GetActiveTicketTypeIdsAsync(ct);
        if (ticketTypeId is int requestedTypeId)
        {
            if (!typeIds.Contains(requestedTypeId))
                throw new KeyNotFoundException("Тип заявки не найден.");
            typeIds = [requestedTypeId];
        }

        return await db.SlaValues
            .AsNoTracking()
            .Where(value => typeIds.Contains(value.TicketTypeId))
            .OrderBy(value => value.TicketTypeId)
            .ThenBy(value => value.CriticalityLevelId)
            .Select(value => new SlaValueDto
            {
                TicketTypeId = value.TicketTypeId,
                CriticalityLevelId = value.CriticalityLevelId,
                ReactionTimeMinutes = value.ReactionTimeMinutes,
                ResolutionTimeMinutes = value.ResolutionTimeMinutes,
                IsDisabled = value.IsDisabled,
                UpdatedAt = value.UpdatedAt
            })
            .ToArrayAsync(ct);
    }

    public async Task<SlaValueDto> UpsertSlaValueAsync(SaveSlaValueRequest request, CancellationToken ct = default)
    {
        await EnsureTicketTypeExistsAsync(request.TicketTypeId, ct);
        await EnsureCriticalityExistsAsync(request.CriticalityLevelId, ct);
        var value = await UpsertSlaValueAsync(
            request.TicketTypeId,
            request.CriticalityLevelId,
            request.ReactionTimeMinutes,
            request.ResolutionTimeMinutes,
            request.IsDisabled,
            ct);
        await db.SaveChangesAsync(ct);
        return ToSlaValueDto(value);
    }

    public async Task<IReadOnlyList<SlaValueDto>> SaveTicketTypeSlaValuesAsync(
        int ticketTypeId,
        IReadOnlyList<TicketTypeSlaValueItem> items,
        CancellationToken ct = default)
    {
        await EnsureTicketTypeExistsAsync(ticketTypeId, ct);
        foreach (var item in items)
        {
            var criticalityId = await ResolveCriticalityIdAsync(item, ct);
            if (item.ReactionTimeMinutes is < 0 || item.ResolutionTimeMinutes is < 0)
                throw new ArgumentException("Длительности SLA не могут быть отрицательными.");
            await UpsertSlaValueAsync(
                ticketTypeId,
                criticalityId,
                item.ReactionTimeMinutes ?? 60,
                item.ResolutionTimeMinutes ?? 240,
                item.IsDisabled,
                ct);
        }

        await db.SaveChangesAsync(ct);
        return await GetSlaValuesAsync(ticketTypeId, ct);
    }

    private static bool IsSystemStatus(TicketStatus status) =>
        status.Code is "new" or "pending" or "in_progress" or "review" or "closed";

    private async Task ApplyAssignmentSettingsAsync(UpdateServiceDeskSettingsRequest request, CancellationToken ct)
    {
        var setting = await db.AssignmentSettings.FirstOrDefaultAsync(item => item.Id == 1, ct);
        var mode = request.AssignmentMode?.Trim().ToLowerInvariant();
        if (mode is not null and not ("auto" or "manual"))
            throw new ArgumentException("Режим назначения должен быть auto или manual.");

        var assignerId = mode == "manual" ? request.ManualAssignerUserId : null;
        if (assignerId is int requestedAssignerId && !await db.Users.AnyAsync(user =>
            user.Id == requestedAssignerId
            && user.IsActive
            && user.RoleMappings.Any(mapping =>
                mapping.Role.Code == "admin"
                || mapping.Role.Code == "tenant_owner"
                || mapping.Role.Code == "manager"), ct))
            throw new ArgumentException("Ответственным за ручное назначение может быть только активный администратор или менеджер.");

        var roles = request.AutoAssignmentRoles;
        if (roles is not null && (roles.Length == 0 || roles.Any(role => role is not ("agent" or "manager" or "admin"))))
            throw new ArgumentException("Выберите хотя бы одну роль для автораспределения: инженер, руководитель или администратор.");

        var excludedUserIds = request.AutoAssignmentExcludedUserIds;
        if (excludedUserIds is not null)
        {
            var newIds = excludedUserIds.Except(setting?.AutoAssignmentExcludedUserIds ?? []).ToArray();
            if (newIds.Length > 0 && await db.Users.CountAsync(user => newIds.Contains(user.Id), ct) != newIds.Length)
                throw new ArgumentException("Из автораспределения можно исключать только пользователей текущего тенанта.");
        }

        if (setting is null)
        {
            setting = new AssignmentSetting { Id = 1, TenantId = db.CurrentTenantId };
            db.AssignmentSettings.Add(setting);
        }

        if (mode is not null)
        {
            setting.Mode = mode;
            setting.ManualAssignerUserId = assignerId;
        }
        if (roles is not null)
            setting.AutoAssignmentRoles = roles.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (excludedUserIds is not null)
            setting.AutoAssignmentExcludedUserIds = excludedUserIds.Distinct().Order().ToArray();
        setting.UpdatedAt = DateTimeOffset.UtcNow;
    }

    private async Task SaveWorkflowAsync(WorkflowStatus[]? items, Dictionary<string, string[]>? transitions, CancellationToken ct)
    {
        if (items == null || transitions == null || items.Length == 0)
            throw new ArgumentException("Сохраните статусы вместе с переходами.");
        if (items.Any(item => string.IsNullOrWhiteSpace(item.Name) || item.Name != item.Name.Trim()
            || item.Name.Length > 100 || item.Name == "Эскалирована")
            || items.DistinctBy(item => item.Name, StringComparer.OrdinalIgnoreCase).Count() != items.Length)
            throw new ArgumentException("Укажите уникальные названия статусов без пробелов по краям. Эскалация учитывается отдельно.");

        var saved = await db.TicketStatuses.Where(status => status.Code != "escalated").ToDictionaryAsync(status => status.Id, ct);
        var ids = items.Where(item => item.Id.HasValue).Select(item => item.Id!.Value).ToArray();
        if (ids.Distinct().Count() != ids.Length || ids.Any(id => !saved.ContainsKey(id)))
            throw new ArgumentException("Список статусов изменился. Обновите страницу.");
        var removed = saved.Values.Where(status => !ids.Contains(status.Id)).ToArray();
        if (removed.Any(IsSystemStatus) || items.Any(item => item.Id is int id && IsSystemStatus(saved[id]) && saved[id].Name != item.Name))
            throw new ArgumentException("Системные статусы нельзя удалять или переименовывать.");
        var removedIds = removed.Select(status => status.Id).ToArray();
        if (await db.Tickets.AnyAsync(ticket => removedIds.Contains(ticket.StatusId), ct))
            throw new InvalidOperationException("Сначала переведите заявки из удаляемого статуса.");

        var start = saved.Values.Single(status => status.Code == "new").Name;
        var end = saved.Values.Single(status => status.Code == "closed").Name;
        var names = items.Select(item => item.Name).ToHashSet();
        if (!names.SetEquals(transitions.Keys) || transitions.Any(pair => pair.Value == null
            || pair.Value.Any(target => !names.Contains(target) || target == pair.Key || target == start || pair.Key == end)))
            throw new ArgumentException("Проверьте матрицу переходов и начальный и конечный статусы.");

        var reachable = new HashSet<string> { start };
        var closable = new HashSet<string> { end };
        for (var pass = 0; pass < items.Length; pass++)
        {
            foreach (var (source, targets) in transitions)
            {
                if (reachable.Contains(source)) reachable.UnionWith(targets);
                if (targets.Any(closable.Contains)) closable.Add(source);
            }
        }
        foreach (var name in names)
        {
            if (!reachable.Contains(name)) throw new ArgumentException($"В статус «{name}» нет пути из начального статуса.");
            if (!closable.Contains(name)) throw new ArgumentException($"Из статуса «{name}» нет пути к закрытию.");
        }

        var byName = new Dictionary<string, TicketStatus>();
        foreach (var item in items)
        {
            var status = item.Id is int id ? saved[id] : new TicketStatus
            {
                TenantId = db.CurrentTenantId, Code = $"custom_{Guid.NewGuid():N}"
            };
            status.Name = item.Name;
            status.IsSlaPausing = item.PausesSla;
            status.SortOrder = byName.Count + 1;
            byName.Add(item.Name, status);
            if (item.Id == null) db.TicketStatuses.Add(status);
        }

        var existing = await db.TicketStatusTransitions
            .Where(edge => edge.FromStatus.TenantId == db.CurrentTenantId && edge.ToStatus.TenantId == db.CurrentTenantId
                && edge.FromStatus.Code != "escalated" && edge.ToStatus.Code != "escalated").ToArrayAsync(ct);
        var desired = transitions.SelectMany(pair => pair.Value.Select(target => (From: byName[pair.Key], To: byName[target]))).ToHashSet();
        foreach (var edge in existing)
            if (!desired.Remove((saved[edge.FromStatusId], saved[edge.ToStatusId])))
                db.TicketStatusTransitions.Remove(edge);
        db.TicketStatuses.RemoveRange(removed);
        foreach (var (from, to) in desired)
            db.TicketStatusTransitions.Add(new TicketStatusTransition { FromStatus = from, ToStatus = to });
    }

    private async Task ApplyCriticalitiesAsync(IReadOnlyList<CriticalitySettingsItem> items, CancellationToken ct)
    {
        var levels = await db.CriticalityLevels.ToArrayAsync(ct);
        var requestedIds = items.Where(item => item.Id > 0).Select(item => item.Id).ToHashSet();
        foreach (var level in levels.Where(level => !requestedIds.Contains(level.Id)))
        {
            var assignedTickets = await db.Tickets.CountAsync(ticket => ticket.CriticalityLevelId == level.Id, ct);
            if (assignedTickets > 0)
                throw new InvalidOperationException(
                    $"Уровень «{level.Name}» назначен хотя бы одной заявке и не может быть удалён.");
            var slaValues = await db.SlaValues.Where(value => value.CriticalityLevelId == level.Id).ToArrayAsync(ct);
            db.SlaValues.RemoveRange(slaValues);
            db.CriticalityLevels.Remove(level);
        }

        await db.SaveChangesAsync(ct);

        foreach (var item in items)
        {
            if (item.Id > 0)
            {
                var level = levels.FirstOrDefault(level => level.Id == item.Id)
                    ?? throw new KeyNotFoundException($"Уровень критичности {item.Id} не найден.");
                await EnsureCriticalityNameUniqueAsync(item.Name, item.Id, ct);
                level.Name = item.Name.Trim();
                level.SortOrder = item.SortOrder;
                level.IsActive = item.IsActive;
                continue;
            }

            await EnsureCriticalityNameUniqueAsync(item.Name, null, ct);
            var code = NormalizeCode(item.Code ?? item.Name, "level");
            await EnsureCriticalityCodeUniqueAsync(code, null, ct);
            db.CriticalityLevels.Add(new CriticalityLevel
            {
                TenantId = db.CurrentTenantId,
                Code = code,
                Name = item.Name.Trim(),
                SortOrder = item.SortOrder,
                IsActive = item.IsActive,
                CreatedAt = DateTimeOffset.UtcNow
            });
        }

        await db.SaveChangesAsync(ct);
        await EnsureDefaultSlaValuesAsync(ct);
        await db.SaveChangesAsync(ct);
    }

    private async Task ApplyTicketTypesAsync(IReadOnlyList<TicketTypeSettingsItem> items, CancellationToken ct)
    {
        var types = await db.TicketTypes.Where(type => !type.IsArchived).ToArrayAsync(ct);
        var requestedIds = items.Where(item => item.Id > 0).Select(item => item.Id).ToHashSet();
        foreach (var type in types.Where(type => !requestedIds.Contains(type.Id) && !type.IsBuiltIn))
            await ArchiveTicketTypeAsync(type.Id, ct, saveChanges: false);

        await db.SaveChangesAsync(ct);

        foreach (var item in items)
        {
            TicketType type;
            if (item.Id > 0)
            {
                type = types.FirstOrDefault(type => type.Id == item.Id)
                    ?? await db.TicketTypes.FirstOrDefaultAsync(type => type.Id == item.Id && type.IsArchived, ct)
                    ?? throw new KeyNotFoundException($"Тип заявки {item.Id} не найден.");
                type.IsArchived = false;
                await EnsureTicketTypeNameUniqueAsync(item.Name, type.Id, ct);
                type.Name = item.Name.Trim();
                type.IsPortalAvailable = type.Code != "repair" && item.IsPortalAvailable;
                type.IsSlaEnabled = item.IsSlaEnabled;
            }
            else
            {
                await EnsureTicketTypeNameUniqueAsync(item.Name, null, ct);
                var code = NormalizeCode(item.Code ?? item.Name, "type");
                await EnsureTicketTypeCodeUniqueAsync(code, null, ct);
                type = new TicketType
                {
                    TenantId = db.CurrentTenantId,
                    Code = code,
                    Name = item.Name.Trim(),
                    IsPortalAvailable = item.IsPortalAvailable,
                    IsSlaEnabled = item.IsSlaEnabled
                };
                db.TicketTypes.Add(type);
                await db.SaveChangesAsync(ct);
            }

            if (item.SlaValues is not { } slaValues)
                continue;

            foreach (var slaItem in slaValues)
            {
                if (slaItem.ReactionTimeMinutes is < 0 || slaItem.ResolutionTimeMinutes is < 0)
                    throw new ArgumentException("Длительности SLA не могут быть отрицательными.");
                if (item.IsSlaEnabled && !slaItem.IsDisabled &&
                    (slaItem.ReactionTimeMinutes is null || slaItem.ResolutionTimeMinutes is null))
                    throw new ArgumentException($"Заполните оба срока SLA для «{item.Name}».");
                var criticalityId = await ResolveCriticalityIdAsync(slaItem, ct);
                await UpsertSlaValueAsync(
                    type.Id,
                    criticalityId,
                    slaItem.ReactionTimeMinutes ?? 60,
                    slaItem.ResolutionTimeMinutes ?? 240,
                    slaItem.IsDisabled,
                    ct);
            }
        }

        await db.SaveChangesAsync(ct);
    }

    private async Task ArchiveTicketTypeAsync(int id, CancellationToken ct = default, bool saveChanges = true)
    {
        var type = await db.TicketTypes.FirstOrDefaultAsync(item => item.Id == id && !item.IsArchived, ct)
            ?? throw new KeyNotFoundException("Тип заявки не найден.");
        if (type.IsBuiltIn || type.Code == "repair")
            throw new InvalidOperationException("Встроенный тип заявки нельзя удалить.");

        var closedStatusId = await db.TicketStatuses
            .Where(status => status.Code == ClosedStatusCode)
            .Select(status => (int?)status.Id)
            .FirstOrDefaultAsync(ct);
        var activeTickets = await db.Tickets
            .CountAsync(ticket => ticket.TypeId == id && (closedStatusId == null || ticket.StatusId != closedStatusId), ct);
        if (activeTickets > 0)
            throw new InvalidOperationException(
                $"Тип «{type.Name}» используется в активных заявках и не может быть удалён.");

        type.IsArchived = true;
        if (saveChanges)
            await db.SaveChangesAsync(ct);
    }

    private async Task<SlaValue> UpsertSlaValueAsync(
        int ticketTypeId,
        int criticalityLevelId,
        int? reactionTimeMinutes,
        int? resolutionTimeMinutes,
        bool isDisabled,
        CancellationToken ct)
    {
        var value = await db.SlaValues.FirstOrDefaultAsync(
            item => item.TicketTypeId == ticketTypeId && item.CriticalityLevelId == criticalityLevelId,
            ct);
        if (value is null)
        {
            value = new SlaValue { TicketTypeId = ticketTypeId, CriticalityLevelId = criticalityLevelId };
            db.SlaValues.Add(value);
        }

        value.ReactionTimeMinutes = reactionTimeMinutes;
        value.ResolutionTimeMinutes = resolutionTimeMinutes;
        value.SlaPolicyId = null;
        value.IsDisabled = isDisabled;
        value.UpdatedAt = DateTimeOffset.UtcNow;
        if (!isDisabled)
        {
            if (value.ReactionTimeMinutes > value.ResolutionTimeMinutes)
                throw new ArgumentException("Срок решения не может быть меньше срока реакции.");
            value.ReactionTimeMinutes ??= 60;
            value.ResolutionTimeMinutes ??= 240;
            if (value.ReactionTimeMinutes is <= 0 || value.ResolutionTimeMinutes is <= 0)
                throw new ArgumentException("Длительности SLA должны быть больше нуля.");
        }
        return value;
    }

    private async Task EnsureDefaultSlaValuesAsync(CancellationToken ct)
    {
        var typeIds = await db.TicketTypes
            .Where(type => !type.IsArchived)
            .Select(type => type.Id)
            .ToArrayAsync(ct);
        var criticalityIds = await db.CriticalityLevels
            .Where(level => level.IsActive)
            .Select(level => level.Id)
            .ToArrayAsync(ct);
        if (typeIds.Length == 0 || criticalityIds.Length == 0)
            return;

        var existingPairs = await db.SlaValues
            .Where(value => typeIds.Contains(value.TicketTypeId)
                && criticalityIds.Contains(value.CriticalityLevelId))
            .Select(value => new { value.TicketTypeId, value.CriticalityLevelId })
            .ToArrayAsync(ct);
        var existing = existingPairs
            .Select(pair => (pair.TicketTypeId, pair.CriticalityLevelId))
            .ToHashSet();
        db.SlaValues.AddRange(
            from typeId in typeIds
            from criticalityId in criticalityIds
            where !existing.Contains((typeId, criticalityId))
            select new SlaValue
            {
                TicketTypeId = typeId,
                CriticalityLevelId = criticalityId,
                ReactionTimeMinutes = 60,
                ResolutionTimeMinutes = 240
            });
    }

    private static string FormatMinute(int minute) => $"{minute / 60:00}:{minute % 60:00}";

    private static SlaWorkingInterval[] ParsePeriods(WorkPeriodDto[] periods)
    {
        static int Minute(string value)
        {
            if (!TimeOnly.TryParseExact(value, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
                throw new ArgumentException("Укажите начало и конец каждого интервала в формате ЧЧ:ММ.");
            return time.Hour * 60 + time.Minute;
        }
        var result = periods.Select(p => new SlaWorkingInterval(Minute(p.Start), Minute(p.End)))
            .OrderBy(p => p.StartMinute).ToArray();
        var last = 0;
        foreach (var period in result)
        {
            if (period.StartMinute >= period.EndMinute || period.StartMinute < last)
                throw new ArgumentException("Интервалы в пределах дня должны иметь положительную длину и не пересекаться.");
            last = period.EndMinute;
        }
        return result;
    }

    private async Task ApplyWorkingScheduleAsync(
        string workingHoursText,
        IReadOnlyList<string> workingDays,
        IReadOnlyList<string> holidays,
        WorkCalendarDto? calendar,
        CancellationToken ct)
    {
        var pieces = workingHoursText.Split('-', StringSplitOptions.TrimEntries);
        if (pieces.Length != 2
            || !TimeOnly.TryParseExact(pieces[0], "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start)
            || !TimeOnly.TryParseExact(pieces[1], "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end)
            || start >= end)
            throw new ArgumentException("Рабочее время задайте в формате ЧЧ:ММ-ЧЧ:ММ, например 09:00-18:00.");

        var dayNumbers = workingDays
            .Select(day => Array.IndexOf(DayNames, day))
            .ToArray();
        if (dayNumbers.Length == 0 || dayNumbers.Any(day => day < 0) || dayNumbers.Distinct().Count() != dayNumbers.Length)
            throw new ArgumentException("Выберите хотя бы один корректный рабочий день.");

        var parsedHolidays = holidays
            .Select(holiday => DateOnly.TryParseExact(
                holiday,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var date)
                    ? date
                    : throw new ArgumentException($"Некорректная дата праздника «{holiday}»."))
            .Distinct()
            .ToHashSet();
        var tenantId = db.CurrentTenantId;
        var schedule = await db.WorkingSchedules
            .Where(item => item.TenantId == tenantId && item.ScheduleType == "work_hours")
            .OrderBy(item => item.Id)
            .FirstOrDefaultAsync(ct);
        if (schedule is null)
        {
            schedule = new WorkingSchedule
            {
                TenantId = tenantId,
                Name = "Рабочий график тенанта",
                ScheduleType = "work_hours",
                TimeZoneId = "Europe/Moscow",
                IsActive = true
            };
            db.WorkingSchedules.Add(schedule);
            await db.SaveChangesAsync(ct);
        }
        else
        {
            schedule.Version = checked(schedule.Version + 1);
        }
        if (calendar != null)
        {
            if (string.IsNullOrWhiteSpace(calendar.TimeZone) || !TimeZoneInfo.TryFindSystemTimeZoneById(calendar.TimeZone, out _))
                throw new ArgumentException("Укажите корректный часовой пояс.");
            if (calendar.Week is null || calendar.Exceptions is null || calendar.Week.Keys.Any(day => !DayNames.Contains(day))
                || !calendar.Week.Values.Any(intervals => intervals.Length > 0))
                throw new ArgumentException("Укажите рабочие интервалы хотя бы для одного дня недели.");
            if (calendar.Exceptions.Select(e => e.Date).Distinct().Count() != calendar.Exceptions.Length)
                throw new ArgumentException("Дата исключения указана дважды.");
            schedule.TimeZoneId = calendar.TimeZone;
            parsedHolidays = calendar.Exceptions.Select(e => e.Date).ToHashSet();
        }
        schedule.IsActive = true;
        var existingHours = await db.WorkingHours
            .Where(item => item.WorkingScheduleId == schedule.Id)
            .ToArrayAsync(ct);
        db.WorkingHours.RemoveRange(existingHours);
        var week = calendar?.Week ?? dayNumbers.ToDictionary(day => DayNames[day],
            _ => new[] { new WorkPeriodDto(pieces[0], pieces[1]) });
        foreach (var (day, periods) in week)
        foreach (var period in ParsePeriods(periods))
            db.WorkingHours.Add(new WorkingHour
            {
                WorkingScheduleId = schedule.Id, DayOfWeek = Array.IndexOf(DayNames, day),
                StartTime = TimeOnly.MinValue.AddMinutes(period.StartMinute),
                EndTime = TimeOnly.MinValue.AddMinutes(period.EndMinute)
            });

        var ownedHolidays = await db.CalendarExceptions
            .Where(item => item.TenantId == tenantId && item.Description == HolidayDescription)
            .ToArrayAsync(ct);
        db.CalendarExceptions.RemoveRange(ownedHolidays.Where(item => !parsedHolidays.Contains(item.ExceptionDate)));
        foreach (var date in parsedHolidays)
        {
            var existing = await db.CalendarExceptions.FirstOrDefaultAsync(
                item => item.TenantId == tenantId && item.ExceptionDate == date,
                ct);
            if (existing is not null && existing.Description != HolidayDescription)
                throw new ArgumentException($"Дата {date:yyyy-MM-dd} уже используется другим календарём.");
            if (existing is null)
            {
                existing = new CalendarException { TenantId = tenantId, ExceptionDate = date, Description = HolidayDescription };
                db.CalendarExceptions.Add(existing);
            }
            var periods = ParsePeriods(calendar?.Exceptions.Single(e => e.Date == date).Periods ?? []);
            existing.IsWorkDay = periods.Length > 0;
            existing.WorkingHoursJson = existing.IsWorkDay ? JsonSerializer.Serialize(periods, JsonSerializerOptions.Web) : null;
        }
    }

    private async Task<int> ResolveCriticalityIdAsync(TicketTypeSlaValueItem item, CancellationToken ct)
    {
        if (item.CriticalityLevelId > 0)
        {
            await EnsureCriticalityExistsAsync(item.CriticalityLevelId, ct);
            return item.CriticalityLevelId;
        }

        if (string.IsNullOrWhiteSpace(item.CriticalityName))
            throw new ArgumentException("Для настройки SLA необходимо указать уровень критичности.");

        var name = item.CriticalityName.Trim().ToLowerInvariant();
        var id = await db.CriticalityLevels
            .Where(level => level.Name.ToLower() == name)
            .Select(level => (int?)level.Id)
            .FirstOrDefaultAsync(ct);
        return id ?? throw new KeyNotFoundException($"Уровень критичности «{item.CriticalityName}» не найден.");
    }

    private async Task<IReadOnlyList<CriticalityLevelDto>> LoadCriticalitiesAsync(CancellationToken ct)
    {
        var levels = await db.CriticalityLevels
            .AsNoTracking()
            .OrderBy(level => level.SortOrder)
            .ThenBy(level => level.Id)
            .ToArrayAsync(ct);

        var usage = await db.Tickets
            .Where(ticket => ticket.CriticalityLevelId != null)
            .GroupBy(ticket => ticket.CriticalityLevelId!.Value)
            .Select(group => new { CriticalityLevelId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(item => item.CriticalityLevelId, item => item.Count, ct);

        return levels.Select(level => new CriticalityLevelDto
        {
            Id = level.Id,
            Code = level.Code,
            Name = level.Name,
            SortOrder = level.SortOrder,
            IsActive = level.IsActive,
            AssignedTicketCount = usage.GetValueOrDefault(level.Id)
        }).ToArray();
    }

    private void ValidateCriticalities(IReadOnlyList<CriticalitySettingsItem> items)
    {
        var active = items.Count(item => item.IsActive);
        if (active < MinCriticalityLevels || active > MaxCriticalityLevels)
            throw new ArgumentException(
                $"Активных уровней критичности должно быть от {MinCriticalityLevels} до {MaxCriticalityLevels}.");

        var names = items.Select(item => item.Name.Trim()).ToArray();
        if (names.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Название уровня критичности не может быть пустым.");
        if (names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Length)
            throw new ArgumentException("Названия уровней критичности должны быть уникальными.");
    }

    private static void ValidatePasswordPolicy(UpdatePasswordPolicyRequest request)
    {
        if (request.MinLength < 8)
            throw new ArgumentException("Минимальная длина пароля не может быть меньше 8.");
        if (request.MaxFailedAttempts is < 0 or > 100)
            throw new ArgumentException("Лимит неудачных попыток должен быть от 0 до 100.");
        if (request.LockoutMinutes < 1)
            throw new ArgumentException("Время блокировки должно быть положительным.");
        if (request.ExpirationDays is <= 0)
            throw new ArgumentException("Срок действия пароля должен быть положительным.");
    }

    private static void CopyPasswordPolicy(UpdatePasswordPolicyRequest source, PasswordPolicy target)
    {
        target.MinLength = source.MinLength;
        target.RequireDigit = source.RequireDigit;
        target.RequireUppercase = source.RequireUppercase;
        target.RequireLowercase = source.RequireLowercase;
        target.RequireSpecial = source.RequireSpecial;
        target.ExpirationDays = source.ExpirationDays;
        target.MaxFailedAttempts = source.MaxFailedAttempts;
        target.LockoutMinutes = source.LockoutMinutes;
    }

    private static PasswordPolicyDto ToPasswordPolicyDto(PasswordPolicy? policy) => new()
    {
        MinLength = policy?.MinLength ?? 8,
        RequireDigit = policy?.RequireDigit ?? true,
        RequireUppercase = policy?.RequireUppercase ?? false,
        RequireLowercase = policy?.RequireLowercase ?? true,
        RequireSpecial = policy?.RequireSpecial ?? false,
        ExpirationDays = policy?.ExpirationDays,
        MaxFailedAttempts = policy?.MaxFailedAttempts ?? 5,
        LockoutMinutes = policy?.LockoutMinutes ?? 15,
        UpdatedAt = policy?.UpdatedAt ?? DateTimeOffset.UtcNow
    };

    private static SlaValueDto ToSlaValueDto(SlaValue value) => new()
    {
        TicketTypeId = value.TicketTypeId,
        CriticalityLevelId = value.CriticalityLevelId,
        ReactionTimeMinutes = value.ReactionTimeMinutes,
        ResolutionTimeMinutes = value.ResolutionTimeMinutes,
        IsDisabled = value.IsDisabled,
        UpdatedAt = value.UpdatedAt
    };

    private async Task<Tenant> GetTenantAsync(CancellationToken ct) =>
        await db.Tenants.FirstOrDefaultAsync(tenant => tenant.Id == db.CurrentTenantId, ct)
        ?? throw new KeyNotFoundException("Текущий тенант не найден.");

    private async Task<int[]> GetActiveTicketTypeIdsAsync(CancellationToken ct) =>
        await db.TicketTypes.Where(type => !type.IsArchived).Select(type => type.Id).ToArrayAsync(ct);

    private async Task EnsureTicketTypeExistsAsync(int ticketTypeId, CancellationToken ct)
    {
        var exists = await db.TicketTypes.AnyAsync(type => type.Id == ticketTypeId && !type.IsArchived, ct);
        if (!exists)
            throw new KeyNotFoundException("Тип заявки не найден.");
    }

    private async Task EnsureCriticalityExistsAsync(int criticalityLevelId, CancellationToken ct)
    {
        var exists = await db.CriticalityLevels.AnyAsync(level => level.Id == criticalityLevelId, ct);
        if (!exists)
            throw new KeyNotFoundException("Уровень критичности не найден.");
    }

    private async Task EnsureCriticalityNameUniqueAsync(string name, int? excludedId, CancellationToken ct)
    {
        var normalized = name.Trim().ToLowerInvariant();
        var exists = await db.CriticalityLevels.AnyAsync(
            level => level.Name.ToLower() == normalized && (excludedId == null || level.Id != excludedId),
            ct);
        if (exists)
            throw new InvalidOperationException($"Уровень критичности «{name.Trim()}» уже существует.");
    }

    private async Task EnsureCriticalityCodeUniqueAsync(string code, int? excludedId, CancellationToken ct)
    {
        var exists = await db.CriticalityLevels.AnyAsync(
            level => level.Code == code && (excludedId == null || level.Id != excludedId),
            ct);
        if (exists)
            throw new InvalidOperationException($"Код уровня критичности «{code}» уже используется.");
    }

    private async Task EnsureTicketTypeNameUniqueAsync(string name, int? excludedId, CancellationToken ct)
    {
        var normalized = name.Trim().ToLowerInvariant();
        var exists = await db.TicketTypes.AnyAsync(
            type => !type.IsArchived
                && type.Name.ToLower() == normalized
                && (excludedId == null || type.Id != excludedId),
            ct);
        if (exists)
            throw new InvalidOperationException($"Тип заявки «{name.Trim()}» уже существует.");
    }

    private async Task EnsureTicketTypeCodeUniqueAsync(string code, int? excludedId, CancellationToken ct)
    {
        if (code == "repair" && excludedId is null)
            throw new InvalidOperationException("Код типа заявки «repair» зарезервирован.");
        var exists = await db.TicketTypes.AnyAsync(
            type => type.Code == code && (excludedId == null || type.Id != excludedId),
            ct);
        if (exists)
            throw new InvalidOperationException($"Код типа заявки «{code}» уже используется.");
    }

    private static string NormalizeCode(string value, string prefix)
    {
        var trimmed = value.Trim().ToLowerInvariant();
        var chars = trimmed
            .Select(character => char.IsLetterOrDigit(character) ? character : '_')
            .ToArray();
        var code = new string(chars).Trim('_');
        if (code.Length < 3)
            code = $"{prefix}_{Guid.NewGuid():N}"[..(prefix.Length + 9)];
        return code.Length <= 64 ? code : code[..64];
    }
}
