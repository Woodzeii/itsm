using itsm.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace itsm.Infrastructure.Persistence;

public class ItsmDbContext(DbContextOptions<ItsmDbContext> options, ITenantContext? tenantContext = null) : DbContext(options)
{
    private readonly ITenantContext _tenantContext = tenantContext ?? new TenantContext();
    public int CurrentTenantId => _tenantContext.GetCurrentTenantId();
    public DbSet<User> Users => Set<User>();
    public DbSet<SystemRole> SystemRoles => Set<SystemRole>();
    public DbSet<UserRoleMapping> UserRoleMappings => Set<UserRoleMapping>();
    public DbSet<AgentGroup> AgentGroups => Set<AgentGroup>();
    public DbSet<AgentGroupMember> AgentGroupMembers => Set<AgentGroupMember>();
    public DbSet<ServiceCatalog> ServiceCatalog => Set<ServiceCatalog>();
    public DbSet<FormTemplate> FormTemplates => Set<FormTemplate>();
    public DbSet<FormField> FormFields => Set<FormField>();
    public DbSet<FormFieldVisibility> FormFieldVisibilities => Set<FormFieldVisibility>();
    public DbSet<TicketType> TicketTypes => Set<TicketType>();
    public DbSet<TicketStatus> TicketStatuses => Set<TicketStatus>();
    public DbSet<TicketStatusTransition> TicketStatusTransitions => Set<TicketStatusTransition>();
    public DbSet<CriticalityLevel> CriticalityLevels => Set<CriticalityLevel>();
    public DbSet<SlaPolicy> SlaPolicies => Set<SlaPolicy>();
    public DbSet<SlaValue> SlaValues => Set<SlaValue>();
    public DbSet<WorkingSchedule> WorkingSchedules => Set<WorkingSchedule>();
    public DbSet<WorkingHour> WorkingHours => Set<WorkingHour>();
    public DbSet<AssignmentSetting> AssignmentSettings => Set<AssignmentSetting>();
    public DbSet<EscalationRule> EscalationRules => Set<EscalationRule>();
    public DbSet<TicketEscalation> TicketEscalations => Set<TicketEscalation>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<CalendarException> CalendarExceptions => Set<CalendarException>();
    public DbSet<Asset> Assets => Set<Asset>();
    public DbSet<AssetClass> AssetClasses => Set<AssetClass>();
    public DbSet<AssetClassAttribute> AssetClassAttributes => Set<AssetClassAttribute>();
    public DbSet<AssetMovement> AssetMovements => Set<AssetMovement>();
    public DbSet<AssetHistoryLog> AssetHistoryLogs => Set<AssetHistoryLog>();
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<TicketAssetMapping> TicketAssetMappings => Set<TicketAssetMapping>();
    public DbSet<ReleaseTicketMapping> ReleaseTicketMappings => Set<ReleaseTicketMapping>();
    public DbSet<TicketApproval> TicketApprovals => Set<TicketApproval>();
    public DbSet<KnowledgeArticle> KnowledgeBaseArticles => Set<KnowledgeArticle>();
    public DbSet<KnowledgeBaseCategory> KnowledgeBaseCategories => Set<KnowledgeBaseCategory>();
    public DbSet<KnowledgeBaseArticleAttachment> KnowledgeBaseArticleAttachments => Set<KnowledgeBaseArticleAttachment>();
    public DbSet<TicketMessage> TicketMessages => Set<TicketMessage>();
    public DbSet<Attachment> Attachments => Set<Attachment>();
    public DbSet<TicketAttachmentUpload> TicketAttachmentUploads => Set<TicketAttachmentUpload>();
    public DbSet<TicketAuditLog> TicketAuditLogs => Set<TicketAuditLog>();
    public DbSet<ServiceDeskHeadSetting> ServiceDeskHeadSettings => Set<ServiceDeskHeadSetting>();

    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<Dictionary> Dictionaries => Set<Dictionary>();
    public DbSet<DictionaryValue> DictionaryValues => Set<DictionaryValue>();
    public DbSet<LoginAudit> LoginAudits => Set<LoginAudit>();
    public async Task<PasswordPolicy> ReadPasswordPolicyAsync(int? tenantId, CancellationToken ct) =>
        await PasswordPolicies.AsNoTracking().FirstOrDefaultAsync(policy => policy.Id == tenantId, ct)
            ?? new PasswordPolicy();

