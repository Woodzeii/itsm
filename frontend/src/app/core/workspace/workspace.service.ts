import { Injectable, inject } from '@angular/core';
import { WorkspaceApi } from './workspace-api';
import { AssignmentSettingMode } from './workspace.models';
import {
    AdminSettings,
    SettingsSection,
    ServiceDeskHeadSetting,
    AssetMovementRequest,
    AssetClassOption,
    CreateAssetRequest,
    CreatePortalAccountRequest,
    CreateTenantRequest,
    UpdateTenantRequest,
    BlockTenantRequest,
    UnblockTenantRequest,
    CreateUserRequest,
    CreateTicketRequest,
    EscalationPolicy,
    EscalationManagerOption,
    EscalationHistoryRecord,
    PortalTicketRequest,
    RepairCloseRequest,
    TicketFormDefinition,
    TicketType,
    TenantRecord,
    ResetTenantOwnerPasswordResponse,
    SystemRoleOption,
    UserRecord,
} from './workspace.models';

@Injectable({ providedIn: 'root' })
export class WorkspaceService {
    private readonly api = inject(WorkspaceApi);

    get supportsTicketTypeConfiguration() { return this.api.supportsTicketTypeConfiguration; }
    getOverview(periodDays?: number, timeZoneId?: string) { return this.api.getOverview(periodDays, timeZoneId); }
    getTickets(includeClosed = false, statusCodes?: string[], search?: string) { return this.api.getTickets(includeClosed, statusCodes, search); }
    getAssets(includeWrittenOff = false, stages?: string[], search?: string) { return this.api.getAssets(includeWrittenOff, stages, search); }
    getAssetClasses() { return this.api.getAssetClasses(); }
    getEscalations() { return this.api.getEscalations(); }
    rejectEscalation(ticketRef: string, escalationId: number, reason: string) { return this.api.rejectEscalation(ticketRef, escalationId, reason); }
    getEscalationAssignees() { return this.api.getEscalationAssignees(); }
    acceptEscalation(ticketRef: string, escalationId?: number, assigneeId?: number) {
        return this.api.acceptEscalation(ticketRef, escalationId, assigneeId);
    }
    createTicket(request: CreateTicketRequest) { return this.api.createTicket(request); }
    getTicketTypes() { return this.api.getTicketTypes(); }
    saveTicketTypes(types: TicketType[]) { return this.api.saveTicketTypes(types); }
    changeTicketStatus(ticketId: string, statusId: number) { return this.api.changeTicketStatus(ticketId, statusId); }
    assignTicket(ticketId: string, assigneeId: number) { return this.api.assignTicket(ticketId, assigneeId); }
    autoAssignTicket(ticketId: string) { return this.api.autoAssignTicket(ticketId); }
    getAssignmentSetting() { return this.api.getAssignmentSetting(); }
    saveAssignmentSetting(mode: 'auto' | 'manual') { return this.api.saveAssignmentSetting(mode); }

