using FluentAssertions;
using itsm.Application.Common.Interfaces;
using itsm.Application.Common.Models;
using itsm.Domain.Constants;
using itsm.Domain.Entities;
using itsm.Infrastructure.Persistence;
using itsm.Infrastructure.Persistence.Services;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace itsm.Tests.UnitTests.Infrastructure;

public class TenantServiceTests
{
    private static (TenantService service, ItsmDbContext db) Create()
    {
        var options = new DbContextOptionsBuilder<ItsmDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var tenantContext = new TenantContext();
        tenantContext.SetCurrentTenantId(1);
        var db = new ItsmDbContext(options, tenantContext);
        db.Database.EnsureCreated();

        var passwordHasher = new Mock<IPasswordHasher>();
        passwordHasher.Setup(hasher => hasher.Hash(It.IsAny<string>()))
            .Returns<string>(password => $"hashed:{password}");

        return (new TenantService(db, passwordHasher.Object), db);
    }

    [Fact]
    public async Task Create_CreatesTenantAndVerifiedOwnerWithHashedPassword()
    {
        var (service, db) = Create();

        var tenant = await service.CreateAsync(new CreateTenantRequest
        {
            Name = "Example Company",
            FirstAdminLogin = "company.admin",
            FirstAdminEmail = "admin@example.test",
            FirstAdminFullName = "Company Administrator",
            FirstAdminPassword = "Passw0rd1"
        });

        tenant.Code.Should().Be("example-company");
        tenant.CurrentUserCount.Should().Be(1);

        var admin = await db.Users.IgnoreQueryFilters()
            .Include(user => user.RoleMappings)
            .ThenInclude(mapping => mapping.Role)
            .SingleAsync(user => user.TenantId == tenant.Id);
        admin.Username.Should().Be("company.admin");
        admin.Email.Should().Be("admin@example.test");
        admin.FullName.Should().Be("Company Administrator");
        admin.Status.Should().Be(UserStatuses.Verified);
        admin.IsActive.Should().BeTrue();
        admin.PasswordHash.Should().Be("hashed:Passw0rd1");
        admin.RoleMappings.Select(mapping => mapping.Role.Code).Should().Contain("tenant_owner")
            .And.NotContain("admin");

        var dictionaries = await db.Dictionaries.IgnoreQueryFilters()
            .Where(dictionary => dictionary.TenantId == tenant.Id)
            .Include(dictionary => dictionary.Values)
            .OrderBy(dictionary => dictionary.Code)
            .ToListAsync();
        dictionaries.Select(dictionary => new { dictionary.Code, dictionary.Name, dictionary.IsSystem })
            .Should().BeEquivalentTo(new[]
            {
                new { Code = "departments", Name = "Подразделения", IsSystem = true },
                new { Code = "locations", Name = "Места", IsSystem = true },
                new { Code = "warehouses", Name = "Склады", IsSystem = true }
            });
        dictionaries.SelectMany(dictionary => dictionary.Values.Select(value => new { dictionary.Code, value.Name }))
            .Should().BeEquivalentTo(new[]
            {
                new { Code = "departments", Name = "Департамент IT" },
                new { Code = "locations", Name = "Головной офис" },
                new { Code = "warehouses", Name = "Основной склад" }
            });
    }

    [Fact]
    public async Task SeedAllTenants_AddsMissingDefaultsIdempotently()
    {
        var (_, db) = Create();

        await SystemDictionarySeeder.SeedAllTenantsAsync(db);
        await SystemDictionarySeeder.SeedAllTenantsAsync(db);

        var dictionaries = await db.Dictionaries.IgnoreQueryFilters()
            .Where(dictionary => dictionary.TenantId == 1)
            .Include(dictionary => dictionary.Values)
            .ToListAsync();
        dictionaries.Should().HaveCount(3);
        dictionaries.SelectMany(dictionary => dictionary.Values)
            .Count(value => value.Name == "Головной офис").Should().Be(1);
        dictionaries.SelectMany(dictionary => dictionary.Values)
            .Count(value => value.Name == "Департамент IT").Should().Be(1);
    }

