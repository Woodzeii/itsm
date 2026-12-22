namespace itsm.Domain.Entities;

public class PasswordPolicy
{
    public string? Validate(string password)
    {
        if (string.IsNullOrWhiteSpace(password)) return "Пароль обязателен.";
        if (password.Length < MinLength) return $"Пароль должен содержать минимум {MinLength} символов.";
        if (RequireDigit && !password.Any(char.IsDigit)) return "Добавьте в пароль цифру.";
        if (RequireLowercase && !password.Any(char.IsLower)) return "Добавьте в пароль строчную букву.";
        if (RequireUppercase && !password.Any(char.IsUpper)) return "Добавьте в пароль заглавную букву.";
        if (RequireSpecial && !password.Any(c => !char.IsLetterOrDigit(c) && !char.IsWhiteSpace(c)))
            return "Добавьте в пароль специальный символ.";
        return null;
    }

    // The policy key is the tenant identifier.
    public int Id { get; set; }
    public int MinLength { get; set; } = 8;
    public bool RequireDigit { get; set; } = true;
    public bool RequireUppercase { get; set; } = false;
    public bool RequireLowercase { get; set; } = true;
    public bool RequireSpecial { get; set; } = false;
    public int? ExpirationDays { get; set; }
    public int MaxFailedAttempts { get; set; } = 5;
    public int LockoutMinutes { get; set; } = 15;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
