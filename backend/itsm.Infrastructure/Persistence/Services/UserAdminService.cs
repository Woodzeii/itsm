using System.Text.Json;
using itsm.Application.Common.Interfaces;
using itsm.Application.Common.Models;
using itsm.Domain.Constants;
using itsm.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace itsm.Infrastructure.Persistence.Services;

public class UserAdminService : IUserAdminService
{
    private const string AdminRoleCode = "admin";
    private const string TenantOwnerRoleCode = "tenant_owner";
    private const string TenantAdminRoleCode = "tenant_admin";
    private static readonly string[] AdminAssignableRoleCodes = { AdminRoleCode, "manager", "agent", "portal_user" };

    private readonly ItsmDbContext _db;
    private readonly IPasswordHasher _hasher;

    public UserAdminService(ItsmDbContext db, IPasswordHasher hasher)
    {
        _db = db;
        _hasher = hasher;
    }

    public async Task<PagedResult<UserAdminDto>> GetListAsync(UserListQuery query, CancellationToken ct = default)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 200);

        var q = _db.Users.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = $"%{query.Search.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_")}%";
            q = q.Where(u => EF.Functions.ILike(u.Username, term)
                             || EF.Functions.ILike(u.Email, term)
                             || EF.Functions.ILike(u.FullName, term));
        }
        if (query.IsActive.HasValue)
            q = q.Where(u => u.IsActive == query.IsActive.Value);
        if (query.TenantId.HasValue)
            q = q.Where(u => u.TenantId == query.TenantId.Value);
        if (query.RoleId.HasValue)
            q = q.Where(u => u.RoleMappings.Any(m => m.RoleId == query.RoleId.Value));

        var total = await q.CountAsync(ct);
        var users = await q
            .Include(u => u.RoleMappings).ThenInclude(m => m.Role)
            .OrderBy(u => u.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return new PagedResult<UserAdminDto>
        {
            Items = users.Select(ToDto).ToList(),
            Total = total,
            Page = page,
            PageSize = pageSize
        };
    }

    public async Task<List<RoleSummaryDto>> GetRolesAsync(CancellationToken ct = default)
    {
        return await _db.SystemRoles.AsNoTracking()
            .OrderBy(role => role.Id)
            .Select(role => new RoleSummaryDto
            {
                Id = role.Id,
                Code = role.Code ?? string.Empty,
                Name = role.Name
            })
            .ToListAsync(ct);
    }

    public async Task<UserAdminDto?> GetByIdAsync(int id, CancellationToken ct = default)
    {
        var user = await _db.Users.AsNoTracking()
            .Include(u => u.RoleMappings).ThenInclude(m => m.Role)
            .FirstOrDefaultAsync(u => u.Id == id, ct);
        return user is null ? null : ToDto(user);
    }

    public async Task<UserAdminDto> CreateAsync(CreateUserRequest request, int actorId, string? ip, CancellationToken ct = default)
    {
        var username = request.Username.Trim();
        var email = request.Email.Trim();

        if (await _db.Users.IgnoreQueryFilters().AnyAsync(u => u.Username.ToLower() == username.ToLower(), ct))
            throw new UserAdminException(UserAdminErrorKind.Conflict, "Пользователь с таким логином уже существует");
        if (await _db.Users.IgnoreQueryFilters().AnyAsync(u => u.Email.ToLower() == email.ToLower(), ct))
            throw new UserAdminException(UserAdminErrorKind.Conflict, "Пользователь с таким email уже существует");

        await EnsureManagerExistsAsync(request.ManagerId, null, ct);
        var isTenantAdmin = await IsTenantAdminAsync(actorId, ct);
        var tenantId = isTenantAdmin
            ? request.TenantId ?? _db.GetCurrentTenantId()
            : _db.GetCurrentTenantId();
        await EnsureTenantExistsAsync(tenantId, ct);
        if (request.IsActive)
            await EnsureUserQuotaAvailableAsync(tenantId, ct);
        var roleIds = request.RoleIds.Distinct().ToList();
        await EnsureRolesExistAsync(roleIds, ct);
        await EnsureTenantOwnerRoleChangeAllowedAsync(null, roleIds, isTenantAdmin, ct);
        await EnsureAdminAssignableRolesAsync(null, roleIds, isTenantAdmin, actorId, ct);

        var policy = await _db.ReadPasswordPolicyAsync(tenantId, ct);
        if (policy.Validate(request.Password) is string error)
            throw new UserAdminException(UserAdminErrorKind.Validation, error);

        var user = new User
        {
            Username = username,
            Email = email,
            FullName = request.FullName?.Trim() ?? string.Empty,
            Department = request.Department?.Trim(),
            ManagerId = request.ManagerId,
            TenantId = tenantId,
            IsManager = request.IsManager,
            IsActive = request.IsActive,
            Status = UserStatuses.Verified,
            PasswordHash = _hasher.Hash(request.Password),
            PasswordChangedAt = DateTimeOffset.UtcNow,
            CreatedAt = DateTimeOffset.UtcNow
        };
        foreach (var roleId in roleIds)
            user.RoleMappings.Add(new UserRoleMapping { RoleId = roleId });
        var tenantPolicy = await _db.Tenants.IgnoreQueryFilters()
            .FirstOrDefaultAsync(t => t.Id == tenantId, ct);
        if (tenantPolicy is { TwoFactorGraceDays: > 0 })
            user.TwoFactorGraceEndsAt = user.CreatedAt.AddDays(tenantPolicy.TwoFactorGraceDays);

        _db.Users.Add(user);
        await _db.SaveChangesAsync(ct);

        AddAudit(actorId, user.Id, "user_created", null,
            new { user.Username, user.Email, RoleIds = roleIds, user.IsManager }, ip);
        await _db.SaveChangesAsync(ct);

        return (await GetByIdAsync(user.Id, ct))!;
    }

    public async Task<UserAdminDto> UpdateAsync(int id, UpdateUserRequest request, int actorId, string? ip, CancellationToken ct = default)
    {
        var user = await LoadAsync(id, ct);
        var isTenantAdmin = await IsTenantAdminAsync(actorId, ct);
        await EnsureCanManageTenantOwnerAsync(user, actorId, isTenantAdmin, ct);
        var username = request.Username.Trim();
        var email = request.Email.Trim();

        if (await _db.Users.IgnoreQueryFilters().AnyAsync(u => u.Id != id && u.Username.ToLower() == username.ToLower(), ct))
            throw new UserAdminException(UserAdminErrorKind.Conflict, "Пользователь с таким логином уже существует");
        if (await _db.Users.IgnoreQueryFilters().AnyAsync(u => u.Id != id && u.Email.ToLower() == email.ToLower(), ct))
            throw new UserAdminException(UserAdminErrorKind.Conflict, "Пользователь с таким email уже существует");

        await EnsureManagerExistsAsync(request.ManagerId, id, ct);
        var tenantId = isTenantAdmin
            ? request.TenantId ?? user.TenantId
            : _db.GetCurrentTenantId();
        if (user.IsActive && tenantId.HasValue && tenantId != user.TenantId)
            await EnsureUserQuotaAvailableAsync(tenantId.Value, ct);
        await EnsureTenantExistsAsync(tenantId, ct);
        if (!user.IsActive && request.IsActive == true && tenantId.HasValue)
            await EnsureUserQuotaAvailableAsync(tenantId.Value, ct);

        var roleIds = request.RoleIds?.Distinct().ToList();
        if (roleIds is not null)
        {
            await EnsureRolesExistAsync(roleIds, ct);
            await EnsureTenantOwnerRoleChangeAllowedAsync(user, roleIds, isTenantAdmin, ct);
            await EnsureAdminAssignableRolesAsync(user, roleIds, isTenantAdmin, actorId, ct);
        }

        if (request.IsActive == false && user.IsActive)
            await EnsureCanDeactivateAsync(user, actorId, ct);

        if (roleIds is not null)
        {
            var adminRoleId = await _db.SystemRoles
                .Where(role => role.Code == AdminRoleCode)
                .Select(role => (int?)role.Id)
                .FirstOrDefaultAsync(ct);
            var wasAdmin = adminRoleId.HasValue && user.RoleMappings.Any(mapping => mapping.RoleId == adminRoleId.Value);
            var willBeAdmin = adminRoleId.HasValue && roleIds.Contains(adminRoleId.Value);

            if (wasAdmin && !willBeAdmin)
            {
                if (user.Id == actorId)
                    throw new UserAdminException(UserAdminErrorKind.Conflict, "Нельзя снять с себя роль администратора");
                if (user.IsActive && request.IsActive != false && await IsLastActiveAdminAsync(user.Id, ct))
                    throw new UserAdminException(UserAdminErrorKind.Conflict, "Нельзя снять роль у последнего администратора");
            }
        }

        var old = new
        {
            user.Username,
            user.Email,
            user.FullName,
            user.Department,
            user.ManagerId,
            user.TenantId,
            user.IsActive,
            RoleIds = user.RoleMappings.Select(mapping => mapping.RoleId).OrderBy(roleId => roleId).ToList()
        };

        user.Username = username;
        user.Email = email;
        user.FullName = request.FullName?.Trim() ?? string.Empty;
        user.Department = request.Department?.Trim();
        user.ManagerId = request.ManagerId;
        user.TenantId = tenantId;
        if (request.IsActive.HasValue)
            user.IsActive = request.IsActive.Value;
        if (request.IsManager.HasValue)
            user.IsManager = request.IsManager.Value;

        if (roleIds is not null)
        {
            var toRemove = user.RoleMappings.Where(mapping => !roleIds.Contains(mapping.RoleId)).ToList();
            _db.UserRoleMappings.RemoveRange(toRemove);
            foreach (var mapping in toRemove)
                user.RoleMappings.Remove(mapping);
            foreach (var roleId in roleIds.Where(roleId => user.RoleMappings.All(mapping => mapping.RoleId != roleId)))
                user.RoleMappings.Add(new UserRoleMapping { UserId = user.Id, RoleId = roleId });
        }

        AddAudit(actorId, id, "user_updated", old,
            new
            {
                user.Username,
                user.Email,
                user.FullName,
                user.Department,
                user.ManagerId,
                user.TenantId,
                user.IsActive,
                RoleIds = user.RoleMappings.Select(mapping => mapping.RoleId).OrderBy(roleId => roleId).ToList()
            }, ip);
        await _db.SaveChangesAsync(ct);

        return ToDto(user);
    }

    public async Task DeleteAsync(int id, int actorId, string? ip, CancellationToken ct = default)
    {
        var user = await LoadAsync(id, ct);
        await EnsureCanManageTenantOwnerAsync(user, actorId, await IsTenantAdminAsync(actorId, ct), ct);
        await EnsureCanDeactivateAsync(user, actorId, ct);

        var old = new { user.IsActive, user.Status };
        user.IsActive = false;
        AddAudit(actorId, id, "user_deleted", old, new { IsActive = false, Soft = true }, ip);
        await _db.SaveChangesAsync(ct);
    }

    public async Task<UserAdminDto> SetActiveAsync(int id, bool isActive, int actorId, string? ip, CancellationToken ct = default)
    {
        var user = await LoadAsync(id, ct);
        await EnsureCanManageTenantOwnerAsync(user, actorId, await IsTenantAdminAsync(actorId, ct), ct);
        if (!isActive)
            await EnsureCanDeactivateAsync(user, actorId, ct);
        else if (!user.IsActive && user.TenantId.HasValue)
            await EnsureUserQuotaAvailableAsync(user.TenantId.Value, ct);

        var old = new { user.IsActive };
        user.IsActive = isActive;
        AddAudit(actorId, id, isActive ? "user_activated" : "user_deactivated", old, new { IsActive = isActive }, ip);
        await _db.SaveChangesAsync(ct);

        return ToDto(user);
    }

    public async Task<UserAdminDto> SetRolesAsync(int id, SetUserRolesRequest request, int actorId, string? ip, CancellationToken ct = default)
    {
        var user = await LoadAsync(id, ct);
        var isTenantAdmin = await IsTenantAdminAsync(actorId, ct);
        await EnsureCanManageTenantOwnerAsync(user, actorId, isTenantAdmin, ct);
        var newRoleIds = request.RoleIds.Distinct().ToList();
        var roleCodes = (request.RoleCodes ?? new()).Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim()).Distinct().ToList();
        if (newRoleIds.Count == 0 && roleCodes.Count > 0)
        {
            var found = await _db.SystemRoles
                .Where(r => r.Code != null && roleCodes.Contains(r.Code))
                .Select(r => r.Id).ToListAsync(ct);
            if (found.Count != roleCodes.Count)
                throw new UserAdminException(UserAdminErrorKind.Validation, "Указан несуществующий код роли");
            newRoleIds = found;
        }
        await EnsureRolesExistAsync(newRoleIds, ct);
        await EnsureTenantOwnerRoleChangeAllowedAsync(user, newRoleIds, isTenantAdmin, ct);
        await EnsureAdminAssignableRolesAsync(user, newRoleIds, isTenantAdmin, actorId, ct);

        var adminRoleId = await _db.SystemRoles
            .Where(r => r.Code == AdminRoleCode).Select(r => (int?)r.Id).FirstOrDefaultAsync(ct);
        var wasAdmin = adminRoleId.HasValue && user.RoleMappings.Any(m => m.RoleId == adminRoleId.Value);
        var willBeAdmin = adminRoleId.HasValue && newRoleIds.Contains(adminRoleId.Value);

        if (wasAdmin && !willBeAdmin)
        {
            if (user.Id == actorId)
                throw new UserAdminException(UserAdminErrorKind.Conflict, "Нельзя снять с себя роль администратора");
            if (user.IsActive && await IsLastActiveAdminAsync(user.Id, ct))
                throw new UserAdminException(UserAdminErrorKind.Conflict, "Нельзя снять роль у последнего администратора");
        }

        var oldRoleIds = user.RoleMappings.Select(m => m.RoleId).OrderBy(x => x).ToList();
        var oldIsManager = user.IsManager;

        var toRemove = user.RoleMappings.Where(m => !newRoleIds.Contains(m.RoleId)).ToList();
        _db.UserRoleMappings.RemoveRange(toRemove);
        foreach (var m in toRemove) user.RoleMappings.Remove(m);
        foreach (var roleId in newRoleIds.Where(r => user.RoleMappings.All(m => m.RoleId != r)))
            user.RoleMappings.Add(new UserRoleMapping { UserId = user.Id, RoleId = roleId });
        user.IsManager = request.IsManager;

        AddAudit(actorId, id, "user_roles_changed",
            new { RoleIds = oldRoleIds, IsManager = oldIsManager },
            new { RoleIds = newRoleIds.OrderBy(x => x).ToList(), request.IsManager }, ip);
        await _db.SaveChangesAsync(ct);

        return (await GetByIdAsync(id, ct))!;
    }

    public async Task<UserAdminDto> ResetMfaAsync(int id, int actorId, string? ip, CancellationToken ct = default)
    {
        var user = await LoadAsync(id, ct);
        if (user.Id == actorId)
            throw new UserAdminException(UserAdminErrorKind.Forbidden, "Нельзя сбросить собственную 2FA из меню управления пользователями");
        await EnsureCanManageTenantOwnerAsync(user, actorId, await IsTenantAdminAsync(actorId, ct), ct);

        var old = new { user.IsTwoFactorEnabled };
        user.IsTwoFactorEnabled = false;
        user.TwoFaSecret = null;
        user.TwoFactorEnabledAt = null;
        user.RecoveryCodesJson = null;

        AddAudit(actorId, id, "user_mfa_reset", old, new { IsTwoFactorEnabled = false }, ip);
        await _db.SaveChangesAsync(ct);

        return ToDto(user);
    }

    public async Task<UserAdminDto> ResetPasswordAsync(int id, string newPassword, int actorId, string? ip, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < 8)
            throw new UserAdminException(UserAdminErrorKind.Validation, "Новый пароль должен содержать не менее 8 символов");

        var user = await LoadAsync(id, ct);
        if (user.Id == actorId)
            throw new UserAdminException(UserAdminErrorKind.Forbidden, "Нельзя сбросить собственный пароль из меню управления пользователями");
        await EnsureCanManageTenantOwnerAsync(user, actorId, await IsTenantAdminAsync(actorId, ct), ct);
        var targetIsTenantOwner = user.RoleMappings.Any(mapping => mapping.Role.Code == TenantOwnerRoleCode);
        var targetIsAdmin = user.RoleMappings.Any(mapping => mapping.Role.Code == AdminRoleCode);
        if (targetIsAdmin && !targetIsTenantOwner)
        {
            var actorIsOwnerOfTargetTenant = await _db.UserRoleMappings.AnyAsync(
                mapping => mapping.UserId == actorId
                           && mapping.Role.Code == TenantOwnerRoleCode
                           && mapping.User.TenantId == user.TenantId,
                ct);
            if (!actorIsOwnerOfTargetTenant)
                throw new UserAdminException(UserAdminErrorKind.Forbidden, "Сбрасывать пароль администратора может только владелец его тенанта");
        }

        var policy = await _db.ReadPasswordPolicyAsync(user.TenantId, ct);
        if (policy.Validate(newPassword) is string error)
            throw new UserAdminException(UserAdminErrorKind.Validation, error);
        var old = new { PasswordChanged = false };
        user.PasswordHash = _hasher.Hash(newPassword);
        user.PasswordChangedAt = DateTimeOffset.UtcNow;
        user.FailedLoginAttempts = 0;
        user.LockedUntil = null;

        AddAudit(actorId, id, "user_password_reset", old,
            new { PasswordChanged = true, PasswordChangedAt = user.PasswordChangedAt }, ip);
        await _db.SaveChangesAsync(ct);

        return ToDto(user);
    }

    public async Task<UserAdminDto> UnlockAsync(int id, int actorId, string? ip, CancellationToken ct = default)
    {
        var user = await LoadAsync(id, ct);
        await EnsureCanManageTenantOwnerAsync(user, actorId, await IsTenantAdminAsync(actorId, ct), ct);

        var old = new { user.FailedLoginAttempts, user.LockedUntil };
        user.FailedLoginAttempts = 0;
        user.LockedUntil = null;

        AddAudit(actorId, id, "user_unlocked", old, new { FailedLoginAttempts = 0, LockedUntil = (DateTimeOffset?)null }, ip);
        await _db.SaveChangesAsync(ct);

        return ToDto(user);
    }

    private async Task<User> LoadAsync(int id, CancellationToken ct)
    {
        var user = await _db.Users
            .Include(u => u.RoleMappings).ThenInclude(m => m.Role)
            .FirstOrDefaultAsync(u => u.Id == id, ct);
        return user ?? throw new UserAdminException(UserAdminErrorKind.NotFound, "Пользователь не найден");
    }

    private async Task EnsureCanDeactivateAsync(User user, int actorId, CancellationToken ct)
    {
        if (user.Id == actorId && user.RoleMappings.Any(mapping => mapping.Role.Code == TenantOwnerRoleCode))
            throw new UserAdminException(UserAdminErrorKind.Forbidden, "Владелец тенанта не может деактивировать или удалить собственную учётную запись");
        if (user.Id == actorId)
            throw new UserAdminException(UserAdminErrorKind.Conflict, "Нельзя деактивировать или удалить собственную учётную запись");
        if (user.IsActive && await IsLastActiveAdminAsync(user.Id, ct))
            throw new UserAdminException(UserAdminErrorKind.Conflict, "Нельзя деактивировать или удалить последнего администратора");
    }

    private async Task<bool> IsLastActiveAdminAsync(int userId, CancellationToken ct)
    {
        var isAdmin = await _db.UserRoleMappings
            .AnyAsync(m => m.UserId == userId && m.Role.Code == AdminRoleCode, ct);
        if (!isAdmin) return false;

        var otherActiveAdmins = await _db.Users.CountAsync(u =>
            u.Id != userId && u.IsActive && u.RoleMappings.Any(m =>
                m.Role.Code == AdminRoleCode || m.Role.Code == TenantOwnerRoleCode), ct);
        return otherActiveAdmins == 0;
    }

    private async Task EnsureManagerExistsAsync(int? managerId, int? selfId, CancellationToken ct)
    {
        if (!managerId.HasValue) return;
        if (selfId == managerId)
            throw new UserAdminException(UserAdminErrorKind.Validation, "Пользователь не может быть собственным руководителем");
        if (!await _db.Users.AnyAsync(u => u.Id == managerId.Value, ct))
            throw new UserAdminException(UserAdminErrorKind.Validation, "Руководитель не найден");
    }

    private async Task EnsureTenantExistsAsync(int? tenantId, CancellationToken ct)
    {
        if (!tenantId.HasValue) return;
        if (!await _db.Tenants.AnyAsync(t => t.Id == tenantId.Value, ct))
            throw new UserAdminException(UserAdminErrorKind.Validation, "Тенант не найден");
    }

    private async Task EnsureTenantExistsAsync(int tenantId, CancellationToken ct)
        => await EnsureTenantExistsAsync((int?)tenantId, ct);

    private async Task EnsureUserQuotaAvailableAsync(int tenantId, CancellationToken ct)
    {
        var tenant = await _db.Tenants.IgnoreQueryFilters()
            .FirstOrDefaultAsync(item => item.Id == tenantId, ct);
        if (tenant is null)
            throw new UserAdminException(UserAdminErrorKind.Validation, "Тенант не найден");

        var activeUsers = await _db.Users.IgnoreQueryFilters()
            .CountAsync(user => user.TenantId == tenantId && user.IsActive, ct);
        if (activeUsers >= tenant.MaxUsers)
            throw new UserAdminException(UserAdminErrorKind.Conflict,
                $"Достигнут лимит активных пользователей ({tenant.MaxUsers}). Освободите место перед созданием или активацией пользователя.");
    }

    private Task<bool> IsTenantAdminAsync(int actorId, CancellationToken ct)
        => _db.UserRoleMappings.AnyAsync(
            mapping => mapping.UserId == actorId && mapping.Role.Code == TenantAdminRoleCode,
            ct);

    private async Task EnsureCanManageTenantOwnerAsync(User target, int actorId, bool isTenantAdmin, CancellationToken ct)
    {
        if (isTenantAdmin || !target.RoleMappings.Any(mapping => mapping.Role.Code == TenantOwnerRoleCode))
            return;

        var actorIsTenantOwner = await _db.UserRoleMappings.AnyAsync(
            mapping => mapping.UserId == actorId && mapping.Role.Code == TenantOwnerRoleCode,
            ct);
        if (!actorIsTenantOwner)
            throw new UserAdminException(UserAdminErrorKind.Forbidden, "Изменять учётную запись владельца тенанта может только владелец или глобальный администратор");
    }

    private async Task EnsureTenantOwnerRoleChangeAllowedAsync(User? user, List<int> roleIds, bool isTenantAdmin, CancellationToken ct)
    {
        if (isTenantAdmin)
            return;

        var ownerRoleId = await _db.SystemRoles
            .Where(role => role.Code == TenantOwnerRoleCode)
            .Select(role => (int?)role.Id)
            .FirstOrDefaultAsync(ct);
        if (!ownerRoleId.HasValue)
            return;

        var alreadyOwner = user?.RoleMappings.Any(mapping => mapping.RoleId == ownerRoleId.Value) == true;
        var willBeOwner = roleIds.Contains(ownerRoleId.Value);
        if (alreadyOwner != willBeOwner)
            throw new UserAdminException(UserAdminErrorKind.Forbidden, "Назначать или снимать роль владельца тенанта может только глобальный администратор");
    }

    private async Task EnsureAdminAssignableRolesAsync(User? user, List<int> roleIds, bool isTenantAdmin, int actorId, CancellationToken ct)
    {
        if (isTenantAdmin)
            return;

        var existingRoleIds = user?.RoleMappings.Select(mapping => mapping.RoleId).ToHashSet() ?? new HashSet<int>();
        var addedRoleIds = roleIds.Where(roleId => !existingRoleIds.Contains(roleId)).ToList();
        if (addedRoleIds.Count == 0)
            return;

        var addedRoleCodes = await _db.SystemRoles
            .Where(role => addedRoleIds.Contains(role.Id))
            .Select(role => role.Code)
            .ToListAsync(ct);

        if (addedRoleCodes.Any(code => code is null || !AdminAssignableRoleCodes.Contains(code)))
            throw new UserAdminException(UserAdminErrorKind.Forbidden, "Локальный администратор может назначать только роли администратора, руководителя, инженера и пользователя портала");

        var adminRoleId = await _db.SystemRoles
            .Where(role => role.Code == AdminRoleCode)
            .Select(role => (int?)role.Id)
            .FirstOrDefaultAsync(ct);
        if (!adminRoleId.HasValue || !addedRoleIds.Contains(adminRoleId.Value))
            return;

        var actorIsTenantOwner = await _db.UserRoleMappings.AnyAsync(
            mapping => mapping.UserId == actorId && mapping.Role.Code == TenantOwnerRoleCode,
            ct);
        if (actorIsTenantOwner)
            return;

        var tenantAllowsAdminCreation = await _db.Tenants
            .Where(tenant => tenant.Id == _db.GetCurrentTenantId())
            .Select(tenant => tenant.AllowAdminsCreateAdmins)
            .FirstOrDefaultAsync(ct);

        if (!tenantAllowsAdminCreation)
            throw new UserAdminException(UserAdminErrorKind.Forbidden, "Создание администраторов недоступно. Обратитесь к владельцу тенанта");
    }

    private async Task EnsureRolesExistAsync(List<int> roleIds, CancellationToken ct)
    {
        if (roleIds.Count == 0) return;
        var found = await _db.SystemRoles.CountAsync(r => roleIds.Contains(r.Id), ct);
        if (found != roleIds.Count)
            throw new UserAdminException(UserAdminErrorKind.Validation, "Указана несуществующая роль");
    }

    private void AddAudit(int actorId, int userId, string action, object? oldValues, object? newValues, string? ip)
    {
        _db.AuditLogs.Add(new AuditLog
        {
            UserId = actorId,
            EntityType = "User",
            EntityId = userId,
            Action = action,
            OldValues = oldValues is null ? null : JsonSerializer.Serialize(oldValues),
            NewValues = newValues is null ? null : JsonSerializer.Serialize(newValues),
            IpAddress = ip,
            CreatedAt = DateTimeOffset.UtcNow
        });
    }

    private static UserAdminDto ToDto(User u) => new()
    {
        Id = u.Id,
        Username = u.Username,
        Email = u.Email,
        FullName = u.FullName,
        Department = u.Department,
        ManagerId = u.ManagerId,
        TenantId = u.TenantId,
        IsActive = u.IsActive,
        IsManager = u.IsManager,
        IsTwoFactorEnabled = u.IsTwoFactorEnabled,
        Status = u.Status,
        FailedLoginAttempts = u.FailedLoginAttempts,
        LockedUntil = u.LockedUntil,
        CreatedAt = u.CreatedAt,
        RoleIds = u.RoleMappings.Select(m => m.RoleId).OrderBy(x => x).ToList(),
        RoleCodes = u.RoleMappings.Select(m => m.Role?.Code).Where(c => c != null).Select(c => c!).ToList()
    };
}