    public DbSet<PasswordPolicy> PasswordPolicies => Set<PasswordPolicy>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    public async Task<bool> RequiresPasswordChangeAsync(int userId, CancellationToken ct)
    {
        var state = await Users.IgnoreQueryFilters().Where(user => user.Id == userId)
            .Select(user => new
            {
                user.MustChangePassword,
                PasswordChangedAt = user.PasswordChangedAt ?? user.CreatedAt,
                ExpirationDays = PasswordPolicies.Where(policy => policy.Id == user.TenantId)
                    .Select(policy => policy.ExpirationDays).FirstOrDefault()
            }).SingleOrDefaultAsync(ct);

        return state is not null && (state.MustChangePassword
            || (state.ExpirationDays is int days && state.PasswordChangedAt <= DateTimeOffset.UtcNow.AddDays(-days)));
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasDefaultSchema("public");

        // --- 1. ПОЛЬЗОВАТЕЛИ И ИЕРАРХИЯ ---
        modelBuilder.Entity<User>(entity =>
        {
            entity.ToTable("users");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.TenantId, x.ObjectSid }).IsUnique();
            entity.HasIndex(x => new { x.TenantId, x.Username }).IsUnique();
            entity.HasIndex(x => new { x.TenantId, x.Email }).IsUnique();
            entity.HasIndex(x => x.TenantId);
            entity.HasIndex(x => x.VerificationTokenHash);

            entity.Property(x => x.IsActive).HasDefaultValue(true);
            entity.Property(x => x.Status).HasDefaultValue("Unverified");
            entity.Property(x => x.FailedLoginAttempts).HasDefaultValue(0);
            entity.Property(x => x.IsManager).HasDefaultValue(false);
            entity.Property(x => x.MustChangePassword).HasDefaultValue(false);
            entity.Property(x => x.MustConfigureTwoFactor).HasDefaultValue(false);
            entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            entity.Property(x => x.VerificationTokenHash).HasMaxLength(128);

            entity.HasOne(x => x.Manager)
                  .WithMany(x => x.DirectReports)
                  .HasForeignKey(x => x.ManagerId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(x => x.Tenant)
                  .WithMany(t => t.Users)
                  .HasForeignKey(x => x.TenantId)
                  .OnDelete(DeleteBehavior.Restrict);
            entity.HasQueryFilter(user => user.TenantId == CurrentTenantId);
        });

        modelBuilder.Entity<SystemRole>(entity =>
        {
            entity.ToTable("system_roles");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<UserRoleMapping>(entity =>
        {
            entity.ToTable("user_role_mappings");
            entity.HasKey(x => new { x.UserId, x.RoleId });
            entity.HasOne(x => x.User).WithMany(x => x.RoleMappings).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Role).WithMany(x => x.UserMappings).HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Cascade);
        });

