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
        var oldTitles = new[]
        {
            "Быстрый старт: обзор рабочего пространства Service Desk",
            "Работа с очередью заявок, статусами и SLA",
            "Как оформить тикет на ремонт и провести движение актива",
            "Портал самообслуживания: инструкция для сотрудников",
            "Настройка эскалаций, форм и справочников (для администратора)"
        };

        var obsolete = await _db.KnowledgeBaseArticles.IgnoreQueryFilters()
            .Where(article => article.IsSystem && oldTitles.Contains(article.Title))
            .ToListAsync(ct);
        foreach (var article in obsolete)
            _db.KnowledgeBaseArticles.Remove(article);

        var articles = new[]
        {
            new
            {
                Title = "Быстрый старт: обзор рабочего пространства Service Desk",
                Category = "Общее о системе",
                Content = """
Рабочее пространство **Service Desk** объединяет инструменты ежедневной работы инженеров технической поддержки и администраторов системы ITSM NC.

## Основные разделы системы

* **Обзор (Дашборд):** сводные показатели работы поддержки, график соблюдения SLA, последние заявки и журнал аудита.
* **Заявки:** общая очередь обращений с фильтрами по номеру, теме, автору, типу, исполнителю, статусу и критичности.
* **Эскалации:** заявки, по которым сработала ручная или автоматическая эскалация.
* **База знаний:** инструкции и регламенты.
* **Активы:** реестр оборудования, движения и история ремонтов.

## Административные разделы

Пользователям с ролью **Администратор** дополнительно доступны настройки справочников, классов активов, типов заявок, статусов, SLA, рабочих графиков, форм, эскалации, пользователей и отчётов.

---
"""
            },
            new
            {
                Title = "Работа с очередью заявок, статусами и SLA",
                Category = "Общее о системе",
                Content = """
Все обращения поступают в единую общую очередь в разделе **«Заявки»**. Закрытые заявки скрыты по умолчанию.

## Жизненный цикл заявки

| Статус | Назначение |
| :--- | :--- |
| **Открыта** | Новая заявка зарегистрирована и ожидает обработки. |
| **Ожидает выполнения** | Заявка принята в очередь или возвращена на доработку. |
| **В работе** | Инженер приступил к решению и отсчёт времени решения SLA продолжается. |
| **Проверка** | Инженер выполнил работу; отсчёт SLA на этом этапе останавливается. |
| **Закрыта** | Работа завершена. Повторное открытие закрытой заявки невозможно. |

> Инженер может перевести заявку в статус «Закрыта» после устного подтверждения. Автор может подтвердить решение или вернуть заявку со статуса «Проверка» на портале.

## Как учитывается SLA

* При ручном назначении время реакции считается до перевода заявки в статус «Ожидает выполнения».
* При автоматическом назначении время реакции считается до первого публичного комментария назначенного инженера.
* Время решения считается в статусе «В работе» с учётом рабочего графика и праздников.

## Переписка

* Публичные ответы видны автору на портале.
* Внутренние комментарии видны только сотрудникам поддержки.
"""
            },
            new
            {
                Title = "Как оформить тикет на ремонт и провести движение актива",
                Category = "Общее о системе",
                Content = """
Учёт оборудования ведётся в разделе **«Активы»**. Этап актива меняется автоматически при движениях и работе с тикетами на ремонт.

## Этапы жизненного цикла

1. **Закуплен** — карточка создана без идентификатора актива.
2. **На складе** — указаны идентификатор и склад.
3. **В эксплуатации** — актив выдан сотруднику.
4. **В ремонте** — по активу открыт тикет на ремонт.
5. **Списан** — актив выведен из учёта.

## Движения актива

* **Выдача со склада** переводит актив в этап «В эксплуатации».
* **Возврат на склад** переводит актив обратно в «На складе».
* **Передача другому сотруднику** меняет держателя без смены этапа.
* **Перемещение** меняет место или подразделение без смены этапа.

## Регламент ремонта

Передача в ремонт оформляется не движением, а заявкой типа **«Тикет на ремонт»**.

1. Создайте тикет из карточки актива или раздела «Заявки».
2. Отправить в ремонт можно актив на этапе «На складе» или «В эксплуатации».
3. При закрытии ремонта заполните поле «Что ремонтировалось и что менялось» и выберите итог:
   * Вернуть в эксплуатацию.
   * Перевести на склад.
   * Списать.
"""
            },
            new
            {
                Title = "Настройка справочников, форм и правил эскалации (краткий обзор)",
                Category = "Общее о системе",
                Content = """
Администратор настраивает справочники, формы заявок и правила эскалации.

## Справочники

Системные справочники («Склады», «Места», «Подразделения») используются в карточках активов. Пользовательские справочники создаются для полей выбора в конструкторе форм.

## Конструктор форм

Для каждого типа заявки можно настроить обязательные поля, подсказки, значения по умолчанию, проверку ввода, видимость на портале и условную логику.

> Изменения формы применяются ко всем существующим заявкам этого типа.

## Эскалации

Эскалация запускается при нарушении времени решения или вручную исполнителем или автором, если это разрешено.

При срабатывании критичность повышается на один уровень, а назначенному руководителю отправляется внутреннее уведомление.
"""
            },
            new
            {
                Title = "Портал самообслуживания: инструкция для сотрудников",
                Category = "Общее о системе",
                Content = """
Портал предназначен для подачи заявок, отслеживания статусов, переписки и эскалации.

## Создание заявки

1. Авторизуйтесь в системе.
2. Нажмите «+ Создать заявку» и выберите доступный тип обращения.
3. Заполните тему, описание и критичность.
4. При необходимости прикрепите файлы.

## Отслеживание

В разделе «Мои заявки» доступны только обращения пользователя. Можно читать ответы инженера, отправлять сообщения и прикреплять файлы.

Для незакрытых заявок при включённой эскалации доступно действие «Повысить критичность и эскалировать».
"""
            },
            new
            {
                Title = "Чек-лист первичной настройки системы ITSM NC (для администратора)",
                Category = "Админам о системе",
                Content = """
Перед запуском сотрудников на портал администратор последовательно настраивает справочники, активы, Service Desk, формы и учётные записи.

## Рекомендуемый порядок запуска

1. Заполните справочники «Склады», «Места» и «Подразделения».
2. Настройте классы активов и их атрибуты.
3. Задайте критичность, статусы, переходы и SLA.
4. Настройте общие поля и поля каждого типа заявки.
5. Настройте ручную и автоматическую эскалацию.
6. Создайте пользователей и назначьте им департаменты и роли.
"""
            },
            new
            {
                Title = "Настройка Service Desk: критичность, статусы, SLA и права доступа",
                Category = "Админам о системе",
                Content = """
Раздел «Администрирование» содержит параметры очереди заявок, расчёта SLA и безопасности.

## Права и безопасность

* Настройка создания администраторами новых администраторов.
* Режим 2FA и льготный период.
* Политики паролей и блокировка учётных записей.

## Назначение и SLA

* Автоматическое назначение выбирает инженера с минимальной открытой очередью.
* Ручное назначение распределяет заявки администратором или руководителем.
* Статусы могут приостанавливать расчёт SLA.
* Типы заявок имеют нормативы реакции и решения для каждого уровня критичности.

## Критичность и права

Доступно до пяти уровней критичности. Отчёты могут быть доступны администраторам и руководителям отдельно.
"""
            },
            new
            {
                Title = "Конструктор форм и настройка правил эскалации",
                Category = "Админам о системе",
                Content = """
Разделы «Конструктор форм» и «Правила эскалации» адаптируют карточки заявок под процессы компании.

## Конструктор форм

1. Выберите тип заявки или общие поля.
2. Настройте встроенные и дополнительные поля.
3. Укажите обязательность, видимость автору, подсказку, проверку и справочник.
4. Установите условную логику и сохраните форму.

> Удаление поля удаляет его значения во всех существующих заявках этого типа.

## Эскалации

* Нарушение времени решения запускает автоматическую эскалацию.
* Ручная эскалация доступна инженеру ТП или автору на портале.
* Активный руководитель получает внутреннее уведомление.
"""
            },
            new
            {
                Title = "Управление пользователями, ролями и безопасностью (раздел «Пользователи»)",
                Category = "Админам о системе",
                Content = """
В разделе «Пользователи» администратор создаёт учётные записи и управляет правами.

## Создание и поиск

Найдите пользователя по ФИО, email или логину либо используйте фильтры по департаменту, роли и статусу.

## Роли

* **Владелец** — полный доступ и управление безопасностью тенанта.
* **Администратор** — настройка системы и управление пользователями.
* **Руководитель** — руководство поддержкой и получение уведомлений.
* **Инженер ТП** — работа с заявками и активами.
* **Пользователь портала** — создание заявок и переписка.

Для каждой учётной записи доступны назначение руководителя, смена роли, активация/деактивация, сброс 2FA и сброс пароля.
"""
            }
        };

        var tenantIds = await _db.Tenants.IgnoreQueryFilters()
            .Select(tenant => tenant.Id)
            .ToListAsync(ct);
        if (!tenantIds.Contains(0))
            tenantIds.Add(0);

        foreach (var tenantId in tenantIds)
        {
            foreach (var name in new[] { "Общее о системе", "Админам о системе" })
            {
                var exists = await _db.KnowledgeBaseCategories.IgnoreQueryFilters()
                    .AnyAsync(category => category.TenantId == tenantId && category.Name == name, ct);
                if (!exists)
                {
                    _db.KnowledgeBaseCategories.Add(new KnowledgeBaseCategory
                    {
                        TenantId = tenantId,
                        Name = name
                    });
                }
            }
        }

        foreach (var seed in articles)
        {
            var existing = await _db.KnowledgeBaseArticles.IgnoreQueryFilters()
                .FirstOrDefaultAsync(article => article.IsSystem && article.Title == seed.Title, ct);
            if (existing is null)
            {
                _db.KnowledgeBaseArticles.Add(new KnowledgeArticle
                {
                    Title = seed.Title,
                    Content = seed.Content,
                    Category = seed.Category,
                    TenantId = 0,
                    IsSystem = true,
                    IsPublished = true,
                    AuthorName = "Система"
                });
            }
            else
            {
                existing.Content = seed.Content;
                existing.Category = seed.Category;
                existing.IsPublished = true;
                existing.UpdatedAt = DateTimeOffset.UtcNow;
            }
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