    [Fact]
    public async Task ResetOwnerPassword_GeneratesOneTimePasswordAndRequiresChangeAtNextLogin()
    {
        var (service, db) = Create();
        var tenant = await service.CreateAsync(new CreateTenantRequest
        {
            Name = "Example Company",
            FirstAdminLogin = "company.admin",
            FirstAdminEmail = "admin@example.test",
            FirstAdminFullName = "Company Administrator",
            FirstAdminPassword = "Passw0rd1"
        });

        var reset = await service.ResetOwnerPasswordAsync(tenant.Id);

        reset.Should().NotBeNull();
        reset!.TemporaryPassword.Should().HaveLength(24);
        var owner = await db.Users.IgnoreQueryFilters().SingleAsync(user => user.Id == reset.OwnerUserId);
        owner.PasswordHash.Should().Be($"hashed:{reset.TemporaryPassword}");
        owner.PasswordHash.Should().NotBe(reset.TemporaryPassword);
        owner.MustChangePassword.Should().BeTrue();
    }

    [Fact]
    public async Task ResetOwnerMfa_ClearsExistingCredentialsAndRequiresSetupAtNextLogin()
    {
        var (service, db) = Create();
        var tenant = await service.CreateAsync(new CreateTenantRequest
        {
            Name = "Example Company",
            FirstAdminLogin = "company.admin",
            FirstAdminEmail = "admin@example.test",
            FirstAdminFullName = "Company Administrator",
            FirstAdminPassword = "Passw0rd1"
        });
        var owner = await db.Users.IgnoreQueryFilters()
            .SingleAsync(user => user.TenantId == tenant.Id);
        owner.TwoFaSecret = "old-secret";
        owner.IsTwoFactorEnabled = true;
        owner.TwoFactorEnabledAt = DateTimeOffset.UtcNow;
        owner.RecoveryCodesJson = "[\"hashed-code\"]";
        await db.SaveChangesAsync();

        var reset = await service.ResetOwnerMfaAsync(tenant.Id);

        reset.Should().BeTrue();
        owner.TwoFaSecret.Should().BeNull();
        owner.IsTwoFactorEnabled.Should().BeFalse();
        owner.TwoFactorEnabledAt.Should().BeNull();
        owner.RecoveryCodesJson.Should().BeNull();
        owner.MustConfigureTwoFactor.Should().BeTrue();
    }

    [Fact]
    public async Task Create_SeedsDefaultTicketTypesAndInitialStatusForNewTenant()
    {
        var (service, db) = Create();
        var tenant = await service.CreateAsync(new CreateTenantRequest
        {
            Name = "Example Company",
            FirstAdminLogin = "company.admin",
            FirstAdminEmail = "admin@example.test",
            FirstAdminFullName = "Company Administrator",
            FirstAdminPassword = "Passw0rd1"
        });

        db.SetTenantId(tenant.Id);
        var types = await db.TicketTypes
            .OrderBy(type => type.Code)
            .Select(type => new { type.Code, type.Name, type.IsPortalAvailable, type.IsBuiltIn })
            .ToListAsync();
        var criticalities = await db.CriticalityLevels
            .OrderBy(level => level.Code)
            .Select(level => level.Code)
            .ToListAsync();
        var slaValues = await db.SlaValues
            .Include(value => value.TicketType)
            .Include(value => value.CriticalityLevel)
            .Include(value => value.SlaPolicy)
            .ToListAsync();
        var statuses = await db.TicketStatuses.OrderBy(item => item.SortOrder).ToArrayAsync();

        types.Should().BeEquivalentTo(new[]
        {
            new { Code = "access", Name = "Запрос на доступ", IsPortalAvailable = true, IsBuiltIn = false },
            new { Code = "change", Name = "Изменение", IsPortalAvailable = true, IsBuiltIn = false },
            new { Code = "incident", Name = "Инцидент", IsPortalAvailable = true, IsBuiltIn = false },
            new { Code = "repair", Name = "Тикет на ремонт", IsPortalAvailable = false, IsBuiltIn = true },
            new { Code = "service_request", Name = "Запрос на обслуживание", IsPortalAvailable = true, IsBuiltIn = false }
        });
        criticalities.Should().BeEquivalentTo("high", "low", "medium");
        slaValues.Should().HaveCount(15);
        slaValues.Select(value => value.TicketType.Code).Distinct()
            .Should().BeEquivalentTo("incident", "service_request", "change", "access", "repair");
        slaValues.Select(value => value.CriticalityLevel.Code).Distinct()
            .Should().BeEquivalentTo("low", "medium", "high");
        slaValues.Should().OnlyContain(value =>
            value.ReactionTimeMinutes == 60
            && value.ResolutionTimeMinutes == 240
            && value.SlaPolicy != null
            && value.SlaPolicy.ScheduleType == "24x7"
            && value.SlaPolicy.ReactionTimeMinutes == 60
            && value.SlaPolicy.ResolutionTimeMinutes == 240);
        statuses.Select(status => status.Code).Should().Equal("new", "pending", "in_progress", "review", "closed");
        statuses.Select(status => status.Name).Should().Equal(
            "Открыта",
            "Ожидает выполнения",
            "В работе",
            "Проверка",
            "Закрыта");
        var statusIds = statuses.Select(status => status.Id).ToHashSet();
        var statusTransitions = await db.TicketStatusTransitions
            .Where(transition => statusIds.Contains(transition.FromStatusId)
                && statusIds.Contains(transition.ToStatusId))
            .ToArrayAsync();
        statusTransitions.Should().HaveCount(4);
        statusTransitions.Should().OnlyContain(transition =>
            statuses.Single(status => status.Id == transition.ToStatusId).SortOrder
            == statuses.Single(status => status.Id == transition.FromStatusId).SortOrder + 1);
    }

