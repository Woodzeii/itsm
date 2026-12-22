using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using itsm.Application.Common.Interfaces;
using itsm.Application.Common.Models;
using itsm.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace itsm.Tests;

[Collection(IntegrationTestCollection.Name)]
public class ServiceDeskSettingsApiTests
{
    private readonly CustomWebApplicationFactory _factory;

    static ServiceDeskSettingsApiTests()
    {
        Environment.SetEnvironmentVariable("Jwt__Key", CustomWebApplicationFactory.TestJwtKey);
        Environment.SetEnvironmentVariable("Jwt__Issuer", "itsm-api");
        Environment.SetEnvironmentVariable("Jwt__Audience", "itsm-client");
        Environment.SetEnvironmentVariable("Jwt__ExpiresMinutes", "60");

        Environment.SetEnvironmentVariable("POSTGRES_DB", "itsm_tests");
        Environment.SetEnvironmentVariable("POSTGRES_USER", "test");
        Environment.SetEnvironmentVariable("POSTGRES_PASSWORD", "test");
        Environment.SetEnvironmentVariable("POSTGRES_HOST", "localhost");
        Environment.SetEnvironmentVariable("POSTGRES_PORT", "5432");
    }

    public ServiceDeskSettingsApiTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task LoginLocksOnlyTheAffectedAccountAndExpiresOldPasswords()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ItsmDbContext>();
        var client = _factory.CreateClient();
        var account = new itsm.Domain.Entities.User
        {
            TenantId = 1, Username = $"policy{Guid.NewGuid():N}", Email = $"{Guid.NewGuid():N}@example.org",
            PasswordHash = scope.ServiceProvider.GetRequiredService<IPasswordHasher>().Hash("ValidPass123!"),
            PasswordChangedAt = DateTimeOffset.UtcNow.AddDays(-10), IsActive = true
        };
        var policy = await db.PasswordPolicies.SingleAsync(p => p.Id == 1);
        var previous = (policy.MaxFailedAttempts, policy.ExpirationDays);
        policy.MaxFailedAttempts = 2;
        policy.ExpirationDays = 5;
        var portalRole = await db.SystemRoles.SingleAsync(role => role.Code == "portal_user");
        account.RoleMappings.Add(new itsm.Domain.Entities.UserRoleMapping { RoleId = portalRole.Id });
        account.IsTwoFactorEnabled = true;
        account.TwoFaSecret = "test-secret";
        db.Users.Add(account);
        await db.SaveChangesAsync();
        try
        {
            async Task<HttpResponseMessage> Attempt(string password)
            {
                var response = await client.PostAsJsonAsync("/api/auth/login", new { account.Username, password });
                await db.Entry(account).ReloadAsync();
                return response;
            }
            var failure = await Attempt("wrong");
            failure.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await failure.Content.ReadAsStringAsync()).Should().Contain("временно заблокирован");
            account.FailedLoginAttempts.Should().Be(1);
            (await Attempt("wrong")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            account.LockedUntil.Should().BeAfter(DateTimeOffset.UtcNow);
            (await Attempt("ValidPass123!")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            account.FailedLoginAttempts.Should().Be(2);
            account.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();

            var login = (await (await Attempt("ValidPass123!")).Content.ReadFromJsonAsync<LoginResponse>())!;
            account.FailedLoginAttempts.Should().Be(0);

            Task<HttpResponseMessage> Verify(string code) =>
                client.PostAsJsonAsync("/api/auth/verify-2fa", new { login.ChallengeId, code });
            var wrongCode = await Verify("000000");
            wrongCode.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await wrongCode.Content.ReadAsStringAsync()).Should().Contain("Осталось попыток до блокировки: 1");
            (await Attempt("ValidPass123!")).EnsureSuccessStatusCode();
            account.FailedLoginAttempts.Should().Be(1);
            ((int)(await Verify("000000")).StatusCode).Should().Be(423);
            ((int)(await Verify(CustomWebApplicationFactory.ValidCode)).StatusCode).Should().Be(423);

            policy.MaxFailedAttempts = 0;
            await db.SaveChangesAsync();
            var verification = await Verify(CustomWebApplicationFactory.ValidCode);
            verification.EnsureSuccessStatusCode();
            var token = (await verification.Content.ReadFromJsonAsync<VerifyTwoFactorResponse>())!;
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
            var session = await client.GetFromJsonAsync<SessionResponse>("/api/auth/session");
            session!.MustChangePassword.Should().BeTrue();

            policy.ExpirationDays = null;
            await db.SaveChangesAsync();
            session = await client.GetFromJsonAsync<SessionResponse>("/api/auth/session");
            session!.MustChangePassword.Should().BeFalse();
        }
        finally
        {
            (policy.MaxFailedAttempts, policy.ExpirationDays) = previous;
            db.Users.Remove(account);
            await db.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task AccountSecurityReturnsPasswordErrorsWithoutInvalidatingTheSession()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ItsmDbContext>();
        var policy = await db.PasswordPolicies.SingleAsync(p => p.Id == 1);
        var previous = (policy.MinLength, policy.RequireUppercase, policy.RequireSpecial);
        var client = CreateClient("a.anna", "portal_user");
        try
        {
            policy.MinLength = 12;
            policy.RequireUppercase = true;
            policy.RequireSpecial = true;
            await db.SaveChangesAsync();
            var requirements = await client.GetFromJsonAsync<PasswordRequirementsResponse>("/api/auth/password-requirements");
            requirements!.MinLength.Should().Be(12);

            policy.MinLength = 8;
            policy.RequireUppercase = false;
            policy.RequireSpecial = false;
            await db.SaveChangesAsync();
            requirements = await client.GetFromJsonAsync<PasswordRequirementsResponse>("/api/auth/password-requirements");
            requirements!.MinLength.Should().Be(8);
            requirements.RequireUppercase.Should().BeFalse();
            requirements.RequireSpecial.Should().BeFalse();

            (await client.PostAsJsonAsync("/api/auth/2fa/disable", new { password = "wrong" }))
                .StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await client.PostAsJsonAsync("/api/auth/change-password",
                new { currentPassword = "wrong", newPassword = "testpass123" }))
                .StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await client.GetAsync("/api/auth/session")).EnsureSuccessStatusCode();
        }
        finally
        {
            (policy.MinLength, policy.RequireUppercase, policy.RequireSpecial) = previous;
            await db.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task ReportAccessAppliesToSummaryDetailAndExport()
    {
        var owner = CreateClient("tenant.owner", "tenant_owner");
        var admin = CreateClient("admin", "admin");
        var previous = await owner.GetFromJsonAsync<ServiceDeskSettingsDto>("/api/service-desk-settings");
        try
        {
            var change = new { reportAccessRoles = new[] { "manager" } };
            (await owner.PutAsJsonAsync("/api/service-desk-settings", change)).EnsureSuccessStatusCode();
            (await admin.GetAsync("/api/reports")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await admin.GetAsync("/api/reports/tickets-status")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await admin.GetAsync("/api/reports/tickets-status/export.csv")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await admin.PutAsJsonAsync("/api/service-desk-settings", new { reportAccessRoles = new[] { "admin" } }))
                .StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await owner.GetAsync("/api/reports")).EnsureSuccessStatusCode();
        }
        finally
        {
            (await owner.PutAsJsonAsync("/api/service-desk-settings", new { previous!.ReportAccessRoles })).EnsureSuccessStatusCode();
        }
    }

    [Fact]
    public async Task AdminCannotChangeAdminCreationPolicyButOwnerCan()
    {
        var owner = CreateClient("tenant.owner", "tenant_owner");
        var admin = CreateClient("admin", "admin");

        try
        {
            var ownerResponse = await owner.PutAsJsonAsync("/api/service-desk-settings", new
            {
                allowAdminsCreateAdmins = false
            });
            ownerResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            (await ownerResponse.Content.ReadFromJsonAsync<ServiceDeskSettingsDto>())!
                .AllowAdminsCreateAdmins.Should().BeFalse();

            var adminResponse = await admin.PutAsJsonAsync("/api/service-desk-settings", new
            {
                allowAdminsCreateAdmins = true
            });
            adminResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
        finally
        {
            await owner.PutAsJsonAsync("/api/service-desk-settings", new { allowAdminsCreateAdmins = true });
        }
    }

    [Fact]
    public async Task PortalUserCanReadPortalSlaVisibilityButNotInternalSlaSettings()
    {
        var portalUser = CreateClient("a.anna", "portal_user");

        var visibilityResponse = await portalUser.GetAsync("/api/sla-settings/portal-visibility");
        visibilityResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var internalSettingsResponse = await portalUser.GetAsync("/api/sla-settings");
        internalSettingsResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var updateVisibilityResponse = await portalUser.PutAsJsonAsync(
            "/api/sla-settings/portal-visibility",
            new { showReactionTime = false, showResolutionTime = false });
        updateVisibilityResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task PasswordPolicyMinimumLengthBelowEightIsRejected()
    {
        var owner = CreateClient("tenant.owner", "tenant_owner");

        var invalid = await owner.PutAsJsonAsync("/api/security-settings", new
        {
            minLength = 7,
            requireDigit = true,
            requireUppercase = false,
            requireLowercase = true,
            requireSpecial = false,
            expirationDays = (int?)null,
            maxFailedAttempts = 5,
            lockoutMinutes = 15
        });
        invalid.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var valid = await owner.PutAsJsonAsync("/api/security-settings", new
        {
            minLength = 8,
            requireDigit = true,
            requireUppercase = false,
            requireLowercase = true,
            requireSpecial = false,
            expirationDays = (int?)null,
            maxFailedAttempts = 5,
            lockoutMinutes = 15
        });
        valid.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task CriticalityLimitIsEnforcedAtFiveLevels()
    {
        var admin = CreateClient("admin", "admin");
        var createdIds = new List<int>();

        try
        {
            var existing = await admin.GetFromJsonAsync<List<CriticalityLevelDto>>("/api/criticality-levels");
            existing.Should().NotBeNull();
            var needed = Math.Max(0, 5 - existing!.Count(level => level.IsActive));
            for (var index = 0; index < needed; index++)
            {
                var response = await admin.PostAsJsonAsync("/api/criticality-levels", new
                {
                    code = $"test_{Guid.NewGuid():N}"[..16],
                    name = $"Тестовый уровень {Guid.NewGuid():N}"[..24],
                    sortOrder = 100 + index
                });
                response.StatusCode.Should().Be(HttpStatusCode.Created);
                var created = await response.Content.ReadFromJsonAsync<CriticalityLevelDto>();
                createdIds.Add(created!.Id);
            }

            var overflow = await admin.PostAsJsonAsync("/api/criticality-levels", new
            {
                code = $"overflow_{Guid.NewGuid():N}"[..20],
                name = $"Лишний уровень {Guid.NewGuid():N}"[..24],
                sortOrder = 200
            });
            overflow.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }
        finally
        {
            foreach (var id in createdIds)
                await admin.DeleteAsync($"/api/criticality-levels/{id}");
        }
    }

    [Fact]
    public async Task TicketTypeCanBeCreatedRenamedAndDeleted()
    {
        var admin = CreateClient("admin", "admin");
        var suffix = Guid.NewGuid().ToString("N")[..8];
        int? typeId = null;

        try
        {
            var created = await admin.PostAsJsonAsync("/api/ticket-types", new
            {
                code = $"api_test_{suffix}",
                name = $"API тест {suffix}",
                isPortalAvailable = true,
                isSlaEnabled = true
            });
            created.StatusCode.Should().Be(HttpStatusCode.Created);
            var type = await created.Content.ReadFromJsonAsync<TicketTypeDto>();
            typeId = type!.Id;

            var renamed = await admin.PutAsJsonAsync($"/api/ticket-types/{typeId}", new
            {
                name = $"API тест обновлён {suffix}",
                isPortalAvailable = false,
                isSlaEnabled = false
            });
            renamed.StatusCode.Should().Be(HttpStatusCode.OK);

            var deleted = await admin.DeleteAsync($"/api/ticket-types/{typeId}");
            deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);
            var settings = await admin.GetFromJsonAsync<ServiceDeskSettingsDto>("/api/service-desk-settings");
            settings!.TicketTypes.Should().NotContain(t => t.Id == type.Id);
            var archived = settings.ArchivedTicketTypes.Single(t => t.Id == type.Id);
            var restored = await admin.PutAsJsonAsync("/api/service-desk-settings", new
            {
                ticketTypes = settings.TicketTypes.Append(archived)
                    .Select(t => new { t.Id, t.Name, t.IsSlaEnabled, t.IsPortalAvailable })
            });
            restored.EnsureSuccessStatusCode();
            var updated = await restored.Content.ReadFromJsonAsync<ServiceDeskSettingsDto>();
            updated!.ArchivedTicketTypes.Should().NotContain(t => t.Id == type.Id);
            updated.TicketTypes.Single(t => t.Id == type.Id).SlaValues.Should().BeEquivalentTo(archived.SlaValues);
        }
        finally
        {
            if (typeId is int id)
                await admin.DeleteAsync($"/api/ticket-types/{id}");
        }
    }

    [Fact]
    public async Task ScheduleSupportsBreaksAndWorkingWeekendsAndRejectsOverlap()
    {
        var admin = CreateClient("admin", "admin");
        const string url = "/api/service-desk-settings";
        var before = await admin.GetFromJsonAsync<ServiceDeskSettingsDto>(url);
        var calendar = new WorkCalendarDto("Asia/Yekaterinburg", new()
        {
            ["Пн"] = [new("09:00", "12:00"), new("13:00", "17:00")]
        }, [new(new DateOnly(2032, 1, 3), [new("10:00", "14:00")])]);
        try
        {
            (await admin.PutAsJsonAsync(url, new { calendar })).EnsureSuccessStatusCode();
            var saved = (await admin.GetFromJsonAsync<ServiceDeskSettingsDto>(url))!.Calendar!;
            saved.TimeZone.Should().Be(calendar.TimeZone);
            saved.Week["Пн"].Should().BeEquivalentTo(calendar.Week["Пн"]);
            saved.Exceptions.Should().BeEquivalentTo(calendar.Exceptions);
            (await admin.PutAsJsonAsync(url, new { slaMode = "working-hours" })).EnsureSuccessStatusCode();
            var preview = await admin.GetFromJsonAsync<System.Text.Json.JsonElement>(
                url + "/sla-preview?start=2032-01-03T08:30:00Z&reaction=30&resolution=120");
            preview.GetProperty("respondBy").GetDateTimeOffset().Should().Be(DateTimeOffset.Parse("2032-01-03T09:00:00Z"));
            preview.GetProperty("resolveBy").GetDateTimeOffset().Should().Be(DateTimeOffset.Parse("2032-01-05T06:00:00Z"));
            calendar.Week["Пн"][1] = new("11:00", "13:00");
            (await admin.PutAsJsonAsync(url, new { calendar })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
        finally
        {
            (await admin.PutAsJsonAsync(url, new { before!.Calendar, before.SlaMode })).EnsureSuccessStatusCode();
        }
    }

    [Fact]
    public async Task OnlyOwnerCanRestrictQueueAccessAndOwnerKeepsAccess()
    {
        var admin = CreateClient("admin", "admin");
        var owner = CreateClient("tenant.owner", "tenant_owner");
        const string url = "/api/service-desk-settings";
        var before = await owner.GetFromJsonAsync<ServiceDeskSettingsDto>(url);
        var body = new { disabledDeskPermissions = new[] { "queue.admin", "assign.admin" } };
        try
        {
            (await admin.PutAsJsonAsync(url, body)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await owner.PutAsJsonAsync(url, body)).EnsureSuccessStatusCode();
            (await admin.GetAsync("/api/tickets")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await admin.PostAsJsonAsync("/api/tickets/missing/escalation/accept", new { assigneeId = 42 }))
                .StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await admin.PostAsJsonAsync("/api/tickets/missing/escalation/accept", new { }))
                .StatusCode.Should().Be(HttpStatusCode.NotFound);
            var history = await owner.GetFromJsonAsync<AuditLogEntryDto[]>("/api/admin/audit-log");
            history!.Should().Contain(entry => entry.EntityId == 1 && entry.UserId != null &&
                entry.NewValues != null && entry.NewValues.Contains("queue.admin"));
            (await CreateClient("a.anna", "portal_user").GetAsync("/api/admin/audit-log"))
                .StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await owner.GetAsync("/api/tickets")).EnsureSuccessStatusCode();
        }
        finally
        {
            (await owner.PutAsJsonAsync(url, new { before!.DisabledDeskPermissions })).EnsureSuccessStatusCode();
        }
    }

    private HttpClient CreateClient(string username, params string[] roles)
    {
        var client = _factory.CreateClient();
        using var scope = _factory.Services.CreateScope();
        var jwt = scope.ServiceProvider.GetRequiredService<IJwtService>();
        var db = scope.ServiceProvider.GetRequiredService<ItsmDbContext>();

        var user = db.Users.IgnoreQueryFilters().First(item => item.Username == username);
        var token = jwt.GenerateToken(user.Id, user.Username, user.Email, user.TenantId ?? 1, roles);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }
}
