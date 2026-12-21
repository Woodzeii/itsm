using System.Security.Claims;
using System.Text.Json;
using itsm.Domain.Entities;
using itsm.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace itsm.WebApi;

public sealed class DeskAuditFilter(ItsmDbContext db) : IAsyncActionFilter
{
    public const string Entity = "ServiceDeskConfiguration";
    private static readonly HashSet<string> TenantFields =
    [
        nameof(Tenant.SlaEnabled), nameof(Tenant.SlaMode), nameof(Tenant.ReportAccessRoles),
        nameof(Tenant.DisabledDeskPermissions), nameof(Tenant.PortalSlaReactionVisible),
        nameof(Tenant.PortalSlaResolutionVisible), nameof(Tenant.AllowAdminsCreateAdmins),
        nameof(Tenant.TwoFactorMode), nameof(Tenant.TwoFactorGraceDays)
    ];

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var user = context.HttpContext.User;
        if (HttpMethods.IsGet(context.HttpContext.Request.Method)
            || !(user.IsInRole("tenant_owner") || user.IsInRole("admin"))
            || !int.TryParse(user.FindFirstValue("Id") ?? user.FindFirstValue(ClaimTypes.NameIdentifier), out var actor))
        {
            await next();
            return;
        }

        // Add audit rows to the same SaveChanges call, including intermediate saves in a transaction.
        void Record(object? sender, SavingChangesEventArgs args)
        {
            var entries = db.ChangeTracker.Entries()
                .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted).ToArray();
            foreach (var entry in entries)
            {
                var section = entry.Entity switch
                {
                    Tenant t when t.Id == db.CurrentTenantId => "Настройки тенанта",
                    TicketType => "Тип заявки",
                    TicketStatus => "Статус",
                    TicketStatusTransition => "Переход",
                    CriticalityLevel => "Критичность",
                    SlaValue or SlaPolicy => "Норматив SLA",
                    WorkingSchedule or WorkingHour or CalendarException => "Календарь",
                    AssignmentSetting => "Назначение",
                    ServiceDeskHeadSetting => "Руководитель",
                    EscalationRule => "Правило эскалации",
                    PasswordPolicy => "Пароли и блокировка",
                    _ => null
                };
                if (section == null || entry.Entity is IMultiTenant mt && mt.TenantId != db.CurrentTenantId) continue;
                var fields = entry.Properties.Where(p => !p.IsTemporary
                    && p.Metadata.Name is not ("CreatedAt" or "UpdatedAt" or "TenantId")
                    && (entry.Entity is not Tenant || TenantFields.Contains(p.Metadata.Name))
                    && (entry.State != EntityState.Modified || p.IsModified || p.Metadata.IsPrimaryKey())).ToArray();
                if (!fields.Any(p => !p.Metadata.IsPrimaryKey()) && entry.State == EntityState.Modified) continue;
                string Values(bool old) => JsonSerializer.Serialize(fields.ToDictionary(
                    p => p.Metadata.Name, p => old ? p.OriginalValue : p.CurrentValue));
                var verb = entry.State switch
                {
                    EntityState.Added => "добавление",
                    EntityState.Deleted => "удаление",
                    _ => "изменение"
                };
                db.AuditLogs.Add(new AuditLog
                {
                    EntityType = Entity, EntityId = db.CurrentTenantId, UserId = actor,
                    Action = $"{section} · {verb}",
                    OldValues = entry.State == EntityState.Added ? null : Values(true),
                    NewValues = entry.State == EntityState.Deleted ? null : Values(false),
                });
            }
        }

        db.SavingChanges += Record;
        try { await next(); }
        finally { db.SavingChanges -= Record; }
    }
}
