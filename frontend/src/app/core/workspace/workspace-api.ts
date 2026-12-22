import { Observable } from 'rxjs';
import {
    AssetRecord,
    AssetDetails,
    AssetMovementRequest,
    AssetClassOption,
    CreateTicketRequest,
    CreateAssetRequest,
    CreatePortalAccountRequest,
    CreateTenantRequest,
    UpdateTenantRequest,
    BlockTenantRequest,
    UnblockTenantRequest,
    AdminSettings,
    SettingsSection,
    ServiceDeskHeadSetting,
    EscalationHistoryEntry,
    EscalationHistoryRecord,
    EscalationManagerOption,
    EscalationPolicy,
    Escalation,
    AssignmentSetting,
    AssignmentSettingMode,
    AssignmentHistoryItem,
    AgentGroupOption,
    AutoAssignResult,
    FormFieldDefinition,
    OverviewData,
    PortalTicketType,
    RequesterOption,
    PortalTicketRequest,
    RepairCloseRequest,
    ReportSummary,
    ReportDetail,
    TicketFormDefinition,
    Ticket,
    TicketAttachment,
    TicketComment,
    TicketHistory,
    TicketType,
    TicketFormType,
    TenantRecord,
    ResetTenantOwnerPasswordResponse,
    CreateUserRequest,
    SystemRoleOption,
    UserRecord,
} from './workspace.models';

export abstract class WorkspaceApi {
    abstract readonly supportsTicketTypeConfiguration: boolean;
    abstract getOverview(periodDays?: number, timeZoneId?: string): Observable<OverviewData>;
    abstract getTickets(includeClosed?: boolean, statusCodes?: string[], search?: string): Observable<Ticket[]>;
    abstract getAssets(includeWrittenOff?: boolean, stages?: string[], search?: string): Observable<AssetRecord[]>;
    abstract getAssetClasses(): Observable<AssetClassOption[]>;
    abstract getEscalations(): Observable<Escalation[]>;
    abstract rejectEscalation(ticketRef: string, escalationId: number, reason: string): Observable<void>;
    abstract getEscalationAssignees(): Observable<{ id: number; name: string }[]>;
    abstract acceptEscalation(ticketRef: string, escalationId?: number, assigneeId?: number): Observable<void>;
    abstract createTicket(request: CreateTicketRequest): Observable<Ticket>;
    abstract getTicketTypes(): Observable<TicketType[]>;
    abstract saveTicketTypes(ticketTypes: TicketType[]): Observable<TicketType[]>;
    abstract changeTicketStatus(ticketId: string, statusId: number): Observable<Ticket>;
    abstract assignTicket(ticketId: string, assigneeId: number): Observable<Ticket>;
    abstract autoAssignTicket(ticketId: string): Observable<AutoAssignResult>;
    abstract getAssignmentSetting(): Observable<AssignmentSetting>;
    abstract saveAssignmentSetting(mode: 'auto' | 'manual'): Observable<AssignmentSetting>;

