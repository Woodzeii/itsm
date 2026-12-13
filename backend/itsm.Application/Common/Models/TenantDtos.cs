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
    public int MaxEngineers { get; set; } = 5;

    // Блокировки
    public bool IsBlocked { get; set; }
    public string? BlockReason { get; set; }
    public DateTimeOffset? BlockedAt { get; set; }
    public DateTimeOffset? BlockedUntil { get; set; }

    // Статистика использования
    public int CurrentUserCount { get; set; }
    public int CurrentEngineerCount { get; set; }
    public int CurrentAssetCount { get; set; }
    public int CurrentTicketCount { get; set; }
    public TenantAdminContactDto? FirstAdmin { get; set; }

    // Вычисляемые свойства для UI
    public decimal UsersPercentage => MaxUsers > 0 ? (decimal)CurrentUserCount / MaxUsers * 100 : 0;
    public decimal AssetsPercentage => MaxAssets > 0 ? (decimal)CurrentAssetCount / MaxAssets * 100 : 0;
    public decimal TicketsPercentage => MaxTickets > 0 ? (decimal)CurrentTicketCount / MaxTickets * 100 : 0;
}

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
    public string? Name { get; set; }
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
