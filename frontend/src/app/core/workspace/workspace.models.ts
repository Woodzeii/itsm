export interface WorkspaceMetric {
    label: string;
    value: string;
    change: string;
}

export const escalationLabels = {
    Pending: 'Ожидает рассмотрения',
    Controlled: 'Под контролем',
    Rejected: 'Отклонена',
    Completed: 'Завершена',
} as const;

export interface Ticket {
    escalationState?: keyof typeof escalationLabels | null;
    id: string;
    title: string;
    requester: string;
    team: string;
    priority: string;
    status: string;
    createdAt: string;
    slaRemaining: string;
    type?: string;
    typeId?: number;
    statusId?: number;
    ticketNumber?: string;
    assignee?: string;
    assigneeId?: number;
    createdOn?: string;
    closedOn?: string;
    reactionSla?: string;
    resolutionSla?: string;
    reactionSlaDeadline?: string | null;
    resolutionSlaDeadline?: string | null;
    reactionSlaStartedAt?: string | null;
    resolutionSlaStartedAt?: string | null;
    actualReactionTime?: string | null;
    actualResolutionTime?: string | null;
    reactionSlaBreachedAt?: string | null;
    resolutionSlaBreachedAt?: string | null;
    reactionSlaElapsedMinutes?: number | null;
    resolutionSlaElapsedMinutes?: number | null;
    isSlaPaused?: boolean;
    assetId?: string;
    requesterLogin?: string;
    requesterId?: number;
    creatorName?: string;
    comments?: TicketComment[];
    history?: TicketHistory[];
    fields?: Record<string, string | number | boolean | null>;
}

export interface TicketStatusTransitionOption {
    fromStatusId: number;
    toStatusId: number;
    fromStatusName: string;
    toStatusName: string;
}

export interface PortalSlaVisibility {
    showReactionTime: boolean;
    showResolutionTime: boolean;
}

export interface TicketComment {
    id: string;
    author: string;
    message: string;
    createdAt: string;
    internal: boolean;
    attachments: string[];
    attachmentRecords?: TicketAttachment[];
}

export interface TicketAttachment {
    id: string;
    fileName: string;
}

export interface TicketHistory {
    id: string;
    event: string;
    actor: string;
    createdAt: string;
}

export interface TicketType {
    id: string;
    name: string;
    portalAvailable: boolean;
    repair: boolean;
    builtIn?: boolean;
    slaEnabled: boolean;
    reactionSla: string;
    resolutionSla: string;
    slaByCriticality?: Record<string, { reaction: string; resolution: string; disabled?: boolean }>;
    slaValues?: { criticalityLevelId: number | null; criticalityName: string; reactionTimeMinutes: number | null; resolutionTimeMinutes: number | null; isDisabled: boolean }[];
    activeTicketCount?: number;
}

export interface CriticalityLevelOption {
    id: number;
    code: string;
    name: string;
    sortOrder: number;
    isActive: boolean;
    assignedTicketCount: number;
    canDelete: boolean;
}

export interface PortalTicketType {
    id: number;
    name: string;
    repair?: boolean;
}

export interface TicketFormType {
    id: string;
    name: string;
    code?: string | null;
    isBuiltIn?: boolean;
    isPortalAvailable?: boolean;
}

export interface RequesterOption {
    id: number;
    username: string;
    fullName: string;
    department: string | null;
    email: string | null;
}

export interface AssetRecord {
    recordId?: string;
    id: string;
    name: string;
    owner: string;
    status: string;
    type: string;
    lifecycle?: AssetLifecycle;
    className?: string;
    warehouse?: string;
    location?: string;
    department?: string;
    attributes?: Record<string, string>;
    inventoryNumber?: string;
    serialNumber?: string;
    assetClassCode?: string;
    warehouseCode?: string | null;
    locationCode?: string | null;
    departmentCode?: string | null;
    assignedUserId?: number | null;
}

export type AssetLifecycle = 'Закуплен' | 'На складе' | 'В эксплуатации' | 'В ремонте' | 'Списан';