    abstract saveAssignmentSettingWithAssigner(
        mode: 'auto' | 'manual',
        manualAssignerUserId?: number | null,
    ): Observable<AssignmentSetting>;
    abstract getAssignmentHistory(assigneeId?: number): Observable<AssignmentHistoryItem[]>;
    abstract getAgentGroups(): Observable<AgentGroupOption[]>;
    abstract changeTicketPriority(ticketId: string, priority: string): Observable<Ticket>;
    abstract getTicketComments(ticketId: string): Observable<TicketComment[]>;
    abstract getTicketHistory(ticketId: string): Observable<TicketHistory[]>;
    abstract addTicketComment(ticketId: string, comment: Omit<TicketComment, 'id' | 'createdAt' | 'attachments' | 'attachmentRecords'>, attachments: File[]): Observable<TicketComment>;
    abstract downloadTicketAttachment(ticketId: string, attachment: TicketAttachment): Observable<Blob>;
    abstract escalateTicket(ticketId: string, initiator: string): Observable<EscalationHistoryEntry>;
    abstract getAssetDetails(assetId: string): Observable<AssetDetails>;
    abstract createAsset(request: CreateAssetRequest): Observable<AssetDetails>;
    abstract updateAsset(assetId: string, changes: Partial<CreateAssetRequest>): Observable<AssetDetails>;
    abstract deleteAsset(assetId: string): Observable<void>;
    abstract moveAsset(assetId: string, request: AssetMovementRequest): Observable<AssetDetails>;
    abstract createRepairTicket(assetId: string, title: string): Observable<Ticket>;
    abstract closeRepairTicket(ticketId: string, request: RepairCloseRequest): Observable<Ticket>;
    abstract getFormTicketTypes(): Observable<TicketFormType[]>;
    abstract getFormTemplate(ticketTypeId: string, includeCommon?: boolean): Observable<TicketFormDefinition>;
    abstract getForms(): Observable<TicketFormDefinition[]>;
    abstract saveForm(form: TicketFormDefinition): Observable<TicketFormDefinition>;
    abstract getEscalationPolicies(): Observable<EscalationPolicy[]>;
    abstract saveEscalationPolicies(policies: EscalationPolicy[]): Observable<EscalationPolicy[]>;
    abstract getEscalationManagerOptions(): Observable<EscalationManagerOption[]>;
    abstract getEscalationHistory(): Observable<EscalationHistoryRecord[]>;
    abstract getAdminSettings(): Observable<AdminSettings>;
    abstract saveAdminSettings(settings: AdminSettings, ticketTypes?: TicketType[], section?: SettingsSection): Observable<AdminSettings>;
    abstract getServiceDeskHead(): Observable<ServiceDeskHeadSetting>;
    abstract saveServiceDeskHead(userId: number): Observable<ServiceDeskHeadSetting>;
    abstract getReports(from?: string, to?: string): Observable<ReportSummary[]>;
    abstract getReportDetails(reportType: string, from: string | undefined, to: string | undefined, skip: number, take: number): Observable<ReportDetail>;
    abstract downloadReportCsv(reportType: string, from: string | undefined, to: string | undefined): Observable<Blob>;
    abstract getPortalTickets(): Observable<Ticket[]>;
    abstract getPortalTicketTypes(): Observable<PortalTicketType[]>;
    abstract getRepairAssets(): Observable<AssetRecord[]>;
    abstract getRequesters(): Observable<RequesterOption[]>;
    abstract createPortalTicket(request: PortalTicketRequest): Observable<Ticket>;
    abstract addPortalComment(ticketId: string, message: string, attachments: File[]): Observable<TicketComment>;
    abstract reviewPortalTicket(ticketId: string, accepted: boolean, comment?: string): Observable<Ticket>;
    abstract createPortalAccount(request: CreatePortalAccountRequest): Observable<string>;
    abstract getTenants(): Observable<TenantRecord[]>;
    abstract getTenant(tenantId: number): Observable<TenantRecord>;
    abstract resetTenantOwnerPassword(tenantId: number): Observable<ResetTenantOwnerPasswordResponse>;
    abstract resetTenantOwnerMfa(tenantId: number): Observable<{ message: string }>;
    abstract createTenant(request: CreateTenantRequest): Observable<TenantRecord>;
    abstract updateTenant(tenantId: number, request: UpdateTenantRequest): Observable<TenantRecord>;
    abstract setTenantActive(tenantId: number, isActive: boolean): Observable<TenantRecord>;
    abstract blockTenant(tenantId: number, request: BlockTenantRequest): Observable<TenantRecord>;
    abstract unblockTenant(tenantId: number): Observable<TenantRecord>;
    abstract deleteTenant(tenantId: number): Observable<void>;
    abstract getUsers(allPages?: boolean): Observable<UserRecord[]>;
    abstract getSystemRoles(): Observable<SystemRoleOption[]>;
    abstract createUser(request: CreateUserRequest): Observable<UserRecord>;
    abstract setUserActive(userId: number, isActive: boolean): Observable<UserRecord>;
}