    saveAssignmentSettingWithAssigner(mode: AssignmentSettingMode, manualAssignerUserId?: number | null) {
        return this.api.saveAssignmentSettingWithAssigner(mode, manualAssignerUserId);
    }
    getAssignmentHistory(assigneeId?: number) { return this.api.getAssignmentHistory(assigneeId); }
    getAgentGroups() { return this.api.getAgentGroups(); }
    changeTicketPriority(ticketId: string, priority: string) { return this.api.changeTicketPriority(ticketId, priority); }
    getTicketComments(ticketId: string) { return this.api.getTicketComments(ticketId); }
    addTicketComment(ticketId: string, comment: Parameters<typeof this.api.addTicketComment>[1], attachments: File[]) { return this.api.addTicketComment(ticketId, comment, attachments); }
    downloadTicketAttachment(ticketId: string, attachment: Parameters<typeof this.api.downloadTicketAttachment>[1]) { return this.api.downloadTicketAttachment(ticketId, attachment); }
    escalateTicket(ticketId: string, initiator: string) { return this.api.escalateTicket(ticketId, initiator); }
    getAssetDetails(assetId: string) { return this.api.getAssetDetails(assetId); }
    createAsset(request: CreateAssetRequest) { return this.api.createAsset(request); }
    updateAsset(assetId: string, changes: Partial<CreateAssetRequest>) { return this.api.updateAsset(assetId, changes); }
    deleteAsset(assetId: string) { return this.api.deleteAsset(assetId); }
    moveAsset(assetId: string, request: AssetMovementRequest) { return this.api.moveAsset(assetId, request); }
    createRepairTicket(assetId: string, title: string) { return this.api.createRepairTicket(assetId, title); }
    closeRepairTicket(ticketId: string, request: RepairCloseRequest) { return this.api.closeRepairTicket(ticketId, request); }
    getFormTicketTypes() { return this.api.getFormTicketTypes(); }
    getFormTemplate(ticketTypeId: string, includeCommon = true) { return this.api.getFormTemplate(ticketTypeId, includeCommon); }
    getForms() { return this.api.getForms(); }
    saveForm(form: TicketFormDefinition) { return this.api.saveForm(form); }
    getEscalationPolicies() { return this.api.getEscalationPolicies(); }
    saveEscalationPolicies(policies: EscalationPolicy[]) { return this.api.saveEscalationPolicies(policies); }
    getEscalationManagerOptions() { return this.api.getEscalationManagerOptions(); }
    getEscalationHistory() { return this.api.getEscalationHistory(); }
    getAdminSettings() { return this.api.getAdminSettings(); }
    saveAdminSettings(settings: AdminSettings, ticketTypes?: TicketType[], section?: SettingsSection) { return this.api.saveAdminSettings(settings, ticketTypes, section); }
    getServiceDeskHead() { return this.api.getServiceDeskHead(); }
    saveServiceDeskHead(userId: number) { return this.api.saveServiceDeskHead(userId); }
    getReports(from?: string, to?: string) { return this.api.getReports(from, to); }
    getReportDetails(reportType: string, from: string | undefined, to: string | undefined, skip: number, take: number) {
        return this.api.getReportDetails(reportType, from, to, skip, take);
    }
    downloadReportCsv(reportType: string, from: string | undefined, to: string | undefined) {
        return this.api.downloadReportCsv(reportType, from, to);
    }
    getPortalTickets() { return this.api.getPortalTickets(); }
    getPortalTicketTypes() { return this.api.getPortalTicketTypes(); }
    getRepairAssets() { return this.api.getRepairAssets(); }
    getRequesters() { return this.api.getRequesters(); }
    createPortalTicket(request: PortalTicketRequest) { return this.api.createPortalTicket(request); }
    addPortalComment(ticketId: string, message: string, attachments: File[]) { return this.api.addPortalComment(ticketId, message, attachments); }
    reviewPortalTicket(ticketId: string, accepted: boolean, comment?: string) { return this.api.reviewPortalTicket(ticketId, accepted, comment); }
    createPortalAccount(request: CreatePortalAccountRequest) { return this.api.createPortalAccount(request); }
    getTenants() { return this.api.getTenants(); }
    getTenant(tenantId: number) { return this.api.getTenant(tenantId); }
    resetTenantOwnerPassword(tenantId: number) { return this.api.resetTenantOwnerPassword(tenantId); }
    resetTenantOwnerMfa(tenantId: number) { return this.api.resetTenantOwnerMfa(tenantId); }
    createTenant(request: CreateTenantRequest) { return this.api.createTenant(request); }
    updateTenant(tenantId: number, request: UpdateTenantRequest) { return this.api.updateTenant(tenantId, request); }
    setTenantActive(tenantId: number, isActive: boolean) { return this.api.setTenantActive(tenantId, isActive); }
    blockTenant(tenantId: number, request: BlockTenantRequest) { return this.api.blockTenant(tenantId, request); }
    unblockTenant(tenantId: number) { return this.api.unblockTenant(tenantId); }
    deleteTenant(tenantId: number) { return this.api.deleteTenant(tenantId); }
    getUsers(allPages?: boolean) { return this.api.getUsers(allPages); }
    getSystemRoles() { return this.api.getSystemRoles(); }
    createUser(request: CreateUserRequest) { return this.api.createUser(request); }
    setUserActive(userId: number, isActive: boolean) { return this.api.setUserActive(userId, isActive); }
}