export interface AssetHistoryEntry {
    id: string;
    event: string;
    actor: string;
    createdAt: string;
    details: string;
}

export interface AssetMovement {
    id: string;
    kind: string;
    from: string;
    to: string;
    actor: string;
    createdAt: string;
    movementType?: string;
    fromUserId?: number | null;
    toUserId?: number | null;
    fromWarehouseCode?: string | null;
    toWarehouseCode?: string | null;
    fromLocationCode?: string | null;
    toLocationCode?: string | null;
    fromDepartmentCode?: string | null;
    toDepartmentCode?: string | null;
    fromWarehouseName?: string | null;
    toWarehouseName?: string | null;
    fromLocationName?: string | null;
    toLocationName?: string | null;
    fromDepartmentName?: string | null;
    toDepartmentName?: string | null;
}

export interface AssetDetails extends AssetRecord {
    history: AssetHistoryEntry[];
    movements: AssetMovement[];
    relatedTickets: Ticket[];
}

export interface CreateAssetRequest {
    id?: string;
    name: string;
    type: string;
    className: string;
    owner?: string;
    warehouse?: string;
    location?: string;
    department?: string;
    attributes?: Record<string, string>;
    serialNumber?: string;
    assetClassCode?: string;
    warehouseCode?: string | null;
    locationCode?: string | null;
    departmentCode?: string | null;
    assignedUserId?: number | null;
}

export interface AssetMovementRequest {
    kind: string;
    from: string;
    to: string;
    toUserId?: number | null;
    toWarehouseCode?: string | null;
    toLocationCode?: string | null;
    toDepartmentCode?: string | null;
    comment?: string;
}

export interface Escalation {
    reason?: string;
    isMaximumCriticality?: boolean;
    managerUserId?: number | null;
    escalationId: number;
    ticketId: number;
    ticketNumber: string;
    title: string;
    ticketTypeId: number;
    ticketTypeName: string;
    statusId: number;
    statusName: string;
    criticalityLevelId: number | null;
    criticalityName: string | null;
    escalationLevel: number;
    assigneeId: number | null;
    assigneeName: string | null;
    initiatorUserId: number | null;
    initiatorName: string | null;
    escalatedAt: string;
    acceptedByUserId: number | null;
    acceptedAt: string | null;
}

export interface AssignmentHistoryItem {
    ticketId: number;
    ticketNumber: string;
    title: string;
    previousAssigneeId?: number | null;
    previousAssigneeName?: string | null;
    newAssigneeId?: number | null;
    newAssigneeName?: string | null;
    strategy: string;
    openTicketsCount: number;
    createdAt: string;
    actorName: string;
}

export interface AgentGroupOption {
    id: number;
    code: string;
    name: string;
    memberCount: number;
}

export type AssignmentSettingMode = 'auto' | 'manual';
export type AutoAssignmentRole = 'agent' | 'manager' | 'admin';

export interface AssignmentSetting {
    mode: AssignmentSettingMode;
    manualAssignerUserId?: number | null;
    manualAssignerName?: string | null;
    activeAgentsCount: number;
}

export interface AutoAssignResult {
    ticketId: string;
    assigneeId: number;
    assigneeName: string;
    openTicketsCount: number;
    reason: string;
}

export interface OverviewData {
    metrics: { key: string; label: string; value: number }[];
    series: { date: string; endDate: string; resolvedOnTime: number; resolvedOverdue: number }[];
    recentTickets: {
        id: number;
        ticketNumber: string;
        title: string;
        status: string;
        priority: string | null;
        assignee: string | null;
        slaDeadline: string | null;
        slaOverdue: boolean;
        updatedAt: string;
    }[];
    auditEntries: {
        id: number;
        userName: string | null;
        entityType: string;
        entityId: number;
        action: string;
        createdAt: string;
    }[];
}

export interface CreateTicketRequest {
    title: string;
    requester: string;
    category?: string;
    type?: string;
    typeId?: number;
    priority?: string;
    description?: string;
    assetId?: string;
    fields?: Record<string, string | number | boolean | null>;
    requesterLogin?: string;
    requesterId?: number;
}

