namespace itsm.Application.Common.Models;

public class TenantDto
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    // Лимиты
    public int MaxUsers { get; set; }
    public int MaxAssets { get; set; }
    public int MaxTickets { get; set; }

    // Блокировки
    public bool IsBlocked { get; set; }
    public string? BlockReason { get; set; }
    public DateTimeOffset? BlockedAt { get; set; }
    public DateTimeOffset? BlockedUntil { get; set; }

    // Статистика использования
    public int CurrentUserCount { get; set; }
    public int CurrentAssetCount { get; set; }
    public int CurrentTicketCount { get; set; }
    public int InactiveUserCount { get; set; }
    public int BlockedUserCount { get; set; }
    public int LockedActiveUserCount { get; set; }
    public int ActiveUsersWithMfa { get; set; }
    public int OpenTicketCount { get; set; }
    public int ClosedTicketCount { get; set; }
    public int OverdueSlaTicketCount { get; set; }
    public int TicketsCreatedLast7Days { get; set; }
    public int TicketsCreatedLast30Days { get; set; }
    public DateTimeOffset? LastActivityAt { get; set; }
    public List<TenantTicketStatusCountDto> TicketStatusCounts { get; set; } = new();
    public TenantAdminContactDto? FirstAdmin { get; set; }

    // Вычисляемые свойства для UI
    public decimal UsersPercentage => MaxUsers > 0 ? (decimal)CurrentUserCount / MaxUsers * 100 : 0;
    public decimal AssetsPercentage => MaxAssets > 0 ? (decimal)CurrentAssetCount / MaxAssets * 100 : 0;
    public decimal TicketsPercentage => MaxTickets > 0 ? (decimal)CurrentTicketCount / MaxTickets * 100 : 0;
    public decimal MfaCoveragePercentage => CurrentUserCount > 0
        ? (decimal)ActiveUsersWithMfa / CurrentUserCount * 100
        : 0;
}

/// <summary>Количество заявок тенанта в конкретном статусе.</summary>
public sealed record TenantTicketStatusCountDto(string Code, string Name, int Count);

/// <summary>Контактные данные первого администратора или владельца тенанта.</summary>
public sealed record TenantAdminContactDto(
    int UserId,
    string Login,
    string FullName,
    string Email,
    string Role,
    bool IsActive,
    bool IsBlocked,
    bool IsMfaEnabled);

/// <summary>Одноразовый временный пароль для владельца тенанта.</summary>
public sealed record ResetTenantOwnerPasswordResponse(
    int TenantId,
    int OwnerUserId,
    string TemporaryPassword);

/// <summary>Текущий лимит активных пользователей и срок его применения для тенанта.</summary>
public sealed record TenantUserQuotaDto(
    int TenantId,
    string TenantName,
    int ActiveUserCount,
    int MaxUsers,
    int UsersOverLimit,
    int UsersEligibleForDeactivation,
    DateTimeOffset? GraceEndsAt);

public class CreateTenantRequest
{
    public string Name { get; set; } = string.Empty;
    public string FirstAdminLogin { get; set; } = string.Empty;
    public string FirstAdminEmail { get; set; } = string.Empty;
    public string FirstAdminFullName { get; set; } = string.Empty;
    public string FirstAdminPassword { get; set; } = string.Empty;
    public int? MaxUsers { get; set; }
    public int? MaxAssets { get; set; }
    public int? MaxTickets { get; set; }
}

public class UpdateTenantRequest
{
    public int? MaxUsers { get; set; }
    public int? MaxAssets { get; set; }
    public int? MaxTickets { get; set; }
}

public class TenantSettingsDto
{
    public int TenantId { get; set; }
    public bool AllowAdminsCreateAdmins { get; set; } = true;
    public string TwoFactorMode { get; set; } = "all";
    public int TwoFactorGraceDays { get; set; }
}

public class UpdateTenantSettingsRequest
{
    public bool? AllowAdminsCreateAdmins { get; set; }
    public string? TwoFactorMode { get; set; }
    public int? TwoFactorGraceDays { get; set; }
}

public class UpdateTenantStatusRequest
{
    public bool IsActive { get; set; }
}

public class BlockTenantRequest
{
    public string? Reason { get; set; }
    public DateTimeOffset? BlockedUntil { get; set; }
}

public class UnblockTenantRequest
{
    public string? Note { get; set; }
}