    [Fact]
    public async Task UpdateSettings_AllowsOwnerToToggleAdminCreationPolicy()
    {
        var (service, _) = Create();

        var settings = await service.UpdateSettingsAsync(1, new UpdateTenantSettingsRequest
        {
            AllowAdminsCreateAdmins = false
        });

        settings.Should().NotBeNull();
        settings!.AllowAdminsCreateAdmins.Should().BeFalse();

        var reloaded = await service.GetSettingsAsync(1);
        reloaded.Should().NotBeNull();
        reloaded!.AllowAdminsCreateAdmins.Should().BeFalse();
    }

    [Fact]
    public async Task Delete_RejectsUsersOutsideCurrentTenantFilter()
    {
        var (service, db) = Create();
        var tenant = new Tenant { Id = 2, Code = "other", Name = "Other Tenant" };
        db.Tenants.Add(tenant);
        db.Users.Add(new User
        {
            TenantId = tenant.Id,
            Username = "other.admin",
            Email = "admin@other.test",
            Tenant = tenant
        });
        await db.SaveChangesAsync();

        var act = () => service.DeleteAsync(tenant.Id);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*Нельзя удалить тенант с пользователями*");
    }

    [Fact]
    public async Task Create_RejectsDuplicateNormalizedTenantCode()
    {
        var (service, _) = Create();
        await service.CreateAsync(new CreateTenantRequest
        {
            Name = "Example Company",
            FirstAdminLogin = "first.admin",
            FirstAdminEmail = "first@example.test",
            FirstAdminFullName = "First Admin",
            FirstAdminPassword = "Passw0rd1"
        });

        var act = () => service.CreateAsync(new CreateTenantRequest
        {
            Name = "Example_Company",
            FirstAdminLogin = "second.admin",
            FirstAdminEmail = "second@example.test",
            FirstAdminFullName = "Second Admin",
            FirstAdminPassword = "Passw0rd1"
        });

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*уже существует*");
    }

    [Fact]
    public async Task GetAll_ReportsActualActiveUsersPerTenantInsteadOfStoredCounter()
    {
        var (service, db) = Create();
        var defaultTenant = await db.Tenants.SingleAsync(tenant => tenant.Id == 1);
        defaultTenant.CurrentUserCount = 0;
        var secondTenant = new Tenant { Code = "second", Name = "Second Tenant" };
        db.Tenants.Add(secondTenant);

        var seededUsers = new List<User>();
        for (var index = 0; index < 7; index++)
        {
            seededUsers.Add(new User
            {
                Username = $"seed.user.{index}",
                Email = $"seed.user.{index}@example.test",
                TenantId = defaultTenant.Id,
                IsActive = true
            });
        }

        db.Users.AddRange(seededUsers);
        db.Users.Add(new User
        {
            Username = "second.tenant.user",
            Email = "second@example.test",
            TenantId = secondTenant.Id,
            IsActive = true
        });
        db.Users.Add(new User
        {
            Username = "inactive.seed.user",
            Email = "inactive@example.test",
            TenantId = defaultTenant.Id,
            IsActive = false
        });
        var tenantOwnerRoleId = await db.SystemRoles
            .Where(role => role.Code == "tenant_owner")
            .Select(role => role.Id)
            .SingleAsync();
        seededUsers[0].CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-1);
        seededUsers[0].RoleMappings.Add(new UserRoleMapping { RoleId = tenantOwnerRoleId });
        await db.SaveChangesAsync();