export interface FormFieldDefinition {
    id: string;
    name: string;
    type: 'string' | 'textarea' | 'number' | 'date' | 'dictionary' | 'asset' | 'file' | 'boolean';
    required: boolean;
    defaultValue?: string;
    validation?: string;
    hint?: string;
    dictionaryCode?: string;
    visibleToRequester: boolean;
    options?: string[];
    conditionFieldId?: string;
    conditionOperator?: 'equals' | 'notEquals' | 'greaterThan';
    conditionValue?: string;
    immutable?: boolean;
}

export interface TicketFormDefinition {
    ticketTypeId: string;
    ticketTypeName: string;
    fields: FormFieldDefinition[];
}

export interface EscalationPolicy {
    ticketTypeId: number;
    ticketTypeName: string;
    onSlaBreach: boolean;
    onManual: boolean;
    isActive: boolean;
    managerUserId: number | null;
}

export interface EscalationManagerOption {
    id: number;
    fullName: string;
    roleName: string;
}

export interface EscalationHistoryRecord {
    state?: keyof typeof escalationLabels;
    id: number;
    ticketNumber: string;
    ticketTitle: string;
    initiator: string;
    reason: string;
    previousCriticality: string | null;
    newCriticality: string | null;
    recipients: string[];
    createdAt: string;
    acceptedBy: string | null;
    acceptedAt: string | null;
}

export interface EscalationHistoryEntry {
    ticketId: string;
    initiator: string;
    createdAt: string;
    previousPriority: string;
    newPriority: string;
    recipients: string[];
}

export type SettingsSection = 'general' | 'schedule' | 'reports' | 'criticality' | 'statuses'
    | 'ticket-types' | 'passwords' | 'portal-sla';

export interface WorkPeriod { start: string; end: string }
export interface AdminSettings {
    calendar?: {
        timeZone: string;
        week: Record<string, WorkPeriod[]>;
        exceptions: { date: string; periods: WorkPeriod[] }[];
    };
    ticketTypes?: TicketType[];
    archivedTicketTypes?: TicketType[];
    assignmentMode: 'automatic' | 'manual';
    manualAssignerUserId?: number | null;
    autoAssignmentRoles?: AutoAssignmentRole[];
    autoAssignmentExcludedUserIds?: number[];
    manager: string;
    slaEnabled: boolean;
    slaMode: '24/7' | 'working-hours';
    workingHours: string;
    workingDays: string[];
    holidays: string[];
    criticalities: string[];
    criticalityLevels?: CriticalityLevelOption[];
    maxCriticalityLevels?: number;
    minCriticalityLevels?: number;
    canManageAdminCreation?: boolean;
    statuses: { id?: number | null; name: string; pausesSla: boolean; immutable: boolean; ticketCount?: number }[];
    statusTransitions: Record<string, string[]>;
    portalSlaFields: string[];
    portalAccounts?: string[];
    engineers?: string[];
    tenantMode?: 'on-premise' | 'saas';
    passwordPolicy?: { minLength: number; requireDigit?: boolean; requireUppercase: boolean; requireLowercase?: boolean; requireSpecial: boolean; expiryDays: number; maxFailedAttempts: number; lockoutMinutes: number };
    disabledDeskPermissions?: string[];
    reportAccessRoles?: string[];
    allowAdminsCreateAdmins?: boolean;
    twoFactorMode?: 'all' | 'admins' | 'optional';
    twoFactorGraceDays?: number;
}

export interface ServiceDeskHeadSetting {
    userId: number | null;
    login: string | null;
    fullName: string | null;
}

export interface TenantAdminCreationPolicy {
    tenantId: number;
    allowAdminsCreateAdmins: boolean;
    twoFactorMode?: 'all' | 'admins' | 'optional';
    twoFactorGraceDays?: number;
}

export interface ReportSummary {
    id: string;
    title: string;
    description: string;
    value: string | number;
    count?: number;
}

