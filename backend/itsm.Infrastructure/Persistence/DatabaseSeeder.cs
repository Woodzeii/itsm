using itsm.Application.Common.Interfaces;
using itsm.Domain.Constants;
using itsm.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace itsm.Infrastructure.Persistence;

/// <summary>
/// Наполняет БД тестовыми пользователями для dev-окружения.
/// Пропускает создание, если пользователи уже есть.
/// </summary>
public class DatabaseSeeder : IDatabaseSeeder
{
    private readonly ItsmDbContext _db;
    private readonly IPasswordHasher _passwordHasher;
    private readonly ILogger<DatabaseSeeder> _logger;

    public DatabaseSeeder(ItsmDbContext db, IPasswordHasher passwordHasher, ILogger<DatabaseSeeder> logger)
    {
        _db = db;
        _passwordHasher = passwordHasher;
        _logger = logger;
    }

    public async Task SeedKnowledgeBaseAsync(CancellationToken ct = default)
    {
        var articles = BuiltInKnowledge.Read().ToArray();
        var existing = await _db.KnowledgeBaseArticles.IgnoreQueryFilters()
            .Where(item => item.IsSystem && item.TenantId == 0)
            .ToListAsync(ct);
        var titles = existing.Select(item => item.Title).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var tenantIds = await _db.Tenants.IgnoreQueryFilters().Select(t => t.Id).ToListAsync(ct);
        var categories = await _db.KnowledgeBaseCategories.IgnoreQueryFilters()
            .Select(c => new { c.TenantId, c.Name }).ToListAsync(ct);
        var known = categories.ToHashSet();
        var scopes = tenantIds.Append(0).Distinct().ToArray();

        foreach (var name in articles.Select(article => article.Category).Distinct())
        foreach (var tenantId in scopes)
        {
            if (!known.Contains(new { TenantId = tenantId, Name = name }))
                _db.KnowledgeBaseCategories.Add(new KnowledgeBaseCategory
                {
                    TenantId = tenantId, Name = name, Color = BuiltInKnowledge.CategoryColor(name)
                });
        }

        foreach (var seed in articles)
        {
            if (!titles.Add(seed.Title)) continue;
            var article = BuiltInKnowledge.FindOriginal(seed, existing);
            if (article is null)
            {
                article = new KnowledgeArticle { TenantId = 0, IsSystem = true, IsPublished = true };
                _db.KnowledgeBaseArticles.Add(article);
            }
            article.Title = seed.Title;
            article.Category = seed.Category;
            article.Content = seed.Content;
            article.UpdatedAt = DateTimeOffset.UtcNow;
        }

        await _db.SaveChangesAsync(ct);
    }

    public async Task SeedAsync(CancellationToken ct = default)
    {
        if (await _db.Users.AnyAsync(ct))
        {
            _logger.LogInformation("DatabaseSeeder: пользователи уже существуют, пропускаем");
            return;
        }

        _logger.LogInformation("DatabaseSeeder: создаём тестовых пользователей");

        // Роли (уже есть благодаря HasData в миграции)
        var tenantAdminRoleId = await _db.SystemRoles.Where(r => r.Code == "tenant_admin").Select(r => r.Id).FirstAsync(ct);
        var tenantOwnerRoleId = await _db.SystemRoles.Where(r => r.Code == "tenant_owner").Select(r => r.Id).FirstAsync(ct);
        var adminRoleId = await _db.SystemRoles.Where(r => r.Code == "admin").Select(r => r.Id).FirstAsync(ct);
        var managerRoleId = await _db.SystemRoles.Where(r => r.Code == "manager").Select(r => r.Id).FirstAsync(ct);
        var agentRoleId = await _db.SystemRoles.Where(r => r.Code == "agent").Select(r => r.Id).FirstAsync(ct);
        var portalRoleId = await _db.SystemRoles.Where(r => r.Code == "portal_user").Select(r => r.Id).FirstAsync(ct);

        var tenantAdmin = NewUser("tenant.admin", "tenant.admin@itsm.local", "Администратор Тенантов", "Администрация", "admin123", tenantId: null);
        var tenantOwner = NewUser("tenant.owner", "tenant.owner@itsm.local", "Владелец Тенанта", "IT", "pass123");
        var admin = NewUser("admin", "admin@itsm.local", "Администратор Системы", "IT", "admin123");
        var ivanov = NewUser("i.ivanov", "i.ivanov@itsm.local", "Иван Иванов", "IT", "pass123");
        var petrov = NewUser("p.petrov", "p.petrov@itsm.local", "Пётр Петров", "IT", "pass123");
        var sidorov = NewUser("s.sidorov", "s.sidorov@itsm.local", "Сидор Сидоров", "Бухгалтерия", "pass123");
        var anna = NewUser("a.anna", "a.anna@itsm.local", "Анна Аннова", "Бухгалтерия", "pass123");
        var maria = NewUser("m.maria", "m.maria@itsm.local", "Мария Марьина", "Отдел продаж", "pass123");
        // Демонстрационный пользователь с несколькими ролями — для проверки выбора
        // активной роли после 2FA.
        var multi = NewUser("m.multi", "m.multi@itsm.local", "Мультиролевой Пользователь", "IT", "pass123");

        _db.Users.AddRange(tenantAdmin, tenantOwner, admin, ivanov, petrov, sidorov, anna, maria, multi);
        await _db.SaveChangesAsync(ct);

        // Иерархия: Петров → Иванов → Админ
        petrov.ManagerId = ivanov.Id;
        ivanov.ManagerId = admin.Id;
        await _db.SaveChangesAsync(ct);

        // Роли
        _db.UserRoleMappings.AddRange(
            new UserRoleMapping { UserId = tenantAdmin.Id, RoleId = tenantAdminRoleId },
            new UserRoleMapping { UserId = tenantOwner.Id, RoleId = tenantOwnerRoleId },
            new UserRoleMapping { UserId = admin.Id, RoleId = adminRoleId },
            new UserRoleMapping { UserId = ivanov.Id, RoleId = managerRoleId },
            new UserRoleMapping { UserId = petrov.Id, RoleId = agentRoleId },
            new UserRoleMapping { UserId = sidorov.Id, RoleId = portalRoleId },
            new UserRoleMapping { UserId = anna.Id, RoleId = portalRoleId },
            new UserRoleMapping { UserId = maria.Id, RoleId = portalRoleId },
            new UserRoleMapping { UserId = multi.Id, RoleId = adminRoleId },
            new UserRoleMapping { UserId = multi.Id, RoleId = agentRoleId }
        );
        await _db.SaveChangesAsync(ct);

        _logger.LogInformation("DatabaseSeeder: создано 9 пользователей");
    }