        // --- 2. СПРАВОЧНИКИ И СТРУКТУРА ---
        modelBuilder.Entity<AgentGroup>(entity =>
        {
            entity.ToTable("agent_groups");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.TenantId);
            entity.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        });

        modelBuilder.Entity<AgentGroupMember>(entity =>
        {
            entity.ToTable("agent_group_members");
            entity.HasKey(x => new { x.AgentGroupId, x.UserId });
            entity.HasOne(x => x.AgentGroup).WithMany(x => x.Members).HasForeignKey(x => x.AgentGroupId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ServiceCatalog>(entity =>
        {
            entity.ToTable("service_catalog");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.TenantId);
            entity.Property(x => x.IsActive).HasDefaultValue(true);
            entity.HasOne(x => x.Parent).WithMany(x => x.Children).HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<FormTemplate>(entity =>
        {
            entity.ToTable("form_templates");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.TenantId);
            entity.Property(x => x.FieldsSchema).HasColumnType("jsonb");
            entity.Property(x => x.UpdatedAt).HasDefaultValueSql("now()");

            entity.HasOne(x => x.Service).WithMany().HasForeignKey(x => x.ServiceId).OnDelete(DeleteBehavior.Cascade).IsRequired(false);
            entity.HasOne(x => x.TicketType).WithMany().HasForeignKey(x => x.TicketTypeId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<FormField>(entity =>
        {
            entity.ToTable("form_fields");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.FormTemplateId, x.Code }).IsUnique();
            entity.Property(x => x.FieldType).HasDefaultValue("string");
            entity.Property(x => x.IsRequired).HasDefaultValue(false);
            entity.Property(x => x.IsBuiltIn).HasDefaultValue(false);
            entity.Property(x => x.IsEngineerOnly).HasDefaultValue(false);
            entity.Property(x => x.SortOrder).HasDefaultValue(0);
            entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");

            entity.HasOne(x => x.FormTemplate).WithMany(t => t.Fields).HasForeignKey(x => x.FormTemplateId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Dictionary).WithMany().HasForeignKey(x => x.DictionaryId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<FormFieldVisibility>(entity =>
        {
            entity.ToTable("form_field_visibilities");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.FormFieldId, x.RoleCode }).IsUnique();
            entity.Property(x => x.IsVisible).HasDefaultValue(true);
            entity.Property(x => x.IsEditable).HasDefaultValue(true);

            entity.HasOne(x => x.FormField).WithMany(f => f.Visibilities).HasForeignKey(x => x.FormFieldId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TicketType>(entity =>
        {
            entity.ToTable("ticket_types");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.TenantId);
            entity.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
            entity.HasIndex(x => x.AssignmentGroupId);
            entity.HasOne(x => x.AssignmentGroup).WithMany().HasForeignKey(x => x.AssignmentGroupId).OnDelete(DeleteBehavior.Restrict);
            entity.Property(x => x.IsBuiltIn).HasDefaultValue(false);
            entity.Property(x => x.IsPortalAvailable).HasDefaultValue(true);
            entity.Property(x => x.IsSlaEnabled).HasDefaultValue(true);
            entity.Property(x => x.IsArchived).HasDefaultValue(false);
        });

        modelBuilder.Entity<TicketStatus>(entity =>
        {
            entity.ToTable("ticket_statuses");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.TenantId);
            entity.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
            entity.Property(x => x.IsSlaPausing).HasDefaultValue(false);
            entity.Property(x => x.SortOrder).HasDefaultValue(0);
        });

        modelBuilder.Entity<TicketStatusTransition>(entity =>
        {
            entity.ToTable("ticket_status_transitions");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.FromStatusId, x.ToStatusId }).IsUnique();
            entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");

            entity.HasOne(x => x.FromStatus).WithMany().HasForeignKey(x => x.FromStatusId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.ToStatus).WithMany().HasForeignKey(x => x.ToStatusId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<CriticalityLevel>(entity =>
        {
            entity.ToTable("criticality_levels");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.TenantId);
            entity.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
            entity.Property(x => x.IsActive).HasDefaultValue(true);
            entity.Property(x => x.SortOrder).HasDefaultValue(0);
            entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
        });

        modelBuilder.Entity<SlaPolicy>(entity =>
        {
            entity.ToTable("sla_policies");
            entity.HasKey(x => x.Id);
        });

        modelBuilder.Entity<SlaValue>(entity =>
        {
            entity.ToTable("sla_values");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.TicketTypeId, x.CriticalityLevelId }).IsUnique();
            entity.Property(x => x.IsDisabled).HasDefaultValue(false);
            entity.Property(x => x.UpdatedAt).HasDefaultValueSql("now()");

            entity.HasOne(x => x.TicketType).WithMany().HasForeignKey(x => x.TicketTypeId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.CriticalityLevel).WithMany().HasForeignKey(x => x.CriticalityLevelId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.SlaPolicy).WithMany().HasForeignKey(x => x.SlaPolicyId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<WorkingSchedule>(entity =>
        {
            entity.ToTable("working_schedules");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.TenantId, x.ScheduleType, x.IsActive })
                .HasDatabaseName("ix_working_schedules_tenant_schedule_active");
            entity.Property(x => x.ScheduleType).HasDefaultValue("24x7");
            entity.Property(x => x.TimeZoneId).HasDefaultValue("Europe/Moscow");
            entity.Property(x => x.Version).HasDefaultValue(1);
            entity.Property(x => x.IsActive).HasDefaultValue(true);
            entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
        });

        modelBuilder.Entity<WorkingHour>(entity =>
        {
            entity.ToTable("working_hours");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.WorkingScheduleId, x.DayOfWeek, x.StartTime, x.EndTime })
                .IsUnique()
                .HasDatabaseName("ix_working_hours_schedule_day_interval");

            entity.HasOne(x => x.WorkingSchedule).WithMany(s => s.Hours).HasForeignKey(x => x.WorkingScheduleId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AssignmentSetting>(entity =>
        {
            entity.ToTable("assignment_settings");
            entity.HasKey(x => new { x.TenantId, x.Id });
            entity.Property(x => x.Mode).HasDefaultValue("auto");
            entity.Property(x => x.AutoAssignmentRoles).HasDefaultValueSql("ARRAY['agent']::text[]");
            entity.Property(x => x.AutoAssignmentExcludedUserIds).HasDefaultValueSql("ARRAY[]::integer[]");
            entity.Property(x => x.UpdatedAt).HasDefaultValueSql("now()");

            entity.HasOne(x => x.ManualAssigner).WithMany().HasForeignKey(x => x.ManualAssignerUserId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<EscalationRule>(entity =>
        {
            entity.ToTable("escalation_rules");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.TicketTypeId).IsUnique();
            entity.Property(x => x.OnSlaBreach).HasDefaultValue(true);
            entity.Property(x => x.OnManual).HasDefaultValue(true);
            entity.Property(x => x.IsActive).HasDefaultValue(true);
            entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");

            entity.HasOne(x => x.TicketType).WithMany().HasForeignKey(x => x.TicketTypeId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.ManagerUser).WithMany().HasForeignKey(x => x.ManagerUserId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<TicketEscalation>(entity =>
        {
            entity.ToTable("ticket_escalations");
            entity.Property(x => x.State).HasConversion<string>().IsConcurrencyToken();
            entity.HasIndex(x => new { x.TicketId, x.State }).IsUnique().HasFilter("state = 'Pending'");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.TicketId);
            entity.HasIndex(x => x.EscalatedAt);
            entity.HasIndex(x => new { x.TicketId, x.AcceptedAt });
            entity.Property(x => x.EscalatedAt).HasDefaultValueSql("now()");

            entity.HasOne(x => x.Ticket).WithMany(ticket => ticket.Escalations).HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Initiator).WithMany().HasForeignKey(x => x.InitiatorUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.AcceptedByUser).WithMany().HasForeignKey(x => x.AcceptedByUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.FromCriticalityLevel).WithMany().HasForeignKey(x => x.FromCriticalityLevelId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.ToCriticalityLevel).WithMany().HasForeignKey(x => x.ToCriticalityLevelId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Notification>(entity =>
        {
            entity.ToTable("notifications");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.UserId, x.IsRead });
            entity.HasIndex(x => x.CreatedAt);
            entity.Property(x => x.IsRead).HasDefaultValue(false);
            entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");

            entity.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Ticket).WithMany().HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<CalendarException>(entity =>
        {
            entity.ToTable("calendar_exceptions");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.ExceptionDate)
                .IsUnique()
                .HasFilter("tenant_id IS NULL")
                .HasDatabaseName("ix_calendar_exceptions_global_exception_date");
            entity.HasIndex(x => new { x.TenantId, x.ExceptionDate })
                .IsUnique()
                .HasFilter("tenant_id IS NOT NULL")
                .HasDatabaseName("ix_calendar_exceptions_tenant_exception_date");
            entity.Property(x => x.WorkingHoursJson).HasColumnType("jsonb");
        });

        // --- 3. АКТИВЫ ---
        modelBuilder.Entity<AssetClass>(entity =>
        {
            entity.ToTable("asset_classes");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.Code).IsUnique();
            entity.Property(x => x.IsActive).HasDefaultValue(true);
            entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
        });

        modelBuilder.Entity<AssetClassAttribute>(entity =>
        {
            entity.ToTable("asset_class_attributes");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.AssetClassId, x.Code }).IsUnique();
            entity.Property(x => x.DataType).HasDefaultValue("string");
            entity.Property(x => x.IsRequired).HasDefaultValue(false);
            entity.Property(x => x.SortOrder).HasDefaultValue(0);
            entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");

            entity.HasOne(x => x.AssetClass).WithMany(c => c.Attributes).HasForeignKey(x => x.AssetClassId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Asset>(entity =>
        {
            entity.ToTable("assets");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.TenantId);
            entity.HasIndex(x => new { x.TenantId, x.InventoryNumber }).IsUnique();
            entity.HasIndex(x => new { x.TenantId, x.SerialNumber }).IsUnique();
            entity.HasIndex(x => x.LifecycleStage);
            entity.Property(x => x.LifecycleStage).HasDefaultValue("Purchased");
            entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            entity.Property(x => x.AttributesJson).HasColumnType("jsonb");

            entity.HasOne(x => x.AssignedUser).WithMany(u => u.AssignedAssets).HasForeignKey(x => x.AssignedUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.AssetClass).WithMany(c => c.Assets).HasForeignKey(x => x.AssetClassId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AssetMovement>(entity =>
        {
            entity.ToTable("asset_movements");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.AssetId);
            entity.HasIndex(x => x.PerformedAt);
            entity.Property(x => x.PerformedAt).HasDefaultValueSql("now()");

            entity.HasOne(x => x.Asset).WithMany(a => a.Movements).HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.FromUser).WithMany().HasForeignKey(x => x.FromUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.ToUser).WithMany().HasForeignKey(x => x.ToUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.PerformedBy).WithMany().HasForeignKey(x => x.PerformedById).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AssetHistoryLog>(entity =>
        {
            entity.ToTable("asset_history_logs");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.AssetId);
            entity.HasIndex(x => x.ChangedAt);
            entity.HasIndex(x => x.ActionType);

            entity.Property(x => x.ActionType).HasMaxLength(64).IsRequired();
            entity.Property(x => x.Details).HasColumnType("jsonb");
            entity.Property(x => x.ChangedAt).HasDefaultValueSql("now()");

            entity.HasOne(x => x.Asset).WithMany(a => a.HistoryLogs).HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.User).WithMany(u => u.AssetHistoryActions).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.OldAssignedUser).WithMany(u => u.PreviousAssetAssignments).HasForeignKey(x => x.OldAssignedUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.NewAssignedUser).WithMany(u => u.NewAssetAssignments).HasForeignKey(x => x.NewAssignedUserId).OnDelete(DeleteBehavior.Restrict);
        });

        // --- 4. ЗАЯВКИ ---
        modelBuilder.Entity<Ticket>(entity =>
        {
            entity.ToTable("tickets");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.TenantId);
            entity.Property(x => x.TicketNumber).HasMaxLength(16).IsRequired();
            entity.HasIndex(x => new { x.TenantId, x.TicketNumber }).IsUnique();
            entity.HasIndex(x => x.TicketNumber);
            entity.Property(x => x.CustomFieldsData).HasColumnType("jsonb");
            entity.Property(x => x.IsReactionEscalated).HasDefaultValue(false);
            entity.Property(x => x.IsResolutionEscalated).HasDefaultValue(false);
            entity.Property(x => x.IsSlaPaused).HasDefaultValue(false);
            entity.Property(x => x.SlaTimerPaused).HasDefaultValue(false);
            entity.Property(x => x.SlaAccumulatedPauseMinutes).HasDefaultValue(0);
            entity.Property(x => x.SlaReactionAccumulatedPauseMinutes).HasDefaultValue(0);
            entity.Property(x => x.SlaResolutionAccumulatedPauseMinutes).HasDefaultValue(0);
            entity.Property(x => x.SlaReactionAccumulatedPauseMinutes).HasPrecision(10, 2);
            entity.Property(x => x.SlaResolutionAccumulatedPauseMinutes).HasPrecision(10, 2);
            entity.Property(x => x.SlaReactionElapsedMinutes).HasPrecision(10, 2);
            entity.Property(x => x.SlaResolutionElapsedMinutes).HasPrecision(10, 2);
            entity.Property(x => x.SlaCalendarSnapshot).HasColumnType("jsonb");
            entity.Property(x => x.EscalationLevel).HasDefaultValue(0);
            entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            entity.Property(x => x.UpdatedAt).HasDefaultValueSql("now()");

            entity.HasOne(x => x.Creator).WithMany(x => x.CreatedTickets).HasForeignKey(x => x.CreatorId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.Requester).WithMany(x => x.RequestedTickets).HasForeignKey(x => x.RequesterId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.Assignee).WithMany(x => x.AssignedTickets).HasForeignKey(x => x.AssigneeId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.Type).WithMany().HasForeignKey(x => x.TypeId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.Status).WithMany().HasForeignKey(x => x.StatusId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.CriticalityLevel).WithMany().HasForeignKey(x => x.CriticalityLevelId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.Service).WithMany().HasForeignKey(x => x.ServiceId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.AssigneeGroup).WithMany(g => g.Tickets).HasForeignKey(x => x.AssigneeGroupId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.SlaPolicy).WithMany().HasForeignKey(x => x.SlaPolicyId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.Asset).WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
        });

        // --- 5. МАППИНГИ ---
        modelBuilder.Entity<TicketAssetMapping>(entity =>
        {
            entity.ToTable("ticket_asset_mappings");
            entity.HasKey(x => new { x.TicketId, x.AssetId });
            entity.HasOne(x => x.Ticket).WithMany(x => x.AssetMappings).HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Asset).WithMany(x => x.TicketMappings).HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ReleaseTicketMapping>(entity =>
        {
            entity.ToTable("release_ticket_mappings");
            entity.HasKey(x => new { x.ReleaseTicketId, x.TaskTicketId });
            entity.HasOne(x => x.ReleaseTicket).WithMany(x => x.ReleaseMappings).HasForeignKey(x => x.ReleaseTicketId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.TaskTicket).WithMany(x => x.IncludedInReleases).HasForeignKey(x => x.TaskTicketId).OnDelete(DeleteBehavior.Restrict);
        });

        // --- 6. СОГЛАСОВАНИЯ, КОММУНИКАЦИИ ---
        modelBuilder.Entity<TicketApproval>(entity =>
        {
            entity.ToTable("ticket_approvals");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.TicketId, x.StepNumber });
            entity.Property(x => x.Status).HasDefaultValue("Pending");

            entity.HasOne(x => x.Ticket).WithMany(x => x.Approvals).HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Approver).WithMany(u => u.Approvals).HasForeignKey(x => x.ApproverId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<KnowledgeArticle>(entity =>
        {
            entity.ToTable("knowledge_base_articles");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.TenantId).IsRequired();
            entity.Property(x => x.IsSystem).HasColumnName("is_system_article").HasDefaultValue(false);
            entity.Property(x => x.Category).HasMaxLength(100).HasDefaultValue("Инструкции по системе");
            entity.Property(x => x.AuthorName).HasMaxLength(200).HasDefaultValue("Система");
            entity.HasIndex(x => x.TenantId);
            entity.HasIndex(x => x.CreatedByUserId);
            entity.HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
            entity.Property(x => x.IsPublished).HasDefaultValue(true);
            entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            entity.Property(x => x.UpdatedAt).HasDefaultValueSql("now()");
        });

        modelBuilder.Entity<KnowledgeBaseCategory>(entity =>
        {
            entity.ToTable("knowledge_base_categories");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(100).IsRequired();
            entity.Property(x => x.Color).HasMaxLength(7).IsRequired();
            entity.Property(x => x.TenantId).IsRequired();
            entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            entity.HasIndex(x => x.TenantId);
            entity.HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
        });

        modelBuilder.Entity<KnowledgeBaseArticleAttachment>(entity =>
        {
            entity.ToTable("knowledge_base_article_attachments");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.FileName).HasMaxLength(255).IsRequired();
            entity.Property(x => x.StorageKey).HasMaxLength(64).IsRequired();
            entity.Property(x => x.ContentType).HasMaxLength(255).IsRequired();
            entity.Property(x => x.UploadedAt).HasDefaultValueSql("now()");
            entity.HasIndex(x => x.ArticleId);
            entity.HasOne(x => x.Article).WithMany(x => x.Attachments).HasForeignKey(x => x.ArticleId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.UploadedBy).WithMany().HasForeignKey(x => x.UploadedById).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<TicketMessage>(entity =>
        {
            entity.ToTable("ticket_messages");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.IsInternal).HasDefaultValue(false);
            entity.Property(x => x.SourceType).HasDefaultValue("web");
            entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");

            entity.HasOne(x => x.Ticket).WithMany(x => x.Messages).HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Author).WithMany(u => u.TicketMessages).HasForeignKey(x => x.AuthorId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Attachment>(entity =>
        {
            entity.ToTable("attachments");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.TicketMessageId);
            entity.Property(x => x.UploadedAt).HasDefaultValueSql("now()");

            entity.HasOne(x => x.TicketMessage).WithMany(m => m.Attachments).HasForeignKey(x => x.TicketMessageId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.UploadedBy).WithMany().HasForeignKey(x => x.UploadedById).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<TicketAttachmentUpload>(entity =>
        {
            entity.ToTable("ticket_attachment_uploads");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.TicketId, x.UploadedById, x.ExpiresAt });
            entity.Property(x => x.FileName).HasMaxLength(255).IsRequired();
            entity.Property(x => x.StorageKey).HasMaxLength(64).IsRequired();
            entity.Property(x => x.UploadedAt).HasDefaultValueSql("now()");

            entity.HasOne(x => x.Ticket).WithMany().HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.UploadedBy).WithMany().HasForeignKey(x => x.UploadedById).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ServiceDeskHeadSetting>(entity =>
        {
            entity.ToTable("service_desk_head_settings", table => table.HasCheckConstraint("ck_service_desk_head_settings_singleton", "id = 1"));
            entity.HasKey(x => new { x.TenantId, x.Id });
            entity.Property(x => x.UpdatedAt).HasDefaultValueSql("now()");

            entity.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<TicketAuditLog>(entity =>
        {
            entity.ToTable("ticket_audit_logs");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.ChangedAt).HasDefaultValueSql("now()");

            entity.HasOne(x => x.Ticket).WithMany(x => x.AuditLogs).HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.User).WithMany(u => u.TicketAuditLogs).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        // --- 7. ТЕНАНТЫ, СПРАВОЧНИКИ, АУДИТ ---
        modelBuilder.Entity<Tenant>(entity =>
        {
            entity.ToTable("tenants");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.Code).IsUnique();
            entity.Property(x => x.IsActive).HasDefaultValue(true);
            entity.Property(x => x.AllowAdminsCreateAdmins).HasDefaultValue(true);
            entity.Property(x => x.SlaEnabled).HasDefaultValue(true);
            entity.Property(x => x.SlaMode).HasDefaultValue("24/7");
            entity.Property(x => x.PortalSlaReactionVisible).HasDefaultValue(true);
            entity.Property(x => x.PortalSlaResolutionVisible).HasDefaultValue(true);
            entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
        });

        modelBuilder.Entity<Dictionary>(entity =>
        {
            entity.ToTable("dictionaries");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
            entity.Property(x => x.IsSystem).HasDefaultValue(false);
            entity.Property(x => x.IsArchived).HasDefaultValue(false);
            entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");

            entity.HasOne(x => x.Tenant).WithMany(t => t.Dictionaries).HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DictionaryValue>(entity =>
        {
            entity.ToTable("dictionary_values");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.DictionaryId, x.Code }).IsUnique();
            entity.Property(x => x.IsArchived).HasDefaultValue(false);
            entity.Property(x => x.SortOrder).HasDefaultValue(0);
            entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");

            entity.HasOne(x => x.Dictionary).WithMany(d => d.Values).HasForeignKey(x => x.DictionaryId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<LoginAudit>(entity =>
        {
            entity.ToTable("login_audits");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.Username);
            entity.HasIndex(x => x.AttemptedAt);
            entity.Property(x => x.AttemptedAt).HasDefaultValueSql("now()");
            entity.Property(x => x.Success).HasDefaultValue(false);

            entity.HasOne(x => x.User).WithMany(u => u.LoginAudits).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PasswordPolicy>(entity =>
        {
            entity.ToTable("password_policies");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.MinLength).HasDefaultValue(8);
            entity.Property(x => x.RequireDigit).HasDefaultValue(true);
            entity.Property(x => x.RequireUppercase).HasDefaultValue(false);
            entity.Property(x => x.RequireLowercase).HasDefaultValue(true);
            entity.Property(x => x.RequireSpecial).HasDefaultValue(false);
            entity.Property(x => x.MaxFailedAttempts).HasDefaultValue(5).HasSentinel(-1);
            entity.Property(x => x.LockoutMinutes).HasDefaultValue(15);
            entity.Property(x => x.UpdatedAt).HasDefaultValueSql("now()");
        });

        modelBuilder.Entity<AuditLog>(entity =>
        {
            entity.ToTable("audit_logs");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.EntityType, x.EntityId });
            entity.HasIndex(x => x.CreatedAt);
            entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");

            entity.HasOne(x => x.User).WithMany(u => u.AuditLogs).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        // --- 8. SEED DATA (ТЗ) ---
        var seedDate = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        modelBuilder.Entity<Tenant>().HasData(
            new Tenant { Id = 1, Code = "default", Name = "Default Tenant", IsActive = true, AllowAdminsCreateAdmins = true, CreatedAt = seedDate }
        );

        modelBuilder.Entity<SystemRole>().HasData(
            new SystemRole { Id = 1, Code = "tenant_admin", Name = "Администратор тенантов" },
            new SystemRole { Id = 2, Code = "admin", Name = "Администратор" },
            new SystemRole { Id = 3, Code = "agent", Name = "Инженер ТП" },
            new SystemRole { Id = 4, Code = "manager", Name = "Руководитель" },
            new SystemRole { Id = 5, Code = "portal_user", Name = "Пользователь портала" },
            new SystemRole { Id = 6, Code = "tenant_owner", Name = "Владелец тенанта" }
        );

        modelBuilder.Entity<CriticalityLevel>().HasData(
            new CriticalityLevel { Id = 1, TenantId = 1, Code = "low", Name = "Низкий", SortOrder = 1, IsActive = true, CreatedAt = seedDate },
            new CriticalityLevel { Id = 2, TenantId = 1, Code = "medium", Name = "Средний", SortOrder = 2, IsActive = true, CreatedAt = seedDate },
            new CriticalityLevel { Id = 3, TenantId = 1, Code = "high", Name = "Высокий", SortOrder = 3, IsActive = true, CreatedAt = seedDate }
        );

        modelBuilder.Entity<TicketType>().HasData(
            new TicketType { Id = 1, TenantId = 1, Code = "incident", Name = "Инцидент", IsBuiltIn = false, IsPortalAvailable = true },
            new TicketType { Id = 2, TenantId = 1, Code = "service_request", Name = "Запрос на обслуживание", IsBuiltIn = false, IsPortalAvailable = true },
            new TicketType { Id = 3, TenantId = 1, Code = "change", Name = "Изменение", IsBuiltIn = false, IsPortalAvailable = true },
            new TicketType { Id = 4, TenantId = 1, Code = "access", Name = "Запрос на доступ", IsBuiltIn = false, IsPortalAvailable = true },
            new TicketType { Id = 5, TenantId = 1, Code = "repair", Name = "Тикет на ремонт", IsBuiltIn = true, IsPortalAvailable = false }
        );

        modelBuilder.Entity<TicketStatus>().HasData(
            new TicketStatus { Id = 1, TenantId = 1, Code = "new", Name = "Открыта", IsSlaPausing = false, SortOrder = 1 },
            new TicketStatus { Id = 2, TenantId = 1, Code = "pending", Name = "Ожидает выполнения", IsSlaPausing = false, SortOrder = 2 },
            new TicketStatus { Id = 3, TenantId = 1, Code = "in_progress", Name = "В работе", IsSlaPausing = false, SortOrder = 3 },
            new TicketStatus { Id = 4, TenantId = 1, Code = "review", Name = "Проверка", IsSlaPausing = true, SortOrder = 4 },
            new TicketStatus { Id = 5, TenantId = 1, Code = "closed", Name = "Закрыта", IsSlaPausing = false, SortOrder = 5 },
            new TicketStatus { Id = 6, TenantId = 1, Code = "escalated", Name = "Эскалирована", IsSlaPausing = false, SortOrder = 6 }
        );

        modelBuilder.Entity<TicketStatusTransition>().HasData(
            new TicketStatusTransition { Id = 1, FromStatusId = 1, ToStatusId = 2, CreatedAt = seedDate },
            new TicketStatusTransition { Id = 2, FromStatusId = 2, ToStatusId = 3, CreatedAt = seedDate },
            new TicketStatusTransition { Id = 3, FromStatusId = 3, ToStatusId = 4, CreatedAt = seedDate },
            new TicketStatusTransition { Id = 4, FromStatusId = 4, ToStatusId = 5, CreatedAt = seedDate },
            new TicketStatusTransition { Id = 6, FromStatusId = 1, ToStatusId = 6, CreatedAt = seedDate },
            new TicketStatusTransition { Id = 7, FromStatusId = 2, ToStatusId = 6, CreatedAt = seedDate },
            new TicketStatusTransition { Id = 8, FromStatusId = 3, ToStatusId = 6, CreatedAt = seedDate },
            new TicketStatusTransition { Id = 9, FromStatusId = 6, ToStatusId = 3, RequiredRoleCode = "agent", CreatedAt = seedDate },
            new TicketStatusTransition { Id = 10, FromStatusId = 6, ToStatusId = 5, RequiredRoleCode = "admin", CreatedAt = seedDate }
        );

        modelBuilder.Entity<Dictionary>().HasData(
            new Dictionary { Id = 1, Code = "warehouses", Name = "Склады", IsSystem = true, CreatedAt = seedDate },
            new Dictionary { Id = 2, Code = "locations", Name = "Места", IsSystem = true, CreatedAt = seedDate },
            new Dictionary { Id = 3, Code = "departments", Name = "Подразделения", IsSystem = true, CreatedAt = seedDate }
        );

        modelBuilder.Entity<DictionaryValue>().HasData(
            new DictionaryValue { Id = 1, DictionaryId = 1, Code = "main", Name = "Основной склад", IsArchived = false, SortOrder = 1, CreatedAt = seedDate },
            new DictionaryValue { Id = 2, DictionaryId = 1, Code = "spare", Name = "Резервный склад", IsArchived = false, SortOrder = 2, CreatedAt = seedDate },
            new DictionaryValue { Id = 3, DictionaryId = 2, Code = "office_msk", Name = "Москва, офис", IsArchived = false, SortOrder = 1, CreatedAt = seedDate },
            new DictionaryValue { Id = 4, DictionaryId = 2, Code = "office_spb", Name = "СПб, офис", IsArchived = false, SortOrder = 2, CreatedAt = seedDate },
            new DictionaryValue { Id = 5, DictionaryId = 3, Code = "it", Name = "IT", IsArchived = false, SortOrder = 1, CreatedAt = seedDate },
            new DictionaryValue { Id = 6, DictionaryId = 3, Code = "finance", Name = "Бухгалтерия", IsArchived = false, SortOrder = 2, CreatedAt = seedDate },
            new DictionaryValue { Id = 7, DictionaryId = 3, Code = "sales", Name = "Отдел продаж", IsArchived = false, SortOrder = 3, CreatedAt = seedDate }
        );

        modelBuilder.Entity<PasswordPolicy>().HasData(
            new PasswordPolicy
            {
                Id = 1,
                MinLength = 8,
                RequireDigit = true,
                RequireUppercase = false,
                RequireLowercase = true,
                RequireSpecial = false,
                ExpirationDays = null,
                MaxFailedAttempts = 5,
                LockoutMinutes = 15,
                UpdatedAt = seedDate
            }
        );

        modelBuilder.Entity<AssignmentSetting>().HasData(
            new AssignmentSetting { Id = 1, Mode = "auto", ManualAssignerUserId = null, UpdatedAt = seedDate }
        );

        modelBuilder.Entity<WorkingSchedule>().HasData(
            new WorkingSchedule { Id = 1, Name = "24x7", ScheduleType = "24x7", IsActive = true, CreatedAt = seedDate },
            new WorkingSchedule { Id = 2, Name = "8x5 Стандартный", ScheduleType = "work_hours", IsActive = true, CreatedAt = seedDate }
        );

        // Применяем HasQueryFilter для автоматического разграничения данных по TenantId
        ApplyTenantFilters(modelBuilder);

        foreach (var foreignKey in modelBuilder.Model.GetEntityTypes().SelectMany(x => x.GetForeignKeys()))
        {
            if (foreignKey.DeleteBehavior == DeleteBehavior.Cascade)
                continue;

            foreignKey.DeleteBehavior = DeleteBehavior.Restrict;
        }
    }

    /// <summary>
    /// Применяет HasQueryFilter для всех IMultiTenant сущностей для автоматического
    /// фильтрования по TenantId на уровне базы данных.
    /// </summary>
    private void ApplyTenantFilters(ModelBuilder modelBuilder)
    {
        var multiTenantTypes = modelBuilder.Model
            .GetEntityTypes()
            .Where(x => typeof(IMultiTenant).IsAssignableFrom(x.ClrType))
            .ToList();

        var tenantIdProperty = typeof(IMultiTenant).GetProperty(nameof(IMultiTenant.TenantId))!;

        foreach (var entityType in multiTenantTypes)
        {
            if (entityType.ClrType == typeof(KnowledgeArticle))
            {
                var articleParameter = System.Linq.Expressions.Expression.Parameter(entityType.ClrType, "e");
                var tenantProperty = System.Linq.Expressions.Expression.Property(articleParameter, tenantIdProperty);
                var systemProperty = System.Linq.Expressions.Expression.Property(
                    articleParameter,
                    typeof(KnowledgeArticle).GetProperty(nameof(KnowledgeArticle.IsSystem))!);
                var articleTenantId = System.Linq.Expressions.Expression.Property(
                    System.Linq.Expressions.Expression.Constant(this),
                    nameof(CurrentTenantId));
                var tenantExpression = System.Linq.Expressions.Expression.Equal(tenantProperty, articleTenantId);
                var systemExpression = System.Linq.Expressions.Expression.Equal(
                    systemProperty,
                    System.Linq.Expressions.Expression.Constant(true));
                var articleLambda = System.Linq.Expressions.Expression.Lambda(
                    System.Linq.Expressions.Expression.OrElse(tenantExpression, systemExpression),
                    articleParameter);
                entityType.SetQueryFilter(articleLambda);
                continue;
            }

            // EF параметризует TenantId текущего DbContext отдельно для каждого экземпляра.
            var parameter = System.Linq.Expressions.Expression.Parameter(entityType.ClrType, "e");
            var property = System.Linq.Expressions.Expression.Property(parameter, tenantIdProperty);
            var currentTenantId = System.Linq.Expressions.Expression.Property(
                System.Linq.Expressions.Expression.Constant(this),
                nameof(CurrentTenantId));
            var equalExpression = System.Linq.Expressions.Expression.Equal(property, currentTenantId);
            var lambda = System.Linq.Expressions.Expression.Lambda(equalExpression, parameter);

            entityType.SetQueryFilter(lambda);
        }
    }

    /// <summary>
    /// Устанавливает текущий TenantId для фильтрации.
    /// Должно быть вызвано перед каждым запросом.
    /// </summary>
    public void SetTenantId(int tenantId)
    {
        _tenantContext.SetCurrentTenantId(tenantId);
    }

    /// <summary>
    /// Получает текущий TenantId.
    /// </summary>
    public int GetCurrentTenantId()
    {
        return _tenantContext.GetCurrentTenantId();
    }
}