export interface ReportDetailColumn {
    key: string;
    label: string;
}

export interface ReportDetailRow {
    values: Record<string, string>;
}

export interface ReportDetail {
    columns: ReportDetailColumn[];
    items: ReportDetailRow[];
    total: number;
    skip: number;
    take: number;
    aggregates?: Record<string, number> | null;
}

export interface PortalTicketRequest extends CreateTicketRequest {
    priority: string;
    type: string;
    description: string;
    assetId?: string;
    attachments?: File[];
}

export interface RepairCloseRequest {
    result: 'В эксплуатацию' | 'На склад' | 'Списать';
    workDescription: string;
    repairToUserId?: number | null;
    repairToWarehouseCode?: string | null;
}

export interface CreatePortalAccountRequest {
    username: string;
    temporaryPassword: string;
}

export interface TenantRecord {
    id: number;
    code: string;
    name: string;
    isActive: boolean;
    createdAt: string;

    // Лимиты
    maxUsers: number;
    maxAssets: number;
    maxTickets: number;

    // Блокировки
    isBlocked: boolean;
    blockReason?: string;
    blockedAt?: string;
    blockedUntil?: string;

    // Статистика
    currentUserCount: number;
    currentAssetCount: number;
    currentTicketCount: number;
    inactiveUserCount: number;
    blockedUserCount: number;
    lockedActiveUserCount: number;
    activeUsersWithMfa: number;
    mfaCoveragePercentage: number;
    openTicketCount: number;
    closedTicketCount: number;
    overdueSlaTicketCount: number;
    ticketsCreatedLast7Days: number;
    ticketsCreatedLast30Days: number;
    lastActivityAt: string | null;
    ticketStatusCounts: TenantTicketStatusCount[];
    firstAdmin?: TenantAdminContact | null;

    // Вычисляемые проценты
    usersPercentage: number;
    assetsPercentage: number;
    ticketsPercentage: number;
}

export interface TenantTicketStatusCount {
    code: string;
    name: string;
    count: number;
}

export interface TenantAdminContact {
    userId: number;
    login: string;
    fullName: string;
    email: string;
    role: string;
    isActive: boolean;
    isBlocked: boolean;
    isMfaEnabled: boolean;
}

export interface ResetTenantOwnerPasswordResponse {
    tenantId: number;
    ownerUserId: number;
    temporaryPassword: string;
}

export interface TenantUserQuota {
    tenantId: number;
    tenantName: string;
    activeUserCount: number;
    maxUsers: number;
    usersOverLimit: number;
    usersEligibleForDeactivation: number;
    graceEndsAt: string | null;
}

export interface CreateTenantRequest {
    name: string;
    firstAdminLogin: string;
    firstAdminEmail: string;
    firstAdminFullName: string;
    firstAdminPassword: string;
    maxUsers?: number;
    maxAssets?: number;
    maxTickets?: number;
}

export interface UpdateTenantRequest {
    maxUsers?: number;
    maxAssets?: number;
    maxTickets?: number;
}

export interface UpdateTenantStatusRequest {
    isActive: boolean;
}

export interface BlockTenantRequest {
    reason?: string;
    blockedUntil?: string;
}

export interface UnblockTenantRequest {
    note?: string;
}

export interface SystemRoleOption {
    id: number;
    code: string;
    name: string;
}

export interface UserRecord {
    id: number;
    fullName: string;
    email: string;
    username: string;
    department: string;
    managerId: number | null;
    isActive: boolean;
    roleIds: number[];
}

export interface CreateUserRequest {
    fullName: string;
    email: string;
    username: string;
    password: string;
    department: string;
    managerId: number | null;
    tenantId: number | null;
    isManager: boolean;
    roleIds: number[];
}

export interface AssetClassAttributeOption {
    code: string;
    name: string;
    dataType: string;
    required: boolean;
    defaultValue?: string;
    options: string[];
}

export interface AssetClassOption {
    id: number;
    code: string;
    name: string;
    active: boolean;
    attributes: AssetClassAttributeOption[];
}
