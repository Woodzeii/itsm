using System.Security.Cryptography;
using System.Text.Json;
using itsm.Application.Common.Interfaces;
using itsm.Application.Common.Models;
using itsm.Domain.Constants;
using itsm.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace itsm.Infrastructure.Persistence.Services;

public interface ITenantService
{
    Task<List<TenantDto>> GetAllAsync(CancellationToken ct = default);
    Task<TenantDto?> GetByIdAsync(int tenantId, CancellationToken ct = default);
    Task<TenantDto?> GetByCodeAsync(string code, CancellationToken ct = default);
    Task<TenantSettingsDto?> GetSettingsAsync(int tenantId, CancellationToken ct = default);
    Task<TenantUserQuotaDto?> GetUserQuotaAsync(int tenantId, CancellationToken ct = default);
    Task<TenantDto> CreateAsync(CreateTenantRequest request, CancellationToken ct = default);
    Task<TenantDto?> UpdateAsync(int tenantId, UpdateTenantRequest request, CancellationToken ct = default);
    Task<ResetTenantOwnerPasswordResponse?> ResetOwnerPasswordAsync(int tenantId, CancellationToken ct = default);
    Task<bool> ResetOwnerMfaAsync(int tenantId, CancellationToken ct = default);
    Task<TenantSettingsDto?> UpdateSettingsAsync(int tenantId, UpdateTenantSettingsRequest request, CancellationToken ct = default);
    Task<TenantDto?> UpdateStatusAsync(int tenantId, bool isActive, CancellationToken ct = default);
    Task<TenantDto?> BlockAsync(int tenantId, BlockTenantRequest request, CancellationToken ct = default);
    Task<TenantDto?> UnblockAsync(int tenantId, CancellationToken ct = default);
    Task<bool> DeleteAsync(int tenantId, CancellationToken ct = default);
    Task EnforceExpiredUserLimitsAsync(CancellationToken ct = default);
}

public class TenantService : ITenantService
{
    private static readonly TimeSpan UserLimitGracePeriod = TimeSpan.FromDays(7);
    private static readonly string[] ClosedTicketStatusCodes = ["closed", "resolved"];
    private const string AdminRoleCode = "admin";
    private const string TenantOwnerRoleCode = "tenant_owner";
    private const string TenantAdminRoleCode = "tenant_admin";
    private readonly ItsmDbContext _db;
    private readonly IPasswordHasher _passwordHasher;

    public TenantService(ItsmDbContext db, IPasswordHasher passwordHasher)
    {
        _db = db;
        _passwordHasher = passwordHasher;
    }

    public async Task<List<TenantDto>> GetAllAsync(CancellationToken ct = default)
    {
        var tenants = await _db.Tenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .OrderBy(t => t.CreatedAt)
            .ToListAsync(ct);

        return await ToDtosWithUsageAsync(tenants, ct);
    }

    public async Task<TenantDto?> GetByIdAsync(int tenantId, CancellationToken ct = default)
    {
        var tenant = await _db.Tenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == tenantId, ct);
        if (tenant is null)
            return null;