    public async Task SeedProductionAsync(
    string? tenantAdminUsername, string? tenantAdminEmail, string? tenantAdminPassword,
    string? tenantOwnerUsername, string? tenantOwnerEmail, string? tenantOwnerPassword,
    CancellationToken ct = default)
{
    if (await _db.Users.AnyAsync(ct))
    {
        _logger.LogInformation("DatabaseSeeder (Prod): пользователи уже существуют, пропускаем");
        return;
    }

    if (string.IsNullOrWhiteSpace(tenantAdminUsername) || string.IsNullOrWhiteSpace(tenantAdminPassword) ||
        string.IsNullOrWhiteSpace(tenantOwnerUsername) || string.IsNullOrWhiteSpace(tenantOwnerPassword))
    {
        _logger.LogWarning("DatabaseSeeder (Prod): переменные InitialAdmin в .env не заданы, пропускаем создание админов");
        return;
    }

    _logger.LogInformation("DatabaseSeeder (Prod): создаём администратора тенантов и владельца базового тенанта");

    var tenantAdminRoleId = await _db.SystemRoles
        .Where(r => r.Code == "tenant_admin")
        .Select(r => r.Id)
        .FirstAsync(ct);

    var tenantOwnerRoleId = await _db.SystemRoles
        .Where(r => r.Code == "tenant_owner")
        .Select(r => r.Id)
        .FirstAsync(ct);

    // 1. Глобальный администратор всех тенантов (tenantId: null)
    var tenantAdmin = NewUser(
        username: tenantAdminUsername,
        email: tenantAdminEmail ?? $"{tenantAdminUsername}@itsm.local",
        fullName: "Администратор Тенантов",
        department: "Администрация",
        password: tenantAdminPassword,
        tenantId: null);

    // 2. Владелец базового тенанта (tenantId: 1)
    var tenantOwner = NewUser(
        username: tenantOwnerUsername,
        email: tenantOwnerEmail ?? $"{tenantOwnerUsername}@itsm.local",
        fullName: "Владелец Тенанта",
        department: "IT",
        password: tenantOwnerPassword,
        tenantId: 1);

    _db.Users.AddRange(tenantAdmin, tenantOwner);
    await _db.SaveChangesAsync(ct);

    _db.UserRoleMappings.AddRange(
        new UserRoleMapping { UserId = tenantAdmin.Id, RoleId = tenantAdminRoleId },
        new UserRoleMapping { UserId = tenantOwner.Id, RoleId = tenantOwnerRoleId }
    );
    await _db.SaveChangesAsync(ct);

    _logger.LogInformation("DatabaseSeeder (Prod): успешно созданы tenant_admin и tenant_owner");
}

    private User NewUser(string username, string email, string fullName, string department, string password, int? tenantId = 1) => new()
    {
        Username = username,
        Email = email,
        FullName = fullName,
        Department = department,
        Status = UserStatuses.Verified, // тестовые — уже подтверждённые
        PasswordHash = _passwordHasher.Hash(password),
        IsActive = true,
        TenantId = tenantId,
        CreatedAt = DateTimeOffset.UtcNow
    };
}