        db.Assets.Add(new Asset
        {
            TenantId = defaultTenant.Id,
            InventoryNumber = "seed-asset-1",
            Name = "Seeded Asset"
        });
        var ticket = new Ticket
        {
            TenantId = defaultTenant.Id,
            Title = "Seeded Ticket",
            TypeId = 1,
            StatusId = 1,
            CreatorId = seededUsers[0].Id
        };
        var message = new TicketMessage
        {
            Ticket = ticket,
            AuthorId = seededUsers[0].Id,
            MessageBody = "Seeded attachment"
        };
        message.Attachments.Add(new Attachment
        {
            FileName = "seed.txt",
            FilePath = "seed.txt",
            ContentType = "text/plain",
            SizeBytes = 123,
            UploadedById = seededUsers[0].Id,
            UploadedBy = seededUsers[0]
        });
        db.Tickets.Add(ticket);
        db.TicketMessages.Add(message);
        await db.SaveChangesAsync();

        var tenants = await service.GetAllAsync();

        var defaultTenantDto = tenants.Single(tenant => tenant.Id == defaultTenant.Id);
        defaultTenantDto.CurrentUserCount.Should().Be(7);
        defaultTenantDto.CurrentAssetCount.Should().Be(1);
        defaultTenantDto.CurrentTicketCount.Should().Be(1);
        defaultTenantDto.FirstAdmin.Should().Be(new TenantAdminContactDto(
            seededUsers[0].Id,
            seededUsers[0].Username,
            seededUsers[0].FullName,
            seededUsers[0].Email,
            "tenant_owner",
            true,
            false,
            false));
        tenants.Single(tenant => tenant.Id == secondTenant.Id).CurrentUserCount.Should().Be(1);