        return (await ToDtosWithUsageAsync(new[] { tenant }, ct)).Single();
    }

    public async Task<TenantDto?> GetByCodeAsync(string code, CancellationToken ct = default)
    {
        var tenant = await _db.Tenants
            .FirstOrDefaultAsync(t => t.Code == code, ct);
        return tenant is null ? null : ToDto(tenant);
    }

    public async Task<TenantSettingsDto?> GetSettingsAsync(int tenantId, CancellationToken ct = default)
    {
        var tenant = await _db.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, ct);

        return tenant is null ? null : new TenantSettingsDto
        {
            TenantId = tenant.Id,
            AllowAdminsCreateAdmins = tenant.AllowAdminsCreateAdmins,
            TwoFactorMode = tenant.TwoFactorMode,
            TwoFactorGraceDays = tenant.TwoFactorGraceDays
        };
    }

    public async Task<TenantUserQuotaDto?> GetUserQuotaAsync(int tenantId, CancellationToken ct = default)
    {
        var tenant = await _db.Tenants.IgnoreQueryFilters()
            .FirstOrDefaultAsync(item => item.Id == tenantId, ct);
        if (tenant is null)
            return null;

        var activeUsers = await GetActiveUsersAsync(tenantId, ct);
        SynchronizeUserLimitGrace(tenant, activeUsers.Count, DateTimeOffset.UtcNow);
        await _db.SaveChangesAsync(ct);

        var overLimit = Math.Max(0, activeUsers.Count - tenant.MaxUsers);
        var eligibleCount = activeUsers.Count(user => !IsProtectedFromQuotaDeactivation(user));
        return new TenantUserQuotaDto(
            tenant.Id,
            tenant.Name,
            activeUsers.Count,
            tenant.MaxUsers,
            overLimit,
            eligibleCount,
            tenant.UserLimitGraceEndsAt);
    }

    public async Task<TenantDto> CreateAsync(CreateTenantRequest request, CancellationToken ct = default)
    {
        var name = request.Name.Trim();
        var adminLogin = request.FirstAdminLogin.Trim();
        var adminEmail = request.FirstAdminEmail.Trim();
        var adminFullName = request.FirstAdminFullName.Trim();

        if (string.IsNullOrEmpty(name))
            throw new InvalidOperationException("Название тенанта обязательно");

        if (string.IsNullOrEmpty(adminLogin))
            throw new InvalidOperationException("Логин администратора обязателен");

        var code = GenerateCode(name);
        if (string.IsNullOrEmpty(code))
            throw new InvalidOperationException("Не удалось сформировать код тенанта из названия");

        if (await _db.Tenants.IgnoreQueryFilters().AnyAsync(t => t.Code == code, ct))
            throw new InvalidOperationException($"Тенант с кодом '{code}' уже существует");

        if (await _db.Users.IgnoreQueryFilters().AnyAsync(
                user => user.Username.ToLower() == adminLogin.ToLower()
                        || user.Email.ToLower() == request.FirstAdminEmail.Trim().ToLower(),
                ct))
            throw new InvalidOperationException("Логин или email первого администратора уже используется");

        var tenantOwnerRoleId = await _db.SystemRoles
            .Where(role => role.Code == TenantOwnerRoleCode)
            .Select(role => (int?)role.Id)
            .FirstOrDefaultAsync(ct);
        if (!tenantOwnerRoleId.HasValue)
            throw new InvalidOperationException("Системная роль tenant_owner не найдена");

        var tenant = new Tenant
        {
            Code = code,
            Name = name,
            IsActive = true,
            MaxUsers = request.MaxUsers ?? 100,
            MaxAssets = request.MaxAssets ?? 1000,
            MaxTickets = request.MaxTickets ?? 10000,
            IsBlocked = false,
            AllowAdminsCreateAdmins = true,
            CurrentUserCount = 1,
            CreatedAt = DateTimeOffset.UtcNow
        };

        var firstAdmin = new User
        {
            Username = adminLogin,
            Email = adminEmail,
            FullName = adminFullName,
            IsActive = true,
            Status = UserStatuses.Verified,
            PasswordHash = _passwordHasher.Hash(request.FirstAdminPassword),
            PasswordChangedAt = DateTimeOffset.UtcNow,
            CreatedAt = DateTimeOffset.UtcNow
        };
        firstAdmin.RoleMappings.Add(new UserRoleMapping { RoleId = tenantOwnerRoleId.Value });
        tenant.Users.Add(firstAdmin);

        await using var transaction = _db.Database.IsRelational()
            ? await _db.Database.BeginTransactionAsync(ct)
            : null;

        _db.Tenants.Add(tenant);
        await _db.SaveChangesAsync(ct);
        await SystemDictionarySeeder.SeedTenantAsync(_db, tenant.Id, ct);

        var ticketTypes = new[]
        {
            new TicketType
            {
                TenantId = tenant.Id,
                Code = "incident",
                Name = "Инцидент",
                IsPortalAvailable = true
            },
            new TicketType
            {
                TenantId = tenant.Id,
                Code = "service_request",
                Name = "Запрос на обслуживание",
                IsPortalAvailable = true
            },
            new TicketType
            {
                TenantId = tenant.Id,
                Code = "change",
                Name = "Изменение",
                IsPortalAvailable = true
            },
            new TicketType
            {
                TenantId = tenant.Id,
                Code = "access",
                Name = "Запрос на доступ",
                IsPortalAvailable = true
            },
            new TicketType
            {
                TenantId = tenant.Id,
                Code = "repair",
                Name = "Тикет на ремонт",
                IsBuiltIn = true,
                IsPortalAvailable = false
            }
        };
        var criticalityLevels = new[]
        {
            new CriticalityLevel { TenantId = tenant.Id, Code = "low", Name = "Низкий", SortOrder = 1 },
            new CriticalityLevel { TenantId = tenant.Id, Code = "medium", Name = "Средний", SortOrder = 2 },
            new CriticalityLevel { TenantId = tenant.Id, Code = "high", Name = "Высокий", SortOrder = 3 }
        };
        var defaultSlaPolicy = await _db.SlaPolicies.FirstOrDefaultAsync(
            policy => policy.ScheduleType == "24x7"
                && policy.ReactionTimeMinutes == 60
                && policy.ResolutionTimeMinutes == 240,
            ct);
        if (defaultSlaPolicy is null)
        {
            defaultSlaPolicy = new SlaPolicy
            {
                Name = "Стандартный SLA (1 час / 4 часа)",
                ScheduleType = "24x7",
                ReactionTimeMinutes = 60,
                ResolutionTimeMinutes = 240
            };
            _db.SlaPolicies.Add(defaultSlaPolicy);
        }
        _db.TicketTypes.AddRange(ticketTypes);
        _db.CriticalityLevels.AddRange(criticalityLevels);
        var ticketStatuses = new[]
        {
            new TicketStatus { TenantId = tenant.Id, Code = "new", Name = "Открыта", SortOrder = 1 },
            new TicketStatus { TenantId = tenant.Id, Code = "pending", Name = "Ожидает выполнения", SortOrder = 2 },
            new TicketStatus { TenantId = tenant.Id, Code = "in_progress", Name = "В работе", SortOrder = 3 },
            new TicketStatus { TenantId = tenant.Id, Code = "review", Name = "Проверка", IsSlaPausing = true, SortOrder = 4 },
            new TicketStatus { TenantId = tenant.Id, Code = "closed", Name = "Закрыта", SortOrder = 5 }
        };
        _db.TicketStatuses.AddRange(ticketStatuses);
        await _db.SaveChangesAsync(ct);

        _db.TicketStatusTransitions.AddRange(
            Enumerable.Range(0, ticketStatuses.Length - 1)
                .Select(index => new TicketStatusTransition
                {
                    FromStatusId = ticketStatuses[index].Id,
                    ToStatusId = ticketStatuses[index + 1].Id
                }));
        _db.SlaValues.AddRange(
            from type in ticketTypes
            from criticality in criticalityLevels
            select new SlaValue
            {
                TicketTypeId = type.Id,
                CriticalityLevelId = criticality.Id,
                SlaPolicyId = defaultSlaPolicy.Id,
                ReactionTimeMinutes = 60,
                ResolutionTimeMinutes = 240
            });
        await _db.SaveChangesAsync(ct);

        if (transaction is not null)
            await transaction.CommitAsync(ct);

        return (await GetByIdAsync(tenant.Id, ct))!;
    }

    public async Task<TenantDto?> UpdateAsync(int tenantId, UpdateTenantRequest request, CancellationToken ct = default)
    {
        var tenant = await _db.Tenants.FindAsync(new object[] { tenantId }, cancellationToken: ct);
        if (tenant is null)
            return null;

        var userLimitChanged = request.MaxUsers is > 0 && request.MaxUsers.Value != tenant.MaxUsers;
        if (request.MaxUsers.HasValue && request.MaxUsers.Value > 0)
            tenant.MaxUsers = request.MaxUsers.Value;

        if (request.MaxAssets.HasValue && request.MaxAssets.Value > 0)
            tenant.MaxAssets = request.MaxAssets.Value;

        if (request.MaxTickets.HasValue && request.MaxTickets.Value > 0)
            tenant.MaxTickets = request.MaxTickets.Value;

        var activeUserCount = await _db.Users.IgnoreQueryFilters()
            .CountAsync(user => user.TenantId == tenantId && user.IsActive, ct);
        var now = DateTimeOffset.UtcNow;
        if (activeUserCount <= tenant.MaxUsers)
            tenant.UserLimitGraceEndsAt = null;
        else if (userLimitChanged || tenant.UserLimitGraceEndsAt is null)
            tenant.UserLimitGraceEndsAt = now.Add(UserLimitGracePeriod);

        await _db.SaveChangesAsync(ct);
        return (await GetByIdAsync(tenant.Id, ct))!;
    }

    public async Task<ResetTenantOwnerPasswordResponse?> ResetOwnerPasswordAsync(
        int tenantId,
        CancellationToken ct = default)
    {
        var owner = await FindTenantOwnerAsync(tenantId, ct);
        if (owner is null)
            return null;

        var policy = await _db.ReadPasswordPolicyAsync(tenantId, ct);
        var temporaryPassword = GenerateTemporaryPassword(policy.MinLength);
        owner.FailedLoginAttempts = 0;
        owner.LockedUntil = null;
        owner.PasswordHash = _passwordHasher.Hash(temporaryPassword);
        owner.PasswordChangedAt = DateTimeOffset.UtcNow;
        owner.MustChangePassword = true;
        await _db.SaveChangesAsync(ct);

        return new ResetTenantOwnerPasswordResponse(tenantId, owner.Id, temporaryPassword);
    }

    public async Task<bool> ResetOwnerMfaAsync(int tenantId, CancellationToken ct = default)
    {
        var owner = await FindTenantOwnerAsync(tenantId, ct);
        if (owner is null)
            return false;

        owner.TwoFaSecret = null;
        owner.IsTwoFactorEnabled = false;
        owner.TwoFactorEnabledAt = null;
        owner.TwoFactorGraceEndsAt = null;
        owner.RecoveryCodesJson = null;
        owner.MustConfigureTwoFactor = true;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<TenantSettingsDto?> UpdateSettingsAsync(int tenantId, UpdateTenantSettingsRequest request, CancellationToken ct = default)
    {
        var tenant = await _db.Tenants.FindAsync(new object[] { tenantId }, cancellationToken: ct);
        if (tenant is null)
            return null;

        if (request.AllowAdminsCreateAdmins.HasValue)
            tenant.AllowAdminsCreateAdmins = request.AllowAdminsCreateAdmins.Value;
        if (!string.IsNullOrWhiteSpace(request.TwoFactorMode))
        {
            var mode = request.TwoFactorMode.Trim().ToLowerInvariant();
            if (mode is not ("all" or "admins" or "optional"))
                throw new InvalidOperationException("Недопустимый режим двухфакторной аутентификации");
            tenant.TwoFactorMode = mode;
        }
        if (request.TwoFactorGraceDays.HasValue)
        {
            if (request.TwoFactorGraceDays.Value is not (0 or 3 or 7))
                throw new InvalidOperationException("Льготный период может быть равен 0, 3 или 7 дням");
            tenant.TwoFactorGraceDays = request.TwoFactorGraceDays.Value;
        }

        await _db.SaveChangesAsync(ct);
        return new TenantSettingsDto
        {
            TenantId = tenant.Id,
            AllowAdminsCreateAdmins = tenant.AllowAdminsCreateAdmins,
            TwoFactorMode = tenant.TwoFactorMode,
            TwoFactorGraceDays = tenant.TwoFactorGraceDays
        };
    }

    public async Task<TenantDto?> UpdateStatusAsync(int tenantId, bool isActive, CancellationToken ct = default)
    {
        var tenant = await _db.Tenants.FindAsync(new object[] { tenantId }, cancellationToken: ct);
        if (tenant is null)
            return null;

        tenant.IsActive = isActive;
        await _db.SaveChangesAsync(ct);

        return (await GetByIdAsync(tenant.Id, ct))!;
    }

    public async Task<TenantDto?> BlockAsync(int tenantId, BlockTenantRequest request, CancellationToken ct = default)
    {
        var tenant = await _db.Tenants.FindAsync(new object[] { tenantId }, cancellationToken: ct);
        if (tenant is null)
            return null;

        tenant.IsBlocked = true;
        tenant.BlockReason = request.Reason;
        tenant.BlockedAt = DateTimeOffset.UtcNow;
        tenant.BlockedUntil = request.BlockedUntil;

        await _db.SaveChangesAsync(ct);
        return (await GetByIdAsync(tenant.Id, ct))!;
    }

    public async Task<TenantDto?> UnblockAsync(int tenantId, CancellationToken ct = default)
    {
        var tenant = await _db.Tenants.FindAsync(new object[] { tenantId }, cancellationToken: ct);
        if (tenant is null)
            return null;

        tenant.IsBlocked = false;
        tenant.BlockReason = null;
        tenant.BlockedAt = null;
        tenant.BlockedUntil = null;

        await _db.SaveChangesAsync(ct);
        return (await GetByIdAsync(tenant.Id, ct))!;
    }

    public async Task<bool> DeleteAsync(int tenantId, CancellationToken ct = default)
    {
        var tenant = await _db.Tenants.FindAsync(new object[] { tenantId }, cancellationToken: ct);
        if (tenant is null)
            return false;

        if (await _db.Users.IgnoreQueryFilters().AnyAsync(u => u.TenantId == tenantId, ct))
            throw new InvalidOperationException("Нельзя удалить тенант с пользователями. Сначала удалите всех пользователей.");

        _db.Tenants.Remove(tenant);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task EnforceExpiredUserLimitsAsync(CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var tenants = await _db.Tenants.IgnoreQueryFilters()
            .Where(tenant => tenant.UserLimitGraceEndsAt != null && tenant.UserLimitGraceEndsAt <= now)
            .ToListAsync(ct);

        foreach (var tenant in tenants)
        {
            var activeUsers = await GetActiveUsersAsync(tenant.Id, ct);
            if (activeUsers.Count <= tenant.MaxUsers)
            {
                tenant.UserLimitGraceEndsAt = null;
                continue;
            }

            var usersToDeactivate = activeUsers
                .Where(user => !IsProtectedFromQuotaDeactivation(user))
                .ToList();
            Shuffle(usersToDeactivate);

            var excessCount = activeUsers.Count - tenant.MaxUsers;
            foreach (var user in usersToDeactivate.Take(excessCount))
            {
                user.IsActive = false;
                _db.AuditLogs.Add(new AuditLog
                {
                    EntityType = "User",
                    EntityId = user.Id,
                    Action = "user_auto_deactivated_quota",
                    OldValues = JsonSerializer.Serialize(new { IsActive = true }),
                    NewValues = JsonSerializer.Serialize(new
                    {
                        IsActive = false,
                        TenantId = tenant.Id,
                        Reason = "User limit exceeded after grace period"
                    }),
                    CreatedAt = now
                });
            }

            var remainingActiveUsers = activeUsers.Count - Math.Min(excessCount, usersToDeactivate.Count);
            tenant.CurrentUserCount = remainingActiveUsers;
            if (remainingActiveUsers <= tenant.MaxUsers)
                tenant.UserLimitGraceEndsAt = null;
        }

        await _db.SaveChangesAsync(ct);
    }

    private static TenantDto ToDto(Tenant tenant) => new()
    {
        Id = tenant.Id,
        Code = tenant.Code,
        Name = tenant.Name,
        IsActive = tenant.IsActive,
        CreatedAt = tenant.CreatedAt,
        MaxUsers = tenant.MaxUsers,
        MaxAssets = tenant.MaxAssets,
        MaxTickets = tenant.MaxTickets,
        IsBlocked = tenant.IsBlocked,
        BlockReason = tenant.BlockReason,
        BlockedAt = tenant.BlockedAt,
        BlockedUntil = tenant.BlockedUntil,
        CurrentUserCount = tenant.CurrentUserCount,
        CurrentAssetCount = tenant.CurrentAssetCount,
        CurrentTicketCount = tenant.CurrentTicketCount
    };

    private async Task<List<TenantDto>> ToDtosWithUsageAsync(
        IReadOnlyCollection<Tenant> tenants,
        CancellationToken ct)
    {
        var tenantIds = tenants.Select(tenant => tenant.Id).ToArray();
        if (tenantIds.Length == 0)
            return new List<TenantDto>();

        var now = DateTimeOffset.UtcNow;
        var ticketsCreatedLast7DaysSince = now.AddDays(-7);
        var ticketsCreatedLast30DaysSince = now.AddDays(-30);

        var userCounts = await _db.Users
            .IgnoreQueryFilters()
            .Where(user => user.TenantId.HasValue && tenantIds.Contains(user.TenantId.Value) && user.IsActive)
            .GroupBy(user => user.TenantId!.Value)
            .Select(group => new { TenantId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(group => group.TenantId, group => group.Count, ct);

        var assetCounts = await _db.Assets
            .IgnoreQueryFilters()
            .Where(asset => tenantIds.Contains(asset.TenantId))
            .GroupBy(asset => asset.TenantId)
            .Select(group => new { TenantId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(group => group.TenantId, group => group.Count, ct);

        var ticketCounts = await _db.Tickets
            .IgnoreQueryFilters()
            .Where(ticket => tenantIds.Contains(ticket.TenantId))
            .GroupBy(ticket => ticket.TenantId)
            .Select(group => new { TenantId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(group => group.TenantId, group => group.Count, ct);

        var userSecurity = await _db.Users
            .IgnoreQueryFilters()
            .Where(user => user.TenantId.HasValue && tenantIds.Contains(user.TenantId.Value))
            .GroupBy(user => user.TenantId!.Value)
            .Select(group => new
            {
                TenantId = group.Key,
                InactiveUserCount = group.Count(user => !user.IsActive),
                BlockedUserCount = group.Count(user => user.Status == UserStatuses.Blocked),
                LockedActiveUserCount = group.Count(user => user.IsActive && user.LockedUntil > now),
                ActiveUsersWithMfa = group.Count(user => user.IsActive && user.IsTwoFactorEnabled),
                LastUserCreatedAt = group.Max(user => (DateTimeOffset?)user.CreatedAt)
            })
            .ToDictionaryAsync(group => group.TenantId, ct);

        var assetActivity = await _db.Assets
            .IgnoreQueryFilters()
            .Where(asset => tenantIds.Contains(asset.TenantId))
            .GroupBy(asset => asset.TenantId)
            .Select(group => new
            {
                TenantId = group.Key,
                LastAssetCreatedAt = group.Max(asset => (DateTimeOffset?)asset.CreatedAt)
            })
            .ToDictionaryAsync(group => group.TenantId, ct);

        var ticketStatusCounts = await _db.Tickets
            .IgnoreQueryFilters()
            .Where(ticket => tenantIds.Contains(ticket.TenantId))
            .GroupBy(ticket => new
            {
                ticket.TenantId,
                ticket.Status.Code,
                ticket.Status.Name,
                ticket.Status.SortOrder
            })
            .Select(group => new
            {
                group.Key.TenantId,
                group.Key.Code,
                group.Key.Name,
                group.Key.SortOrder,
                Count = group.Count()
            })
            .OrderBy(item => item.SortOrder)
            .ThenBy(item => item.Name)
            .ToListAsync(ct);

        var ticketActivity = await _db.Tickets
            .IgnoreQueryFilters()
            .Where(ticket => tenantIds.Contains(ticket.TenantId))
            .GroupBy(ticket => ticket.TenantId)
            .Select(group => new
            {
                TenantId = group.Key,
                LastTicketUpdatedAt = group.Max(ticket => (DateTimeOffset?)ticket.UpdatedAt),
                TicketsCreatedLast7Days = group.Count(ticket =>
                    ticket.CreatedAt >= ticketsCreatedLast7DaysSince && ticket.CreatedAt <= now),
                TicketsCreatedLast30Days = group.Count(ticket =>
                    ticket.CreatedAt >= ticketsCreatedLast30DaysSince && ticket.CreatedAt <= now)
            })
            .ToDictionaryAsync(group => group.TenantId, ct);

        var overdueTicketCounts = await _db.Tickets
            .IgnoreQueryFilters()
            .Where(ticket => tenantIds.Contains(ticket.TenantId)
                && !ClosedTicketStatusCodes.Contains(ticket.Status.Code!)
                && (ticket.SlaReactionBreachedAt != null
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
                            || (ticket.ActualResolutionTime == null && ticket.SlaResolutionDeadline <= ticket.SlaPausedAt)))))
            .GroupBy(ticket => ticket.TenantId)
            .Select(group => new { TenantId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(group => group.TenantId, group => group.Count, ct);

        var administrators = await _db.Users
            .IgnoreQueryFilters()
            .Where(user => user.TenantId.HasValue
                && tenantIds.Contains(user.TenantId.Value)
                && user.RoleMappings.Any(mapping =>
                    mapping.Role.Code == AdminRoleCode
                    || mapping.Role.Code == TenantOwnerRoleCode))
            .OrderBy(user => user.RoleMappings.Any(mapping => mapping.Role.Code == TenantOwnerRoleCode) ? 0 : 1)
            .ThenBy(user => user.CreatedAt)
            .ThenBy(user => user.Id)
            .Select(user => new
            {
                TenantId = user.TenantId!.Value,
                Contact = new TenantAdminContactDto(
                    user.Id,
                    user.Username,
                    user.FullName,
                    user.Email,
                    user.RoleMappings
                        .Where(mapping => mapping.Role.Code == AdminRoleCode
                            || mapping.Role.Code == TenantOwnerRoleCode)
                        .OrderBy(mapping => mapping.Role.Code == TenantOwnerRoleCode ? 0 : 1)
                        .Select(mapping => mapping.Role.Code)
                        .FirstOrDefault() ?? TenantOwnerRoleCode,
                    user.IsActive,
                    !user.IsActive || user.Status == UserStatuses.Blocked,
                    user.IsTwoFactorEnabled)
            })
            .ToListAsync(ct);
        var firstAdministrators = administrators
            .GroupBy(item => item.TenantId)
            .ToDictionary(group => group.Key, group => group.First().Contact);

        return tenants.Select(tenant =>
        {
            var dto = ToDto(tenant);
            dto.CurrentUserCount = userCounts.GetValueOrDefault(tenant.Id);
            dto.CurrentAssetCount = assetCounts.GetValueOrDefault(tenant.Id);
            dto.CurrentTicketCount = ticketCounts.GetValueOrDefault(tenant.Id);
            var tenantTicketStatuses = ticketStatusCounts
                .Where(item => item.TenantId == tenant.Id)
                .ToArray();
            dto.TicketStatusCounts = tenantTicketStatuses
                .Select(item => new TenantTicketStatusCountDto(item.Code ?? string.Empty, item.Name, item.Count))
                .ToList();
            dto.OpenTicketCount = tenantTicketStatuses
                .Where(item => !ClosedTicketStatusCodes.Contains(item.Code ?? string.Empty))
                .Sum(item => item.Count);
            dto.ClosedTicketCount = tenantTicketStatuses
                .Where(item => ClosedTicketStatusCodes.Contains(item.Code ?? string.Empty))
                .Sum(item => item.Count);
            dto.OverdueSlaTicketCount = overdueTicketCounts.GetValueOrDefault(tenant.Id);
            var security = userSecurity.GetValueOrDefault(tenant.Id);
            dto.InactiveUserCount = security?.InactiveUserCount ?? 0;
            dto.BlockedUserCount = security?.BlockedUserCount ?? 0;
            dto.LockedActiveUserCount = security?.LockedActiveUserCount ?? 0;
            dto.ActiveUsersWithMfa = security?.ActiveUsersWithMfa ?? 0;
            var activity = ticketActivity.GetValueOrDefault(tenant.Id);
            dto.TicketsCreatedLast7Days = activity?.TicketsCreatedLast7Days ?? 0;
            dto.TicketsCreatedLast30Days = activity?.TicketsCreatedLast30Days ?? 0;
            var activityDates = new[]
            {
                activity?.LastTicketUpdatedAt,
                assetActivity.GetValueOrDefault(tenant.Id)?.LastAssetCreatedAt,
                security?.LastUserCreatedAt
            };
            dto.LastActivityAt = activityDates.Max();
            dto.FirstAdmin = firstAdministrators.GetValueOrDefault(tenant.Id);
            return dto;
        }).ToList();
    }

    private async Task<List<User>> GetActiveUsersAsync(int tenantId, CancellationToken ct)
    {
        return await _db.Users
            .IgnoreQueryFilters()
            .Where(user => user.TenantId == tenantId && user.IsActive)
            .Include(user => user.RoleMappings)
            .ThenInclude(mapping => mapping.Role)
            .ToListAsync(ct);
    }

    private Task<User?> FindTenantOwnerAsync(int tenantId, CancellationToken ct)
    {
        return _db.Users
            .IgnoreQueryFilters()
            .Where(user => user.TenantId == tenantId
                && user.RoleMappings.Any(mapping => mapping.Role.Code == TenantOwnerRoleCode))
            .OrderBy(user => user.CreatedAt)
            .ThenBy(user => user.Id)
            .FirstOrDefaultAsync(ct);
    }

    private static string GenerateTemporaryPassword(int minLength)
    {
        const string upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
        const string lower = "abcdefghijkmnopqrstuvwxyz";
        const string digits = "23456789";
        const string symbols = "!@$%*-_";
        const string all = upper + lower + digits + symbols;
        var password = new[]
        {
            upper[RandomNumberGenerator.GetInt32(upper.Length)],
            lower[RandomNumberGenerator.GetInt32(lower.Length)],
            digits[RandomNumberGenerator.GetInt32(digits.Length)],
            symbols[RandomNumberGenerator.GetInt32(symbols.Length)]
        };
        var result = new char[Math.Max(24, minLength)];
        Array.Copy(password, result, password.Length);
        for (var index = password.Length; index < result.Length; index++)
            result[index] = all[RandomNumberGenerator.GetInt32(all.Length)];
        for (var index = result.Length - 1; index > 0; index--)
        {
            var swapIndex = RandomNumberGenerator.GetInt32(index + 1);
            (result[index], result[swapIndex]) = (result[swapIndex], result[index]);
        }
        return new string(result);
    }

    private static void SynchronizeUserLimitGrace(Tenant tenant, int activeUserCount, DateTimeOffset now)
    {
        if (activeUserCount <= tenant.MaxUsers)
            tenant.UserLimitGraceEndsAt = null;
        else
            tenant.UserLimitGraceEndsAt ??= now.Add(UserLimitGracePeriod);
    }

    private static bool IsProtectedFromQuotaDeactivation(User user)
    {
        return user.RoleMappings.Any(mapping =>
            mapping.Role.Code == AdminRoleCode
            || mapping.Role.Code == TenantOwnerRoleCode
            || mapping.Role.Code == TenantAdminRoleCode);
    }

    private static void Shuffle<T>(IList<T> items)
    {
        for (var index = items.Count - 1; index > 0; index--)
        {
            var swapIndex = Random.Shared.Next(index + 1);
            (items[index], items[swapIndex]) = (items[swapIndex], items[index]);
        }
    }

    private static string GenerateCode(string name)
    {
        return name.ToLowerInvariant()
            .Replace(" ", "-")
            .Replace("_", "-")
            .Replace(".", "-")
            .Trim('-');
    }
}
