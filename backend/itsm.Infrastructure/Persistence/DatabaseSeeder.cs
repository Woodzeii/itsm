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
        var articles = new[]
        {
            new
            {
                Title = "Быстрый старт: обзор рабочего пространства Service Desk",
                Content = "<h2>Обзор рабочего пространства Service Desk</h2><p>Рабочая область объединяет очередь заявок, активы, справочники, отчёты и настройки поддержки.</p><ol><li>Откройте раздел «Заявки» для просмотра очереди.</li><li>Используйте фильтры по статусу, приоритету, исполнителю и SLA.</li><li>Открывайте карточку заявки для просмотра истории, переписки и вложений.</li></ol>"
            },
            new
            {
                Title = "Работа с очередью заявок, статусами и SLA",
                Content = "<h2>Очередь заявок, статусы и SLA</h2><p>Назначайте заявку исполнителю, меняйте статус и контролируйте сроки реакции и решения.</p><ul><li><strong>Новая</strong> — заявка принята в обработку.</li><li><strong>В работе</strong> — исполнение начато.</li><li><strong>Проверка</strong> — решение нужно подтвердить.</li><li><strong>Закрыта</strong> — заявка завершена.</li></ul><p>SLA учитывает рабочие графики и исключения календаря. Не закрывайте заявку без подтверждения результата.</p>"
            },
            new
            {
                Title = "Как оформить тикет на ремонт и провести движение актива",
                Content = "<h2>Ремонт актива</h2><ol><li>Создайте заявка типа «Тикет на ремонт».</li><li>Укажите актив из реестра и опишите неисправность.</li><li>Зафиксируйте передачу актива в ремонт с помощью движения актива.</li><li>После возврата выполните движение обратно и обновите статус заявки.</li></ol>"
            },
            new
            {
                Title = "Портал самообслуживания: инструкция для сотрудников",
                Content = "<h2>Портал самообслуживания</h2><ol><li>Авторизуйтесь в портале.</li><li>Выберите категорию запроса или создайте новую заявку.</li><li>Заполните описание и приложите полезные файлы.</li><li>Отслеживайте статус заявки и отвечайте исполнителю в переписке.</li></ol>"
            },
            new
            {
                Title = "Настройка эскалаций, форм и справочников (для администратора)",
                Content = "<h2>Настройка административных разделов</h2><p>Администратор настраивает справочники, шаблоны форм и правила эскалации.</p><ul><li><strong>Справочники</strong> — значения для статусов, категорий и карточек активов.</li><li><strong>Формы</strong> — поля, обязательность и видимость для типов заявок.</li><li><strong>Эскалации</strong> — условия и ответственные при нарушении SLA.</li></ul>"
            }
        };

        foreach (var seed in articles)
        {
            var exists = await _db.KnowledgeBaseArticles.IgnoreQueryFilters()
                .AnyAsync(article => article.IsSystemArticle && article.Title == seed.Title, ct);
            if (exists)
                continue;

            _db.KnowledgeBaseArticles.Add(new KnowledgeBaseArticle
            {
                Title = seed.Title,
                Content = seed.Content,
                TenantId = 0,
                IsSystemArticle = true,
                IsPublished = true
            });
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