        var otherTenantDetails = await service.GetByIdAsync(secondTenant.Id);
        otherTenantDetails.Should().NotBeNull();
        otherTenantDetails!.Id.Should().Be(secondTenant.Id);
        otherTenantDetails.CurrentUserCount.Should().Be(1);
        otherTenantDetails.FirstAdmin.Should().BeNull();
    }

    [Fact]
    public async Task GetById_ReturnsTicketUserSecurityAndActivityAggregates()
    {
        var (service, db) = Create();
        var tenant = await service.CreateAsync(new CreateTenantRequest
        {
            Name = "Metrics Company",
            FirstAdminLogin = "metrics.admin",
            FirstAdminEmail = "metrics@example.test",
            FirstAdminFullName = "Metrics Administrator",
            FirstAdminPassword = "Passw0rd1"
        });
        var now = DateTimeOffset.UtcNow;
        var owner = await db.Users.IgnoreQueryFilters()
            .SingleAsync(user => user.TenantId == tenant.Id);
        owner.CreatedAt = now.AddDays(-40);
        db.Users.AddRange(
            new User
            {
                TenantId = tenant.Id,
                Username = "mfa.user",
                Email = "mfa@example.test",
                IsActive = true,
                IsTwoFactorEnabled = true,
                LockedUntil = now.AddHours(1),
                CreatedAt = now.AddDays(-20)
            },
            new User
            {
                TenantId = tenant.Id,
                Username = "inactive.user",
                Email = "inactive@example.test",
                IsActive = false,
                Status = UserStatuses.Blocked,
                CreatedAt = now.AddDays(-3)
            });

        var statusIds = await db.TicketStatuses.IgnoreQueryFilters()
            .Where(status => status.TenantId == tenant.Id)
            .ToDictionaryAsync(status => status.Code!, status => status.Id);
        var typeId = await db.TicketTypes.IgnoreQueryFilters()
            .Where(type => type.TenantId == tenant.Id)
            .Select(type => type.Id)
            .FirstAsync();
        db.Tickets.AddRange(
            new Ticket
            {
                TenantId = tenant.Id,
                Title = "Recent open ticket",
                TypeId = typeId,
                StatusId = statusIds["in_progress"],
                CreatorId = owner.Id,
                CreatedAt = now.AddDays(-2),
                UpdatedAt = now.AddMinutes(-1),
                SlaResolutionDeadline = now.AddHours(-2)
            },
            new Ticket
            {
                TenantId = tenant.Id,
                Title = "Closed ticket",
                TypeId = typeId,
                StatusId = statusIds["closed"],
                CreatorId = owner.Id,
                CreatedAt = now.AddDays(-10),
                UpdatedAt = now.AddDays(-9)
            });
        db.Assets.Add(new Asset
        {
            TenantId = tenant.Id,
            InventoryNumber = "metrics-asset",
            Name = "Metrics Asset",
            CreatedAt = now.AddDays(-2)
        });
        await db.SaveChangesAsync();

        var result = await service.GetByIdAsync(tenant.Id);

        result.Should().NotBeNull();
        result!.CurrentUserCount.Should().Be(2);
        result.InactiveUserCount.Should().Be(1);
        result.BlockedUserCount.Should().Be(1);
        result.LockedActiveUserCount.Should().Be(1);
        result.ActiveUsersWithMfa.Should().Be(1);
        result.MfaCoveragePercentage.Should().Be(50);
        result.CurrentTicketCount.Should().Be(2);
        result.OpenTicketCount.Should().Be(1);
        result.ClosedTicketCount.Should().Be(1);
        result.OverdueSlaTicketCount.Should().Be(1);
        result.TicketsCreatedLast7Days.Should().Be(1);
        result.TicketsCreatedLast30Days.Should().Be(2);
        result.LastActivityAt.Should().BeCloseTo(now.AddMinutes(-1), TimeSpan.FromSeconds(1));
        result.TicketStatusCounts.Should().Contain(status =>
            status.Code == "in_progress" && status.Count == 1);
        result.TicketStatusCounts.Should().Contain(status =>
            status.Code == "closed" && status.Count == 1);
    }

    [Fact]
    public async Task Update_StartsSevenDayGracePeriodWhenUserLimitIsLoweredBelowCurrentUsage()
    {
        var (service, db) = Create();
        var tenant = await db.Tenants.SingleAsync(item => item.Id == 1);
        tenant.MaxUsers = 5;
        db.Users.AddRange(Enumerable.Range(0, 3).Select(index => new User
        {
            TenantId = tenant.Id,
            Username = $"quota.user.{index}",
            Email = $"quota.user.{index}@example.test",
            IsActive = true
        }));
        await db.SaveChangesAsync();

        await service.UpdateAsync(tenant.Id, new UpdateTenantRequest { MaxUsers = 2 });
        var quota = await service.GetUserQuotaAsync(tenant.Id);

        quota.Should().NotBeNull();
        quota!.ActiveUserCount.Should().Be(3);
        quota.MaxUsers.Should().Be(2);
        quota.UsersOverLimit.Should().Be(1);
        quota.GraceEndsAt.Should().BeAfter(DateTimeOffset.UtcNow.AddDays(6));
        quota.GraceEndsAt.Should().BeBefore(DateTimeOffset.UtcNow.AddDays(8));
    }

    [Fact]
    public async Task EnforceExpiredUserLimits_DeactivatesEligibleUsersButProtectsAdminAndOwner()
    {
        var (service, db) = Create();
        var tenant = await db.Tenants.SingleAsync(item => item.Id == 1);
        tenant.MaxUsers = 2;
        tenant.UserLimitGraceEndsAt = DateTimeOffset.UtcNow.AddMinutes(-1);
        db.Users.AddRange(Enumerable.Range(0, 3).Select(index => new User
        {
            TenantId = tenant.Id,
            Username = $"eligible.user.{index}",
            Email = $"eligible.user.{index}@example.test",
            IsActive = true
        }));
        var admin = new User
        {
            TenantId = tenant.Id,
            Username = "quota.admin",
            Email = "quota.admin@example.test",
            IsActive = true
        };
        admin.RoleMappings.Add(new UserRoleMapping { RoleId = 2 });
        var owner = new User
        {
            TenantId = tenant.Id,
            Username = "quota.owner",
            Email = "quota.owner@example.test",
            IsActive = true
        };
        owner.RoleMappings.Add(new UserRoleMapping { RoleId = 6 });
        db.Users.AddRange(admin, owner);
        await db.SaveChangesAsync();

        await service.EnforceExpiredUserLimitsAsync();

        var activeUsers = await db.Users.IgnoreQueryFilters()
            .Where(user => user.TenantId == tenant.Id && user.IsActive)
            .ToListAsync();
        activeUsers.Should().HaveCount(2);
        activeUsers.Should().Contain(user => user.Id == admin.Id);
        activeUsers.Should().Contain(user => user.Id == owner.Id);
        (await db.AuditLogs.CountAsync(log => log.Action == "user_auto_deactivated_quota")).Should().Be(3);
        tenant.UserLimitGraceEndsAt.Should().BeNull();
    }
}
