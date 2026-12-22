import { Injectable, inject } from '@angular/core';
import { EMPTY, expand, forkJoin, map, Observable, of, reduce, switchMap, throwError } from 'rxjs';
import { HttpClient, HttpParams } from '@angular/common/http';
import { WorkspaceApi } from './workspace-api';
import { AssetLifecycle } from './workspace.models';
import { environment } from '../../../environments/environment';
import {
    AdminSettings,
    SettingsSection,
    ServiceDeskHeadSetting,
    AssetDetails,
    AssetClassOption,
    AssetMovementRequest,
    AssetRecord,
    CreateAssetRequest,
    CreateTenantRequest,
    UpdateTenantRequest,
    BlockTenantRequest,
    UnblockTenantRequest,
    CreatePortalAccountRequest,
    CreateTicketRequest,
    EscalationHistoryEntry,
    EscalationHistoryRecord,
    EscalationManagerOption,
    EscalationPolicy,
    Escalation,
    AssignmentSetting,
    AutoAssignResult,
    AssignmentHistoryItem,
    AgentGroupOption,
    AssignmentSettingMode,
    FormFieldDefinition,
    OverviewData,
    PortalTicketType,
    PortalTicketRequest,
    PortalSlaVisibility,
    RequesterOption,
    RepairCloseRequest,
    ReportSummary,
    ReportDetail,
    TicketComment,
    TicketHistory,
    TicketAttachment,
    TicketStatusTransitionOption,
    TicketFormDefinition,
    TicketFormType,
    Ticket,
    TicketType,
    TenantRecord,
    ResetTenantOwnerPasswordResponse,
    TenantAdminCreationPolicy,
    CreateUserRequest,
    SystemRoleOption,
    UserRecord,
} from './workspace.models';

@Injectable({ providedIn: 'root' })
export class HttpWorkspaceApiService extends WorkspaceApi {
    readonly supportsTicketTypeConfiguration = true;

    private readonly http = inject(HttpClient);
    private readonly baseUrl = environment.apiBaseUrl;
    private readonly typeIds = new Map<string, number>();
    private readonly statusIds = new Map<string, number>();
    private readonly assigneeIds = new Map<string, number>();
    private readonly assetClassCodes = new Map<string, string>();
    private readonly assigneeNames = new Map<string, string>();
    private assignableAssignees: BackendTicketLookups['assignees'] = [];

    getOverview(periodDays = 7, timeZoneId = 'UTC') {
        return this.http.get<OverviewData>(`${this.baseUrl}/dashboard/overview`, {
            params: { periodDays, timeZoneId },
        });
    }
    getTickets(includeClosed = false, statusCodes?: string[], search?: string) {
        let params = new HttpParams();
        if (includeClosed) params = params.set('includeClosed', 'true');
        for (const code of statusCodes ?? []) params = params.append('statusCodes', code);
        if (search?.trim()) params = params.set('search', search.trim());
        return this.http.get<BackendTicket[]>(`${this.baseUrl}/tickets`, { params }).pipe(
            map(tickets => {
                tickets.forEach(ticket => this.rememberLookups(ticket));
                return tickets.map(toTicket);
            }),
        );
    }
    getAssets(includeWrittenOff = false, stages?: string[], search?: string) {
        let params = new HttpParams();
        if (includeWrittenOff) params = params.set('includeWrittenOff', 'true');
        if (search?.trim()) params = params.set('search', search.trim());
        for (const stage of stages ?? []) params = params.append('stages', stage);
        return this.http.get<BackendAsset[]>(`${this.baseUrl}/assets`, { params }).pipe(
            map(assets => assets.map(asset => {
                if (asset.assetClassName) {
                    if (asset.assetClassCode) {
                        this.assetClassCodes.set(asset.assetClassName.toLocaleLowerCase(), asset.assetClassCode);
                    }
                }
                return toAssetRecord(asset);
            })),
        );
    }
    getAssetClasses() {
        return this.http.get<{ id: number; code: string; name: string; isActive: boolean }[]>(`${this.baseUrl}/asset-classes`).pipe(
            switchMap(classes => {
                classes.forEach(assetClass => this.assetClassCodes.set(assetClass.name.toLocaleLowerCase(), assetClass.code));
                if (!classes.length) return of([] as AssetClassOption[]);
                const requests = classes.map(assetClass => this.http
                    .get<{ code: string; name: string; dataType: string; isRequired: boolean; defaultValue: string | null; options: string | null }[]>(`${this.baseUrl}/asset-classes/${assetClass.id}/attributes`)
                    .pipe(map(attributes => ({
                        id: assetClass.id,
                        code: assetClass.code,
                        name: assetClass.name,
                        active: assetClass.isActive,
                        attributes: attributes.map(attribute => ({
                            code: attribute.code,
                            name: attribute.name,
                            dataType: attribute.dataType,
                            required: attribute.isRequired,
                            defaultValue: attribute.defaultValue ?? undefined,
                            options: parseOptions(attribute.options),
                        })),
                    } satisfies AssetClassOption))));
                return forkJoin(requests);
            }),
        );
    }
    getEscalations() {
        return this.http.get<Escalation[]>(`${this.baseUrl}/escalations`);
    }
    rejectEscalation(ticketRef: string, escalationId: number, reason: string) {
        return this.http.post<void>(
            `${this.baseUrl}/tickets/${encodeURIComponent(ticketRef)}/escalation/reject`,
            { escalationId, reason },
        );
    }
    getEscalationAssignees() {
        return this.getTicketLookups().pipe(map(lookups => lookups.assignees));
    }
    acceptEscalation(ticketRef: string, escalationId?: number, assigneeId?: number) {
        return this.http
            .post<unknown>(`${this.baseUrl}/tickets/${encodeURIComponent(ticketRef)}/escalation/accept`, { escalationId, assigneeId })
            .pipe(map((): void => undefined));
    }
    createTicket(request: CreateTicketRequest) {
        const typeId = request.typeId
            ?? (request.type ? this.resolveId(request.type, this.typeIds) : undefined);
        if (!typeId) {
            return throwError(() => new Error(
                'Не удалось определить typeId: загрузите типы заявок или очередь перед созданием.',
            ));
        }

        const assetId = request.assetId ? Number(request.assetId) : null;
        const body = {
            title: request.title,
            description: request.description?.trim() || request.title,
            typeId,
            priority: request.priority?.trim() || 'Средний',
            assetId: assetId !== null && Number.isFinite(assetId) ? assetId : null,
            requesterId: request.requesterId ?? null,
            customFieldsData: request.fields ?? null,
        };

        return this.http.post<BackendTicket>(`${this.baseUrl}/tickets`, body).pipe(map(toTicket));
    }
    getTicketTypes() {
        return this.http.get<BackendTicketType[]>(`${this.baseUrl}/ticket-types`)
            .pipe(map(types => types.map(toTicketType)));
    }
    saveTicketTypes(ticketTypes: TicketType[]) {
        const requests: Observable<BackendTicketType>[] = ticketTypes.map(type => this.saveTicketType(type));
        return requests.length ? forkJoin(requests).pipe(map(types => types.map(toTicketType))) : of([] as TicketType[]);
    }
    private saveTicketType(type: TicketType): Observable<BackendTicketType> {
        const persistedId = persistedTicketTypeId(type.id);
        const body = { name: type.name, isPortalAvailable: type.portalAvailable, isSlaEnabled: type.slaEnabled };
        return persistedId === null
            ? this.http.post<BackendTicketType>(`${this.baseUrl}/ticket-types`, { ...body, code: ticketTypeCode(type.name) })
            : this.http.put<BackendTicketType>(`${this.baseUrl}/ticket-types/${persistedId}`, body);
    }
    changeTicketStatus(ticketId: string, statusId: number) {
        return this.http
            .put<BackendTicket>(`${this.baseUrl}/tickets/${ticketId}/status`, { statusId })
            .pipe(map(toTicket));
    }
    assignTicket(ticketId: string, assigneeId: number) {
        return this.http
            .post<BackendTicket>(`${this.baseUrl}/tickets/${ticketId}/assign`, { assigneeId })
            .pipe(map(toTicket));
    }
    autoAssignTicket(ticketId: string) {
        return this.http
            .post<{ ticketId?: number; assigneeId?: number; assigneeName?: string; openTicketsCount?: number; reason?: string }>(
                `${this.baseUrl}/tickets/${ticketId}/auto-assign`,
                null,
            )
            .pipe(map(result => ({
                ticketId: String(result.ticketId ?? ticketId),
                assigneeId: result.assigneeId ?? 0,
                assigneeName: result.assigneeName ?? '',
                openTicketsCount: result.openTicketsCount ?? 0,
                reason: result.reason ?? '',
            } satisfies AutoAssignResult)));
    }
    getAssignmentSetting() {
        return this.http
            .get<BackendAssignmentSetting>(`${this.baseUrl}/tickets/assignment-setting`)
            .pipe(map(toAssignmentSetting));
    }
    saveAssignmentSetting(mode: 'auto' | 'manual') {
        return this.http
            .put<BackendAssignmentSetting>(`${this.baseUrl}/tickets/assignment-setting`, { mode })
            .pipe(map(toAssignmentSetting));
    }
    saveAssignmentSettingWithAssigner(mode: AssignmentSettingMode, manualAssignerUserId?: number | null) {
        return this.http
            .put<BackendAssignmentSetting>(`${this.baseUrl}/tickets/assignment-setting`, {
                mode,
                manualAssignerUserId: manualAssignerUserId ?? null,
            })
            .pipe(map(toAssignmentSetting));
    }
    getAssignmentHistory(assigneeId?: number) {
        const query = assigneeId != null ? `?assigneeId=${assigneeId}` : '';
        return this.http
            .get<BackendAssignmentHistoryItem[]>(`${this.baseUrl}/tickets/assignment-history${query}`)
            .pipe(map(items => items.map(toAssignmentHistoryItem)));
    }
    getAgentGroups() {
        return this.http
            .get<{ id?: number; code?: string; name?: string; memberCount?: number }[]>(`${this.baseUrl}/tickets/assignment-groups`)
            .pipe(map(groups => groups.map(group => ({
                id: group.id ?? 0,
                code: group.code ?? '',
                name: group.name ?? '',
                memberCount: group.memberCount ?? 0,
            } satisfies AgentGroupOption))));
    }
    changeTicketPriority(ticketId: string, priority: string) {
        return this.http
            .put<BackendTicket>(`${this.baseUrl}/tickets/${ticketId}`, { priority })
            .pipe(map(toTicket));
    }
    getTicketComments(ticketId: string) {
        return this.http.get<BackendTicketMessage[]>(`${this.baseUrl}/tickets/${ticketId}/messages`)
            .pipe(map(messages => messages.map(toTicketComment)));
    }
    getTicketCommentsPage(ticketId: string, skip: number, take: number) {
        return this.http.get<BackendTicketMessage[]>(`${this.baseUrl}/tickets/${ticketId}/messages`, { params: { skip, take } })
            .pipe(map(messages => messages.map(toTicketComment)));
    }
    getTicketHistory(ticketId: string) {
        return this.http.get<BackendTicketHistory[]>(`${this.baseUrl}/tickets/${ticketId}/history`)
            .pipe(map(history => history.map(item => ({
                id: String(item.id),
                event: item.event,
                actor: item.actor,
                createdAt: item.createdAt,
            }))));
    }
    getTicketHistoryPage(ticketId: string, skip: number, take: number) {
        return this.http.get<BackendTicketHistory[]>(`${this.baseUrl}/tickets/${ticketId}/history`, { params: { skip, take } })
            .pipe(map(history => history.map(item => ({
                id: String(item.id),
                event: item.event,
                actor: item.actor,
                createdAt: item.createdAt,
            }))));
    }
    addTicketComment(
        ticketId: string,
        comment: Omit<TicketComment, 'id' | 'createdAt' | 'attachments' | 'attachmentRecords'>,
        attachments: File[],
    ) {
        return this.postTicketComment(ticketId, comment.message, comment.internal, attachments);
    }
    downloadTicketAttachment(ticketId: string, attachment: TicketAttachment) {
        return this.http.get(`${this.baseUrl}/tickets/${ticketId}/attachments/${attachment.id}`, {
            responseType: 'blob',
        });
    }
    escalateTicket(ticketId: string, initiator: string) {
        return this.http
            .post<BackendTicketEscalation>(`${this.baseUrl}/tickets/${encodeURIComponent(ticketId)}/escalate`, null)
            .pipe(map(escalation => toEscalationHistory(escalation, initiator)));
    }
    getAssetDetails(assetId: string) {
        return this.http
            .get<BackendAssetDetail>(`${this.baseUrl}/assets/${assetId}`)
            .pipe(map(detail => {
                for (const ticket of detail.relatedTickets ?? []) {
                    if (ticket.typeName && ticket.typeId != null) {
                        this.typeIds.set(ticket.typeName.toLocaleLowerCase(), ticket.typeId);
                    }
                    if (ticket.statusName && ticket.statusId != null) {
                        this.statusIds.set(ticket.statusName.toLocaleLowerCase(), ticket.statusId);
                    }
                }
                return toAssetDetails(detail);
            }));
    }
    createAsset(request: CreateAssetRequest) {
        const assetClassCode = request.assetClassCode ?? this.resolveAssetClassCode(request.className);
        if (!assetClassCode) {
            return throwError(() => new Error('Не удалось определить класс актива. Обновите список классов.'));
        }

        const body = {
            name: request.name?.trim(),
            inventoryNumber: request.id?.trim() || null,
            serialNumber: request.serialNumber?.trim() || null,
            assetClassCode,
            warehouseCode: request.warehouseCode ?? null,
            locationCode: request.locationCode ?? null,
            departmentCode: request.departmentCode ?? null,
            attributes: request.attributes ?? null,
        };

        return this.http.post<BackendAsset>(`${this.baseUrl}/assets`, body).pipe(
            switchMap(created => this.getAssetDetails(String(created.id))),
        );
    }
    updateAsset(assetId: string, changes: Partial<CreateAssetRequest>) {
        const body = {
            name: changes.name,
            inventoryNumber: changes.id,
            serialNumber: changes.serialNumber,
            assetClassCode: changes.assetClassCode ?? this.resolveAssetClassCode(changes.className),
            warehouseCode: changes.warehouseCode,
            locationCode: changes.locationCode,
            departmentCode: changes.departmentCode,
            attributes: changes.attributes ?? null,
        };

        return this.http.put<BackendAsset>(`${this.baseUrl}/assets/${assetId}`, body).pipe(
            switchMap(() => this.getAssetDetails(assetId)),
        );
    }
    deleteAsset(assetId: string) { return this.http.delete<void>(`${this.baseUrl}/assets/${assetId}`); }
    moveAsset(assetId: string, request: AssetMovementRequest) {
        const movementType = this.resolveMovementType(request.kind);
        if (!movementType) {
            return throwError(() => new Error(`Не удалось определить тип движения: ${request.kind}.`));
        }

        const body = {
            movementType,
            toUserId: request.toUserId ?? null,
            toWarehouseCode: request.toWarehouseCode ?? null,
            toLocationCode: request.toLocationCode ?? null,
            toDepartmentCode: request.toDepartmentCode ?? null,
            comment: request.comment?.trim()
                || (request.from.trim() && request.to.trim() ? `${request.from.trim()} → ${request.to.trim()}` : null),
        };

        return this.http.post(`${this.baseUrl}/assets/${assetId}/movements`, body).pipe(
            switchMap(() => this.getAssetDetails(assetId)),
        );
    }
    createRepairTicket(assetId: string, title: string) {
        return this.getTicketLookups().pipe(
            switchMap(lookups => {
                const repairType = lookups.types.find(type => type.code.toLocaleLowerCase() === 'repair');
                if (!repairType) {
                    return throwError(() => new Error('В backend не найден тип заявки на ремонт.'));
                }

                return this.createTicket({
                    title,
                    requester: '',
                    typeId: repairType.id,
                    priority: 'Средний',
                    assetId,
                });
            }),
        );
    }
    closeRepairTicket(ticketId: string, request: RepairCloseRequest) {
        return this.getTicketLookups().pipe(
            switchMap(lookups => {
                const closedStatus = lookups.statuses.find(status => status.code.toLocaleLowerCase() === 'closed');
                if (!closedStatus) {
                    return throwError(() => new Error('В backend не найден закрытый статус заявки.'));
                }

                return this.http
                    .put<BackendTicket>(`${this.baseUrl}/tickets/${ticketId}/status`, {
                        statusId: closedStatus.id,
                        repairResolution: request.workDescription,
                        repairOutcome: repairOutcome(request.result),
                        repairToUserId: request.result === 'В эксплуатацию' ? request.repairToUserId ?? null : null,
                        repairToWarehouseCode: request.result === 'На склад' ? request.repairToWarehouseCode ?? null : null,
                    })
                    .pipe(map(toTicket));
            }),
        );
    }
    getFormTicketTypes(): Observable<TicketFormType[]> {
        return this.http.get<unknown>(`${this.baseUrl}/ticket-types`).pipe(map(parseTicketFormTypes));
    }

    getFormTemplate(ticketTypeId: string, includeCommon = true): Observable<TicketFormDefinition> {
        if (ticketTypeId === 'common') {
            return this.http.get<unknown>(`${this.baseUrl}/form-templates/common`)
                .pipe(map(response => parseTicketFormDefinition(response, ticketTypeId)));
        }
        const id = Number(ticketTypeId);
        if (!Number.isSafeInteger(id) || id < 1) {
            return throwError(() => new Error('Выбран некорректный тип заявки.'));
        }

        return this.http.get<unknown>(`${this.baseUrl}/form-templates/${id}`, {
            params: includeCommon ? {} : { includeCommon: false },
        })
            .pipe(map(response => parseTicketFormDefinition(response, ticketTypeId)));
    }

    getForms() { return this.unsupported<TicketFormDefinition[]>('ticket forms'); }
    saveForm(form: TicketFormDefinition): Observable<TicketFormDefinition> {
        if (form.ticketTypeId === 'common') {
            return this.http.put<unknown>(`${this.baseUrl}/form-templates/common`, {
                ticketTypeId: null,
                ticketTypeName: 'Общие поля',
                fields: form.fields,
            }).pipe(map(response => parseTicketFormDefinition(response, 'common')));
        }
        const id = Number(form.ticketTypeId);
        if (!Number.isSafeInteger(id) || id < 1) {
            return throwError(() => new Error('Выбран некорректный тип заявки.'));
        }

        return this.http.put<unknown>(`${this.baseUrl}/form-templates/${id}`, {
            ...form,
            ticketTypeId: id,
        }).pipe(map(response => parseTicketFormDefinition(response, String(id))));
    }
    getEscalationPolicies(): Observable<EscalationPolicy[]> {
        return forkJoin({
            rules: this.http.get<BackendEscalationRule[]>(`${this.baseUrl}/escalation-rules`),
            lookups: this.getTicketLookups(),
        }).pipe(map(({ rules, lookups }) => rules.map(rule => ({
            ...rule,
            ticketTypeName: lookups.types.find(type => type.id === rule.ticketTypeId)?.name
                ?? `Тип заявки ${rule.ticketTypeId}`,
        }))));
    }
    getEscalationManagerOptions(): Observable<EscalationManagerOption[]> {
        return this.http.get<EscalationManagerOption[]>(`${this.baseUrl}/escalation-rules/eligible-managers`);
    }
    saveEscalationPolicies(policies: EscalationPolicy[]): Observable<EscalationPolicy[]> {
        if (!policies.length) return of([]);
        return forkJoin(policies.map(policy => this.http.put<BackendEscalationRule>(
            `${this.baseUrl}/escalation-rules/${policy.ticketTypeId}`,
            {
                onSlaBreach: policy.onSlaBreach,
                onManual: policy.onManual,
                isActive: policy.isActive,
                managerUserId: policy.managerUserId,
            },
        ).pipe(map(rule => ({ ...rule, ticketTypeName: policy.ticketTypeName })))));
    }
    getEscalationHistory(): Observable<EscalationHistoryRecord[]> {
        return this.http.get<EscalationHistoryRecord[]>(`${this.baseUrl}/escalations/history`);
    }
    previewSla(start: string, reaction: number, resolution: number) {
        return this.http.get<{ respondBy: string; resolveBy: string; timeZoneId: string }>(
            this.baseUrl + '/service-desk-settings/sla-preview', { params: { start, reaction, resolution } },
        );
    }

    getAdminSettings() {
        return this.http.get<BackendServiceDeskSettings>(`${this.baseUrl}/service-desk-settings`).pipe(
            map(settings => toAdminSettings(settings)),
        );
    }
    getPortalSlaVisibility() {
        return this.http.get<PortalSlaVisibility>(`${this.baseUrl}/sla-settings/portal-visibility`);
    }
    saveAdminSettings(settings: AdminSettings, ticketTypes?: TicketType[], section?: SettingsSection) {
        return this.http.put<BackendServiceDeskSettings>(
            `${this.baseUrl}/service-desk-settings`,
            buildServiceDeskSettingsPayload(settings, ticketTypes, section),
        ).pipe(map(saved => toAdminSettings(saved)));
    }
    getServiceDeskHead() {
        return this.http.get<ServiceDeskHeadSetting>(`${this.baseUrl}/ticket-configuration/service-desk-head`);
    }
    saveServiceDeskHead(userId: number) {
        return this.http.put<ServiceDeskHeadSetting>(
            `${this.baseUrl}/ticket-configuration/service-desk-head`,
            { userId },
        );
    }
    getTenantAdminCreationPolicy() {
        return this.http.get<TenantAdminCreationPolicy>(`${this.baseUrl}/tenants/settings`).pipe(
            map(normalizeTenantAdminCreationPolicy),
        );
    }
    saveTenantAdminCreationPolicy(allowAdminsCreateAdmins: boolean) {
        return this.http.put<TenantAdminCreationPolicy>(`${this.baseUrl}/tenants/settings`, {
            allowAdminsCreateAdmins,
        }).pipe(map(normalizeTenantAdminCreationPolicy));
    }
    saveTenantSecurityPolicy(twoFactorMode: 'all' | 'admins' | 'optional', twoFactorGraceDays: number) {
        return this.http.put<TenantAdminCreationPolicy>(`${this.baseUrl}/tenants/settings`, {
            twoFactorMode,
            twoFactorGraceDays,
        }).pipe(map(normalizeTenantAdminCreationPolicy));
    }
    getReports(from?: string, to?: string): Observable<ReportSummary[]> {
        const params = new URLSearchParams();
        if (from) params.set('from', from);
        if (to) params.set('to', to);
        const suffix = params.size ? `?${params.toString()}` : '';
        return this.http.get<Array<{ id: string; title: string; description: string; count: number }>>(
            `${this.baseUrl}/reports${suffix}`,
        ).pipe(map(items => items.map(item => ({
            id: item.id,
            title: item.title,
            description: item.description,
            value: item.count,
            count: item.count,
        }))));
    }

    getReportDetails(
        reportType: string,
        from: string | undefined,
        to: string | undefined,
        skip: number,
        take: number,
    ): Observable<ReportDetail> {
        const params = new URLSearchParams({ skip: String(skip), take: String(take) });
        if (from) params.set('from', from);
        if (to) params.set('to', to);
        return this.http.get<ReportDetail>(
            `${this.baseUrl}/reports/${encodeURIComponent(reportType)}?${params.toString()}`,
        );
    }

    downloadReportCsv(reportType: string, from?: string, to?: string): Observable<Blob> {
        const params = new URLSearchParams();
        if (from) params.set('from', from);
        if (to) params.set('to', to);
        const suffix = params.size ? `?${params.toString()}` : '';
        return this.http.get(
            `${this.baseUrl}/reports/${encodeURIComponent(reportType)}/export.csv${suffix}`,
            { responseType: 'blob' },
        );
    }
    getPortalTickets() {
        return this.http.get<BackendTicket[]>(`${this.baseUrl}/tickets/mine`).pipe(
            map(tickets => tickets.map(toTicket)),
        );
    }
    getPortalTicketTypes() {
        return this.http.get<BackendPortalTicketType[]>(`${this.baseUrl}/tickets/portal-types`).pipe(
            map(types => types.map(type => ({
                id: type.id,
                name: type.name,
                ...(type.isRepair ? { repair: true } : {}),
            } satisfies PortalTicketType))),
        );
    }
    getRepairAssets() {
        return this.http.get<BackendRepairAssetOption[]>(`${this.baseUrl}/tickets/repair-assets`).pipe(
            map(assets => assets.map(asset => ({
                id: asset.inventoryNumber ?? '',
                recordId: String(asset.id),
                name: asset.name,
                owner: '',
                status: 'В эксплуатации',
                type: asset.assetClassName,
                className: asset.assetClassName,
                assetClassCode: asset.assetClassCode,
                inventoryNumber: asset.inventoryNumber ?? undefined,
                serialNumber: asset.serialNumber ?? undefined,
                assignedUserId: asset.assignedUserId,
            } satisfies AssetRecord))),
        );
    }
    getRequesters() {
        return this.http.get<RequesterOption[]>(`${this.baseUrl}/tickets/requesters`);
    }
    createPortalTicket(request: PortalTicketRequest) {
        return this.createTicket(request);
    }
    addPortalComment(ticketId: string, message: string, attachments: File[]) {
        return this.postTicketComment(ticketId, message, false, attachments);
    }

    private postTicketComment(ticketId: string, message: string, internal: boolean, attachments: File[]) {
        const uploads = attachments.length
            ? forkJoin(attachments.map(file => this.uploadAttachment(ticketId, file)))
            : of([] as string[]);

        return uploads.pipe(
            switchMap(attachmentIds => this.http.post<BackendTicketMessage>(
                `${this.baseUrl}/tickets/${ticketId}/messages`,
                { messageBody: message, isInternal: internal, attachments: attachmentIds },
            )),
            map(toTicketComment),
        );
    }

    getTicketLookups() {
        return this.http.get<BackendTicketLookups>(`${this.baseUrl}/tickets/lookups`).pipe(
            map(lookups => {
                for (const type of lookups.types) {
                    this.typeIds.set(type.name.toLocaleLowerCase(), type.id);
                }
                for (const status of lookups.statuses) {
                    this.statusIds.set(status.name.toLocaleLowerCase(), status.id);
                }
                this.assignableAssignees = lookups.assignees ?? [];
                for (const assignee of this.assignableAssignees) {
                    const key = assignee.name.toLocaleLowerCase();
                    this.assigneeIds.set(key, assignee.id);
                    this.assigneeNames.set(key, assignee.name);
                }
                return lookups;
            }),
        );
    }

    private uploadAttachment(ticketId: string, file: File) {
        const formData = new FormData();
        formData.append('file', file);
        return this.http
            .post<{ id: string }>(`${this.baseUrl}/tickets/${ticketId}/attachments`, formData)
            .pipe(map(upload => upload.id));
    }
    reviewPortalTicket(ticketId: string, accepted: boolean, comment?: string) {
        const body = comment?.trim()
            ? { accepted, comment: comment.trim() }
            : { accepted };
        return this.http
            .post<BackendTicket>(`${this.baseUrl}/tickets/${encodeURIComponent(ticketId)}/review`, body)
            .pipe(map(toTicket));
    }
    createPortalAccount(request: CreatePortalAccountRequest) {
        const username = request.username.trim();
        return this.getSystemRoles().pipe(switchMap(roles => {
            const portalRole = roles.find(role => role.code === 'portal_user');
            if (!portalRole) {
                return throwError(() => new Error('Роль «Пользователь портала» не найдена.'));
            }

            const body: CreateUserRequest = {
                username,
                email: `${username}@portal.local`,
                password: request.temporaryPassword,
                fullName: username,
                department: '',
                managerId: null,
                tenantId: null,
                isManager: false,
                roleIds: [portalRole.id],
            };
            return this.http.post(`${this.baseUrl}/users`, body).pipe(map(() => username));
        }));
    }
    getTenants() { return this.http.get<TenantRecord[]>(`${this.baseUrl}/tenants`); }
    getTenant(tenantId: number) { return this.http.get<TenantRecord>(`${this.baseUrl}/tenants/${tenantId}`); }
    resetTenantOwnerPassword(tenantId: number) {
        return this.http.post<ResetTenantOwnerPasswordResponse>(
            `${this.baseUrl}/tenants/${tenantId}/owner/reset-password`, {});
    }
    resetTenantOwnerMfa(tenantId: number) {
        return this.http.post<{ message: string }>(`${this.baseUrl}/tenants/${tenantId}/owner/reset-mfa`, {});
    }
    createTenant(request: CreateTenantRequest) { return this.http.post<TenantRecord>(`${this.baseUrl}/tenants`, request); }
    updateTenant(tenantId: number, request: UpdateTenantRequest) { return this.http.put<TenantRecord>(`${this.baseUrl}/tenants/${tenantId}`, request); }
    setTenantActive(tenantId: number, isActive: boolean) { return this.http.patch<TenantRecord>(`${this.baseUrl}/tenants/${tenantId}/status`, { isActive }); }
    blockTenant(tenantId: number, request: BlockTenantRequest) { return this.http.post<TenantRecord>(`${this.baseUrl}/tenants/${tenantId}/block`, request); }
    unblockTenant(tenantId: number) { return this.http.post<TenantRecord>(`${this.baseUrl}/tenants/${tenantId}/unblock`, {}); }
    deleteTenant(tenantId: number) { return this.http.delete<void>(`${this.baseUrl}/tenants/${tenantId}`); }
    getUsers(allPages = false) {
        const url = `${this.baseUrl}/users`;
        if (!allPages) {
            return this.http.get<{ items: UserRecord[] }>(url).pipe(map(response => response.items));
        }

        const loadPage = (page: number) => this.http.get<{
            items: UserRecord[]; total: number; page: number; pageSize: number;
        }>(url, { params: { page, pageSize: 200 } });
        return loadPage(1).pipe(
            expand(result => result.page * result.pageSize < result.total ? loadPage(result.page + 1) : EMPTY),
            reduce((users, result) => users.concat(result.items), [] as UserRecord[]),
        );
    }
    getSystemRoles() { return this.http.get<SystemRoleOption[]>(`${this.baseUrl}/users/roles`); }
    createUser(request: CreateUserRequest) { return this.http.post<UserRecord>(`${this.baseUrl}/users`, request); }
    setUserActive(userId: number, isActive: boolean) {
        return this.http.put<UserRecord>(`${this.baseUrl}/users/${userId}/active`, { isActive });
    }

    /** ID статуса по имени из уже загруженной очереди. */
    resolveStatusId(name: string): number | undefined {
        const key = name.trim().toLocaleLowerCase();
        const exact = this.statusIds.get(key);
        if (exact != null) return exact;

        return [...this.statusIds.entries()]
            .find(([statusName]) => statusName.includes(key) || key.includes(statusName))?.[1];
    }

    getTicketStatusTransitions(): Observable<TicketStatusTransitionOption[]> {
        return this.getTicketLookups().pipe(map(lookups => lookups.transitions));
    }

    /** ID исполнителя по имени из уже загруженной очереди. */
    resolveAssigneeId(value: string): number | undefined {
        const numeric = Number(value);
        if (Number.isInteger(numeric) && numeric > 0) return numeric;
        return this.assigneeIds.get(value.trim().toLocaleLowerCase());
    }

    knownAssigneeNames(): string[] {
        return [...this.assigneeNames.values()].sort((left, right) => left.localeCompare(right, 'ru'));
    }

    knownAssignableAssignees(): { id: number; name: string }[] {
        return [...this.assignableAssignees]
            .sort((left, right) => left.name.localeCompare(right.name, 'ru'));
    }

    private rememberLookups(ticket: BackendTicket): void {
        if (ticket.typeName && ticket.typeId != null) {
            this.typeIds.set(ticket.typeName.toLocaleLowerCase(), ticket.typeId);
        }
        if (ticket.statusName && ticket.statusId != null) {
            this.statusIds.set(ticket.statusName.toLocaleLowerCase(), ticket.statusId);
        }
        if (ticket.assigneeName && ticket.assigneeId != null) {
            const key = ticket.assigneeName.toLocaleLowerCase();
            this.assigneeIds.set(key, ticket.assigneeId);
            this.assigneeNames.set(key, ticket.assigneeName);
        }
    }

    private resolveId(value: string, source: Map<string, number>): number | undefined {
        const numeric = Number(value);
        if (Number.isInteger(numeric) && numeric > 0) return numeric;
        return source.get(value.trim().toLocaleLowerCase());
    }

    private resolveAssetClassCode(className: string | undefined): string | undefined {
        if (!className) return undefined;
        return this.assetClassCodes.get(className.trim().toLocaleLowerCase());
    }

    private resolveMovementType(kind: string): string | undefined {
        return ASSET_MOVEMENT_TYPES[kind.trim()];
    }

    private unsupported<T>(feature: string) {
        return throwError(() => new Error(`Backend endpoint for ${feature} is not implemented.`));
    }
}

function toAdminSettings(settings?: Partial<BackendServiceDeskSettings> | null): AdminSettings {
    const defaults: AdminSettings = {
        assignmentMode: 'automatic',
        manager: '',
        slaEnabled: true,
        slaMode: '24/7',
        workingHours: '09:00-18:00',
        workingDays: ['Пн', 'Вт', 'Ср', 'Чт', 'Пт'],
        holidays: [],
        criticalities: ['Критический', 'Высокий', 'Средний', 'Низкий'],
        statuses: [
            { name: 'Открыта', pausesSla: false, immutable: true },
            { name: 'В работе', pausesSla: false, immutable: false },
            { name: 'Проверка', pausesSla: false, immutable: false },
            { name: 'Закрыта', pausesSla: false, immutable: true },
        ],
        statusTransitions: {
            Открыта: ['В работе', 'Проверка', 'Закрыта'],
            'В работе': ['Проверка', 'Закрыта'],
            Проверка: ['В работе', 'Закрыта'],
            Закрыта: [],
        },
        portalSlaFields: [],
        portalAccounts: [],
        engineers: [],
        tenantMode: 'saas',
        passwordPolicy: {
            minLength: 8,
            requireDigit: true,
            requireUppercase: false,
            requireLowercase: true,
            requireSpecial: false,
            expiryDays: 0,
            maxFailedAttempts: 5,
            lockoutMinutes: 15,
        },
        reportAccessRoles: ['admin', 'manager'],
        allowAdminsCreateAdmins: true,
        canManageAdminCreation: false,
        twoFactorMode: 'all',
        twoFactorGraceDays: 0,
        maxCriticalityLevels: 5,
        minCriticalityLevels: 3,
    };

    const levels = (settings?.criticalities ?? []).map((level, index) => ({
        id: level.id ?? 0,
        code: level.code ?? '',
        name: (level.name ?? '').trim(),
        sortOrder: level.sortOrder ?? index + 1,
        isActive: level.isActive ?? true,
        assignedTicketCount: level.assignedTicketCount ?? 0,
        canDelete: level.canDelete ?? (level.assignedTicketCount ?? 0) === 0,
    }));
    const criticalities = levels.map(level => level.name).filter(Boolean);
    const policy = settings?.passwordPolicy;

    return {
        ...defaults,
        ticketTypes: settings?.ticketTypes?.map(toTicketType),
        archivedTicketTypes: settings?.archivedTicketTypes?.map(toTicketType),
        assignmentMode: settings?.assignmentMode === 'manual' ? 'manual' : defaults.assignmentMode,
        manualAssignerUserId: settings?.manualAssignerUserId ?? null,
        autoAssignmentRoles: settings?.autoAssignmentRoles ?? ['agent'],
        autoAssignmentExcludedUserIds: settings?.autoAssignmentExcludedUserIds ?? [],
        statuses: settings?.statuses ?? defaults.statuses,
        statusTransitions: settings?.statusTransitions ?? defaults.statusTransitions,
        disabledDeskPermissions: settings?.disabledDeskPermissions ?? [],
        reportAccessRoles: settings?.reportAccessRoles ?? defaults.reportAccessRoles,
        slaEnabled: settings?.slaEnabled ?? defaults.slaEnabled,
        slaMode: settings?.slaMode === 'working-hours' ? 'working-hours' : defaults.slaMode,
        calendar: settings?.calendar,
        workingHours: settings?.workingHours ?? defaults.workingHours,
        workingDays: [...(settings?.workingDays ?? defaults.workingDays)],
        holidays: [...(settings?.holidays ?? defaults.holidays)],
        criticalities: criticalities.length ? criticalities : defaults.criticalities,
        criticalityLevels: levels.length
            ? levels
            : defaults.criticalities.map((name, index) => ({
                id: 0,
                code: '',
                name,
                sortOrder: index + 1,
                isActive: true,
                assignedTicketCount: 0,
                canDelete: true,
            })),
        maxCriticalityLevels: settings?.maxCriticalityLevels ?? defaults.maxCriticalityLevels,
        minCriticalityLevels: settings?.minCriticalityLevels ?? defaults.minCriticalityLevels,
        portalSlaFields: [
            ...(settings?.portalSlaFields?.showReactionTime ? ['Время реакции'] : []),
            ...(settings?.portalSlaFields?.showResolutionTime ? ['Время решения'] : []),
        ],
        portalAccounts: [...(settings?.portalAccounts ?? [])],
        passwordPolicy: policy
            ? {
                minLength: policy.minLength ?? 8,
                requireDigit: policy.requireDigit ?? true,
                requireUppercase: policy.requireUppercase ?? false,
                requireLowercase: policy.requireLowercase ?? true,
                requireSpecial: policy.requireSpecial ?? false,
                expiryDays: policy.expirationDays ?? 0,
                maxFailedAttempts: policy.maxFailedAttempts ?? 5,
                lockoutMinutes: policy.lockoutMinutes ?? 15,
            }
            : defaults.passwordPolicy,
        allowAdminsCreateAdmins: settings?.allowAdminsCreateAdmins ?? defaults.allowAdminsCreateAdmins,
        canManageAdminCreation: settings?.canManageAdminCreation ?? defaults.canManageAdminCreation,
        twoFactorMode: defaults.twoFactorMode,
        twoFactorGraceDays: defaults.twoFactorGraceDays,
    };
}

function buildServiceDeskSettingsPayload(settings: AdminSettings, ticketTypes?: TicketType[], section?: SettingsSection) {
    const levels = settings.criticalityLevels?.length
        ? settings.criticalityLevels.map((level, index) => ({
            id: level.id,
            code: level.code || null,
            name: (settings.criticalities[index] ?? level.name).trim(),
            sortOrder: index + 1,
            isActive: level.isActive,
        }))
        : settings.criticalities.map((name, index) => ({
            id: 0,
            code: null,
            name: name.trim(),
            sortOrder: index + 1,
            isActive: true,
        }));

    const policy = settings.passwordPolicy;
    const payload = {
        allowAdminsCreateAdmins: settings.allowAdminsCreateAdmins,
        statuses: settings.statuses,
        statusTransitions: settings.statusTransitions,
        reportAccessRoles: settings.reportAccessRoles,
        slaEnabled: settings.slaEnabled,
        assignmentMode: settings.assignmentMode === 'manual' ? 'manual' : 'auto',
        manualAssignerUserId: settings.assignmentMode === 'manual' ? (settings.manualAssignerUserId ?? null) : null,
        autoAssignmentRoles: settings.autoAssignmentRoles,
        autoAssignmentExcludedUserIds: settings.autoAssignmentExcludedUserIds,
        slaMode: settings.slaMode,
        workingHours: settings.workingHours,
        workingDays: [...settings.workingDays],
        holidays: [...settings.holidays],
        portalSlaFields: {
            showReactionTime: settings.portalSlaFields.includes('Время реакции'),
            showResolutionTime: settings.portalSlaFields.includes('Время решения'),
        },
        passwordPolicy: policy
            ? {
                minLength: policy.minLength,
                requireDigit: policy.requireDigit ?? true,
                requireUppercase: policy.requireUppercase,
                requireLowercase: policy.requireLowercase ?? true,
                requireSpecial: policy.requireSpecial,
                expirationDays: policy.expiryDays > 0 ? policy.expiryDays : null,
                maxFailedAttempts: policy.maxFailedAttempts,
                lockoutMinutes: policy.lockoutMinutes,
            }
            : null,
        criticalities: levels,
        ticketTypes: ticketTypes?.map(type => ({
            id: persistedTicketTypeId(type.id) ?? 0,
            code: persistedTicketTypeId(type.id) === null ? ticketTypeCode(type.name) : null,
            name: type.name.trim(),
            isPortalAvailable: type.portalAvailable,
            isSlaEnabled: type.slaEnabled,
            slaValues: settings.criticalities.map((name, index) => ({
                criticalityLevelId: settings.criticalityLevels?.[index]?.id ?? 0,
                criticalityName: name,
                reactionTimeMinutes: minutesFromText(type.slaByCriticality?.[name]?.reaction ?? type.reactionSla),
                resolutionTimeMinutes: minutesFromText(type.slaByCriticality?.[name]?.resolution ?? type.resolutionSla),
                isDisabled: type.slaByCriticality?.[name]?.disabled ?? false,
            })),
        })),
    };
    if (!section) return payload;
    const sections = {
        general: {
            assignmentMode: payload.assignmentMode,
            manualAssignerUserId: payload.manualAssignerUserId,
            autoAssignmentRoles: payload.autoAssignmentRoles,
            autoAssignmentExcludedUserIds: payload.autoAssignmentExcludedUserIds,
        },
        schedule: {
            slaEnabled: payload.slaEnabled, slaMode: payload.slaMode,
            ...(settings.calendar ? { calendar: settings.calendar } : {
                workingHours: payload.workingHours, workingDays: payload.workingDays, holidays: payload.holidays,
            }),
        },
        reports: { reportAccessRoles: payload.reportAccessRoles, disabledDeskPermissions: settings.disabledDeskPermissions },
        criticality: { criticalities: payload.criticalities },
        statuses: { statuses: payload.statuses, statusTransitions: payload.statusTransitions },
        'ticket-types': { ticketTypes: payload.ticketTypes },
        passwords: { passwordPolicy: payload.passwordPolicy },
        'portal-sla': { portalSlaFields: payload.portalSlaFields },
    } satisfies Record<SettingsSection, object>;
    return sections[section];
}

function toTicketType(type: BackendTicketType): TicketType {
    const slaValues = (type.slaValues ?? []).map(value => ({
        criticalityLevelId: value.criticalityLevelId ?? null,
        criticalityName: '',
        reactionTimeMinutes: value.reactionTimeMinutes ?? null,
        resolutionTimeMinutes: value.resolutionTimeMinutes ?? null,
        isDisabled: value.isDisabled ?? false,
    }));
    const slaByCriticality: Record<string, { reaction: string; resolution: string }> = {};
    for (const value of slaValues) {
        if (value.criticalityLevelId == null) continue;
        slaByCriticality[String(value.criticalityLevelId)] = {
            reaction: value.reactionTimeMinutes == null ? '' : String(value.reactionTimeMinutes),
            resolution: value.resolutionTimeMinutes == null ? '' : String(value.resolutionTimeMinutes),
        };
    }

    return {
        id: String(type.id ?? 0),
        name: type.name ?? '',
        portalAvailable: type.isPortalAvailable ?? true,
        repair: type.code === 'repair',
        builtIn: type.isBuiltIn ?? false,
        slaEnabled: type.isSlaEnabled ?? true,
        reactionSla: '',
        resolutionSla: '',
        slaByCriticality,
        slaValues,
        activeTicketCount: type.activeTicketCount ?? 0,
    };
}

function persistedTicketTypeId(id: string): number | null {
    const numeric = Number(id);
    return Number.isInteger(numeric) && numeric > 0 ? numeric : null;
}

function ticketTypeCode(name: string): string {
    const slug = name.trim().toLocaleLowerCase()
        .replace(/[^a-z0-9]+/g, '_')
        .replace(/^_+|_+$/g, '');
    return slug.length >= 3 ? slug.slice(0, 60) : `custom_${Math.random().toString(36).slice(2, 10)}`;
}

function minutesFromText(value: string | null | undefined): number | null {
    const text = (value ?? '').trim();
    if (!text) return null;
    const numeric = Number.parseFloat(text.replace(',', '.'));
    if (!Number.isFinite(numeric)) return null;
    if (/ч|hour/i.test(text)) return Math.round(numeric * 60);
    return Math.round(numeric);
}

function normalizeTenantAdminCreationPolicy(policy: TenantAdminCreationPolicy): TenantAdminCreationPolicy {
    if (!Number.isInteger(policy.tenantId) || typeof policy.allowAdminsCreateAdmins !== 'boolean') {
        throw new Error('Backend returned an invalid tenant admin-creation policy.');
    }

    return {
        ...policy,
        twoFactorMode: policy.twoFactorMode ?? 'all',
        twoFactorGraceDays: policy.twoFactorGraceDays ?? 0,
    };
}

function isClosedStatus(status: string): boolean {
    const normalized = status.toLocaleLowerCase();
    return normalized.includes('закрыт') || normalized.includes('решён') || normalized.includes('решен');
}

function repairOutcome(result: RepairCloseRequest['result']): string {
    switch (result) {
        case 'На склад':
            return 'TransferToWarehouse';
        case 'Списать':
            return 'Retire';
        case 'В эксплуатацию':
        default:
            return 'ReturnToExploitation';
    }
}

interface BackendTenantSettings {
    tenantId?: number;
    allowAdminsCreateAdmins?: boolean;
    twoFactorMode?: 'all' | 'admins' | 'optional';
    twoFactorGraceDays?: number;
    assignmentMode?: AdminSettings['assignmentMode'];
    manager?: string;
    slaEnabled?: boolean;
    slaMode?: AdminSettings['slaMode'];
    workingHours?: string;
    workingDays?: string[];
    holidays?: string[];
    criticalities?: string[];
    statuses?: { name: string; pausesSla: boolean; immutable: boolean }[];
    statusTransitions?: Record<string, string[]>;
    portalSlaFields?: string[];
    portalAccounts?: string[];
    engineers?: string[];
    tenantMode?: AdminSettings['tenantMode'];
    passwordPolicy?: AdminSettings['passwordPolicy'];
    reportAccessRoles?: string[];
}

interface BackendSlaValue {
    ticketTypeId?: number;
    criticalityLevelId?: number;
    reactionTimeMinutes?: number | null;
    resolutionTimeMinutes?: number | null;
    isDisabled?: boolean;
    updatedAt?: string;
}

interface BackendTicketType {
    id?: number;
    code?: string | null;
    name?: string;
    isBuiltIn?: boolean;
    isPortalAvailable?: boolean;
    isSlaEnabled?: boolean;
    assignmentGroupId?: number | null;
    activeTicketCount?: number;
    slaValues?: BackendSlaValue[];
}

interface BackendCriticalityLevel {
    id?: number;
    code?: string;
    name?: string;
    sortOrder?: number;
    isActive?: boolean;
    assignedTicketCount?: number;
    canDelete?: boolean;
}

interface BackendServiceDeskSettings {
    disabledDeskPermissions?: string[];
    calendar?: AdminSettings['calendar'];
    statuses?: AdminSettings['statuses'];
    statusTransitions?: AdminSettings['statusTransitions'];
    reportAccessRoles?: string[];
    allowAdminsCreateAdmins?: boolean;
    canManageAdminCreation?: boolean;
    slaEnabled?: boolean;
    slaMode?: AdminSettings['slaMode'];
    workingHours?: string;
    workingDays?: string[];
    holidays?: string[];
    assignmentMode?: string;
    manualAssignerUserId?: number | null;
    autoAssignmentRoles?: AdminSettings['autoAssignmentRoles'];
    autoAssignmentExcludedUserIds?: number[];
    manualAssignerName?: string | null;
    portalSlaFields?: { showReactionTime?: boolean; showResolutionTime?: boolean };
    passwordPolicy?: AdminSettings['passwordPolicy'] & { expirationDays?: number | null };
    maxCriticalityLevels?: number;
    minCriticalityLevels?: number;
    criticalities?: BackendCriticalityLevel[];
    ticketTypes?: BackendTicketType[];
    archivedTicketTypes?: BackendTicketType[];
    portalAccounts?: string[];
}

interface BackendAssignmentHistoryItem {
    ticketId?: number;
    ticketNumber?: string;
    title?: string;
    previousAssigneeId?: number | null;
    previousAssigneeName?: string | null;
    newAssigneeId?: number | null;
    newAssigneeName?: string | null;
    strategy?: string;
    openTicketsCount?: number;
    createdAt?: string;
    actorName?: string;
}

interface BackendAssignmentSetting {
    mode?: string;
    manualAssignerUserId?: number | null;
    manualAssignerName?: string | null;
    activeAgentsCount?: number;
}

function toAssignmentHistoryItem(item: BackendAssignmentHistoryItem): AssignmentHistoryItem {
    return {
        ticketId: item.ticketId ?? 0,
        ticketNumber: item.ticketNumber ?? '',
        title: item.title ?? '',
        previousAssigneeId: item.previousAssigneeId ?? null,
        previousAssigneeName: item.previousAssigneeName ?? null,
        newAssigneeId: item.newAssigneeId ?? null,
        newAssigneeName: item.newAssigneeName ?? null,
        strategy: item.strategy ?? '',
        openTicketsCount: item.openTicketsCount ?? 0,
        createdAt: item.createdAt ?? '',
        actorName: item.actorName ?? '',
    };
}

function toAssignmentSetting(setting: BackendAssignmentSetting): AssignmentSetting {
    return {
        mode: setting.mode === 'manual' ? 'manual' : 'auto',
        manualAssignerUserId: setting.manualAssignerUserId ?? null,
        manualAssignerName: setting.manualAssignerName ?? null,
        activeAgentsCount: setting.activeAgentsCount ?? 0,
    };
}

interface BackendAsset {
    id: number;
    inventoryNumber?: string | null;
    serialNumber?: string | null;
    name?: string;
    assetClassCode?: string | null;
    assetClassName?: string | null;
    category?: string | null;
    lifecycleStage?: string;
    lifecycleStageName?: string;
    assignedUserId?: number | null;
    assignedUserName?: string | null;
    warehouseCode?: string | null;
    warehouseName?: string | null;
    locationCode?: string | null;
    locationName?: string | null;
    departmentCode?: string | null;
    departmentName?: string | null;
    licenseExpirationDate?: string | null;
    createdAt?: string;
    attributes?: Record<string, string> | null;
}

interface BackendRepairAssetOption {
    id: number;
    inventoryNumber?: string | null;
    serialNumber?: string | null;
    name: string;
    assetClassCode: string;
    assetClassName: string;
    assignedUserId: number | null;
}

interface BackendPortalTicketType {
    id: number;
    name: string;
    isRepair?: boolean;
}

interface BackendAssetDetail {
    asset: BackendAsset;
    history?: {
        id: number;
        actionType?: string;
        actionTypeName?: string;
        performedBy?: string;
        details?: string | null;
        ticketId?: number | null;
        comment?: string | null;
        createdAt?: string;
    }[];
    movements?: {
        id: number;
        movementType?: string;
        movementTypeName?: string;
        fromUserId?: number | null;
        fromUserName?: string | null;
        toUserId?: number | null;
        toUserName?: string | null;
        fromWarehouseCode?: string | null;
        fromWarehouseName?: string | null;
        toWarehouseCode?: string | null;
        toWarehouseName?: string | null;
        fromLocationCode?: string | null;
        fromLocationName?: string | null;
        toLocationCode?: string | null;
        toLocationName?: string | null;
        fromDepartmentCode?: string | null;
        fromDepartmentName?: string | null;
        toDepartmentCode?: string | null;
        toDepartmentName?: string | null;
        performedByName?: string;
        performedAt?: string;
        comment?: string | null;
    }[];
    relatedTickets?: BackendAssetTicket[];
}

interface BackendAssetTicket {
    id: number;
    typeId: number;
    typeName: string;
    title: string;
    creatorId: number;
    creatorName: string;
    requesterId?: number | null;
    requesterName?: string | null;
    assigneeId?: number | null;
    assigneeName?: string | null;
    statusId: number;
    statusName: string;
    criticalityLevelId?: number | null;
    criticalityName?: string | null;
    createdAt: string;
    closedAt?: string | null;
}

interface BackendTicket {
    id?: number;
    ticketNumber?: string;
    title?: string;
    description?: string | null;
    typeId?: number;
    typeName?: string;
    statusId?: number;
    statusName?: string;
    escalationState?: Ticket['escalationState'];
    priority?: string | null;
    creatorId?: number;
    creatorName?: string;
    requesterId?: number | null;
    requesterName?: string | null;
    assigneeId?: number | null;
    assigneeName?: string | null;
    assetId?: number | null;
    customFieldsData?: Record<string, unknown> | null;
    createdAt?: string;
    updatedAt?: string;
    slaReactionDeadline?: string | null;
    slaResolutionDeadline?: string | null;
    slaReactionStartedAt?: string | null;
    slaResolutionStartedAt?: string | null;
    actualReactionTime?: string | null;
    actualResolutionTime?: string | null;
    slaReactionBreachedAt?: string | null;
    slaResolutionBreachedAt?: string | null;
    slaReactionElapsedMinutes?: number | null;
    slaResolutionElapsedMinutes?: number | null;
    isSlaPaused?: boolean;
}

interface BackendTicketLookups {
    types: { id: number; code: string; name: string }[];
    statuses: { id: number; code: string; name: string }[];
    transitions: TicketStatusTransitionOption[];
    assignees: { id: number; name: string }[];
}

interface BackendEscalationRule {
    ticketTypeId: number;
    onSlaBreach: boolean;
    onManual: boolean;
    isActive: boolean;
    managerUserId: number | null;
}

interface BackendTicketMessage {
    id?: number;
    ticketId?: number;
    authorId?: number;
    authorName?: string;
    messageBody?: string;
    isInternal?: boolean;
    attachments?: { id?: number; fileName?: string }[];
    createdAt?: string;
}

interface BackendTicketHistory {
    id: number;
    event: string;
    actor: string;
    createdAt: string;
}

interface BackendTicketEscalation {
    id?: number;
    ticketId?: number;
    initiatorUserId?: number | null;
    reason?: string;
    fromCriticalityLevelId?: number | null;
    toCriticalityLevelId?: number | null;
    notifiedUserIds?: number[];
    escalatedAt?: string;
}

const ASSET_MOVEMENT_TYPES: Record<string, string> = {
    'Поступление на склад': 'stocking',
    'Перемещение между складами': 'relocate',
    'Выдача со склада': 'issue',
    'Возврат на склад': 'return',
    'Передача другому сотруднику': 'transfer',
    'Перемещение в другое место или подразделение': 'move_location',
};

const ASSET_LIFECYCLE_LABELS: Record<string, AssetLifecycle> = {
    Purchased: 'Закуплен',
    InStock: 'На складе',
    InUse: 'В эксплуатации',
    InRepair: 'В ремонте',
    Decommissioned: 'Списан',
};

function toAssetRecord(asset: BackendAsset): AssetRecord {
    const stage = asset.lifecycleStage ?? 'Purchased';

    return {
        id: asset.inventoryNumber ?? '',
        recordId: String(asset.id),
        name: asset.name ?? '',
        owner: asset.assignedUserName ?? (asset.assignedUserId != null ? `Сотрудник #${asset.assignedUserId}` : '—'),
        status: asset.lifecycleStageName ?? stage,
        type: asset.assetClassName ?? asset.category ?? '',
        className: asset.assetClassName ?? undefined,
        lifecycle: ASSET_LIFECYCLE_LABELS[stage] ?? (stage as AssetLifecycle),
        warehouse: asset.warehouseName ?? asset.warehouseCode ?? undefined,
        location: asset.locationName ?? asset.locationCode ?? undefined,
        department: asset.departmentName ?? asset.departmentCode ?? undefined,
        inventoryNumber: asset.inventoryNumber ?? undefined,
        serialNumber: asset.serialNumber ?? undefined,
        assetClassCode: asset.assetClassCode ?? undefined,
        warehouseCode: asset.warehouseCode ?? null,
        locationCode: asset.locationCode ?? null,
        departmentCode: asset.departmentCode ?? null,
        assignedUserId: asset.assignedUserId ?? null,
        attributes: asset.attributes ?? {},
    };
}

function toAssetDetails(detail: BackendAssetDetail): AssetDetails {
    return {
        ...toAssetRecord(detail.asset),
        history: (detail.history ?? []).map(entry => ({
            id: String(entry.id),
            event: entry.comment ?? entry.actionTypeName ?? entry.actionType ?? '',
            actor: entry.performedBy ?? '',
            details: entry.details ?? '',
            createdAt: entry.createdAt ?? '',
        })),
        movements: (detail.movements ?? []).map(movement => {
            const [fromComment, toComment] = movement.comment?.includes(' → ')
                ? movement.comment.split(' → ', 2)
                : [];
            return {
                id: String(movement.id),
                kind: movement.movementTypeName ?? movement.movementType ?? '',
                movementType: movement.movementType,
                from: fromComment ?? movementTarget(
                    movement.fromUserName,
                    movement.fromUserId,
                    movement.fromWarehouseName,
                    movement.fromWarehouseCode,
                    movement.fromLocationName,
                    movement.fromLocationCode,
                    movement.fromDepartmentName,
                    movement.fromDepartmentCode,
                ),
                to: toComment ?? movementTarget(
                    movement.toUserName,
                    movement.toUserId,
                    movement.toWarehouseName,
                    movement.toWarehouseCode,
                    movement.toLocationName,
                    movement.toLocationCode,
                    movement.toDepartmentName,
                    movement.toDepartmentCode,
                ),
                actor: movement.performedByName ?? '',
                createdAt: movement.performedAt ?? '',
                fromUserId: movement.fromUserId,
                toUserId: movement.toUserId,
                fromWarehouseCode: movement.fromWarehouseCode,
                toWarehouseCode: movement.toWarehouseCode,
                fromLocationCode: movement.fromLocationCode,
                toLocationCode: movement.toLocationCode,
                fromDepartmentCode: movement.fromDepartmentCode,
                toDepartmentCode: movement.toDepartmentCode,
            };
        }),
        relatedTickets: (detail.relatedTickets ?? []).map(toAssetTicket),
    };
}

function movementTarget(
    userName?: string | null,
    userId?: number | null,
    warehouseName?: string | null,
    warehouseCode?: string | null,
    locationName?: string | null,
    locationCode?: string | null,
    departmentName?: string | null,
    departmentCode?: string | null,
): string {
    if (userName) return userName;
    if (userId != null) return `Сотрудник #${userId}`;
    if (warehouseName) return warehouseName;
    if (warehouseCode) return warehouseCode;
    if (locationName) return locationName;
    if (locationCode) return locationCode;
    if (departmentName) return departmentName;
    if (departmentCode) return departmentCode;
    return '—';
}

function toAssetTicket(ticket: BackendAssetTicket): Ticket {
    return {
        id: String(ticket.id),
        title: ticket.title,
        requester: ticket.requesterName ?? ticket.creatorName,
        team: '',
        priority: ticket.criticalityName ?? '',
        status: ticket.statusName,
        createdAt: ticket.createdAt,
        slaRemaining: '',
        type: ticket.typeName,
        typeId: ticket.typeId,
        statusId: ticket.statusId,
        assignee: ticket.assigneeName ?? undefined,
        assigneeId: ticket.assigneeId ?? undefined,
        createdOn: ticket.createdAt,
        closedOn: ticket.closedAt ?? undefined,
        requesterId: ticket.requesterId ?? undefined,
        creatorName: ticket.creatorName,
    };
}

function toTicket(ticket: BackendTicket): Ticket {
    const fields = toScalarFields(ticket.customFieldsData);
    const isClosed = (ticket.statusName ?? '').toLocaleLowerCase().includes('закрыт');

    return {
        id: String(ticket.id ?? ''),
        ticketNumber: ticket.ticketNumber ?? undefined,
        title: ticket.title ?? '',
        requester: ticket.requesterName ?? ticket.creatorName ?? '',
        team: '',
        priority: ticket.priority ?? '',
        status: ticket.statusName ?? '',
        escalationState: ticket.escalationState,
        createdAt: ticket.createdAt ?? '',
        slaRemaining: formatRemaining(ticket.slaResolutionDeadline),
        type: ticket.typeName,
        typeId: ticket.typeId,
        statusId: ticket.statusId,
        assignee: ticket.assigneeName ?? undefined,
        assigneeId: ticket.assigneeId ?? undefined,
        createdOn: ticket.createdAt,
        closedOn: isClosed ? ticket.updatedAt : undefined,
        reactionSla: formatRemaining(ticket.slaReactionDeadline),
        resolutionSla: formatRemaining(ticket.slaResolutionDeadline),
        reactionSlaDeadline: ticket.slaReactionDeadline,
        resolutionSlaDeadline: ticket.slaResolutionDeadline,
        reactionSlaStartedAt: ticket.slaReactionStartedAt,
        resolutionSlaStartedAt: ticket.slaResolutionStartedAt,
        actualReactionTime: ticket.actualReactionTime,
        actualResolutionTime: ticket.actualResolutionTime,
        reactionSlaBreachedAt: ticket.slaReactionBreachedAt,
        resolutionSlaBreachedAt: ticket.slaResolutionBreachedAt,
        reactionSlaElapsedMinutes: ticket.slaReactionElapsedMinutes,
        resolutionSlaElapsedMinutes: ticket.slaResolutionElapsedMinutes,
        isSlaPaused: ticket.isSlaPaused ?? false,
        assetId: ticket.assetId != null ? String(ticket.assetId) : undefined,
        requesterId: ticket.requesterId ?? undefined,
        creatorName: ticket.creatorName,
        fields,
    };
}

function parseTicketFormTypes(value: unknown): TicketFormType[] {
    if (!Array.isArray(value)) {
        throw new Error('Сервер вернул типы заявок в неожиданном формате.');
    }

    return value.map(item => {
        if (!isRecord(item)) {
            throw new Error('Сервер вернул тип заявки в неожиданном формате.');
        }

        const id = item['id'] ?? item['Id'];
        const name = item['name'] ?? item['Name'];
        const code = item['code'] ?? item['Code'];
        const isBuiltIn = item['isBuiltIn'] ?? item['IsBuiltIn'];
        const isPortalAvailable = item['isPortalAvailable'] ?? item['IsPortalAvailable'];
        if (typeof id !== 'number' || !Number.isSafeInteger(id) || typeof name !== 'string') {
            throw new Error('Сервер вернул тип заявки в неожиданном формате.');
        }

        if ((code !== undefined && code !== null && typeof code !== 'string')
            || (isBuiltIn !== undefined && typeof isBuiltIn !== 'boolean')
            || (isPortalAvailable !== undefined && typeof isPortalAvailable !== 'boolean')) {
            throw new Error('Сервер вернул тип заявки в неожиданном формате.');
        }

        return {
            id: String(id),
            name,
            ...(typeof code === 'string' || code === null ? { code } : {}),
            ...(typeof isBuiltIn === 'boolean' ? { isBuiltIn } : {}),
            ...(typeof isPortalAvailable === 'boolean' ? { isPortalAvailable } : {}),
        };
    });
}

function parseTicketFormDefinition(value: unknown, requestedTypeId: string): TicketFormDefinition {
    if (!isRecord(value)) {
        throw new Error('Сервер вернул схему формы в неожиданном формате.');
    }

    const typeName = value['ticketTypeName'] ?? value['TicketTypeName'];
    const directFields = value['fields'] ?? value['Fields'];
    const schema = value['fieldsSchema'] ?? value['FieldsSchema'];
    const schemaFields = isRecord(schema) ? schema['fields'] ?? schema['Fields'] : undefined;
    const rawFields = Array.isArray(schemaFields) && schemaFields.length > 0 ? schemaFields : directFields;

    if (typeof typeName !== 'string' || !Array.isArray(rawFields)) {
        throw new Error('Сервер вернул схему формы в неожиданном формате.');
    }

    return {
        ticketTypeId: requestedTypeId,
        ticketTypeName: typeName,
        fields: rawFields.map((field, index) => {
            if (!isRecord(field)) {
                return parseTicketFormField(field, index);
            }
            const fieldId = field['code'] ?? field['Code'] ?? field['id'] ?? field['Id'];
            const metadata = Array.isArray(directFields)
                ? directFields.find(item => isRecord(item)
                    && (item['code'] ?? item['Code'] ?? item['id'] ?? item['Id']) === fieldId)
                : undefined;
            const mergedField = isRecord(metadata)
                ? {
                    ...metadata,
                    ...field,
                    isBuiltIn: metadata['isBuiltIn'] === true || metadata['IsBuiltIn'] === true
                        || field['isBuiltIn'] === true || field['IsBuiltIn'] === true,
                }
                : field;
            return parseTicketFormField(mergedField, index);
        }),
    };
}

function parseTicketFormField(value: unknown, index: number): FormFieldDefinition {
    if (!isRecord(value)) {
        throw new Error('Сервер вернул поле формы в неожиданном формате.');
    }

    const id = value['code'] ?? value['Code'] ?? value['id'] ?? value['Id'];
    const name = value['name'] ?? value['Name'];
    const rawType = value['fieldType'] ?? value['FieldType'] ?? value['type'] ?? value['Type'];
    const required = value['isRequired'] ?? value['IsRequired'] ?? value['required'] ?? value['Required'];
    const markedImmutable = value['isBuiltIn'] ?? value['IsBuiltIn'] ?? value['immutable'] ?? value['Immutable'] ?? false;
    const engineerOnly = value['isEngineerOnly'] ?? value['IsEngineerOnly'] ?? false;
    const fieldType = toFormFieldType(rawType);

    if (typeof id !== 'string' || typeof name !== 'string' || typeof required !== 'boolean'
        || typeof markedImmutable !== 'boolean' || typeof engineerOnly !== 'boolean') {
        throw new Error(`Сервер вернул поле формы №${index + 1} в неожиданном формате.`);
    }

    const defaultValue = value['defaultValue'] ?? value['DefaultValue'];
    const validation = value['validationRules'] ?? value['ValidationRules'] ?? value['validation'] ?? value['Validation'];
    const hint = value['hint'] ?? value['Hint'];
    const dictionaryCode = value['dictionaryCode'] ?? value['DictionaryCode'];
    const visibleToRequester = value['visibleToRequester'] ?? value['VisibleToRequester'];
    const options = value['options'] ?? value['Options'];
    const conditionFieldId = value['conditionFieldId'] ?? value['ConditionFieldId'];
    const conditionOperator = value['conditionOperator'] ?? value['ConditionOperator'];
    const conditionValue = value['conditionValue'] ?? value['ConditionValue'];
    if (conditionFieldId !== undefined && typeof conditionFieldId !== 'string') {
        throw new Error(`Сервер вернул условие поля №${index + 1} в неожиданном формате.`);
    }
    if (conditionOperator !== undefined && conditionOperator !== 'equals'
        && conditionOperator !== 'notEquals' && conditionOperator !== 'greaterThan') {
        throw new Error(`Сервер вернул оператор условия поля №${index + 1} в неожиданном формате.`);
    }
    if (conditionValue !== undefined && typeof conditionValue !== 'string') {
        throw new Error(`Сервер вернул значение условия поля №${index + 1} в неожиданном формате.`);
    }
    if (dictionaryCode !== undefined && typeof dictionaryCode !== 'string') {
        throw new Error(`Сервер вернул справочник поля №${index + 1} в неожиданном формате.`);
    }

    return {
        id,
        name,
        type: fieldType,
        required,
        immutable: markedImmutable || ['Тема', 'Описание', 'Критичность'].includes(name.trim()),
        visibleToRequester: typeof visibleToRequester === 'boolean' ? visibleToRequester : !engineerOnly,
        ...(typeof defaultValue === 'string' ? { defaultValue } : {}),
        ...(typeof validation === 'string' ? { validation } : {}),
        ...(typeof hint === 'string' ? { hint } : {}),
        ...(typeof dictionaryCode === 'string' ? { dictionaryCode } : {}),
        ...(Array.isArray(options) && options.every(option => typeof option === 'string') ? { options } : {}),
        ...(typeof conditionFieldId === 'string' ? { conditionFieldId } : {}),
        ...(conditionOperator === 'equals' || conditionOperator === 'notEquals' || conditionOperator === 'greaterThan'
            ? { conditionOperator }
            : {}),
        ...(typeof conditionValue === 'string' ? { conditionValue } : {}),
    };
}

function toFormFieldType(value: unknown): FormFieldDefinition['type'] {
    switch (value) {
        case 'string':
            return 'string';
        case 'text':
        case 'textarea':
            return 'textarea';
        case 'number':
        case 'date':
        case 'dictionary':
        case 'asset':
        case 'boolean':
            return value;
        case 'attachment':
        case 'file':
            return 'file';
        default:
            throw new Error('Сервер вернул неизвестный тип поля формы.');
    }
}

function isRecord(value: unknown): value is Record<string, unknown> {
    return typeof value === 'object' && value !== null && !Array.isArray(value);
}

function toTicketComment(message: BackendTicketMessage): TicketComment {
    return {
        id: String(message.id ?? ''),
        author: message.authorName ?? '',
        message: message.messageBody ?? '',
        createdAt: message.createdAt ?? '',
        internal: message.isInternal === true,
        attachments: (message.attachments ?? [])
            .map(attachment => attachment.fileName ?? String(attachment.id ?? ''))
            .filter(Boolean),
        attachmentRecords: (message.attachments ?? [])
            .filter((attachment): attachment is { id: number; fileName: string } =>
                attachment.id != null && !!attachment.fileName,
            )
            .map(attachment => ({ id: String(attachment.id), fileName: attachment.fileName })),
    };
}

function toEscalationHistory(
    escalation: BackendTicketEscalation,
    initiatorFallback: string,
): EscalationHistoryEntry {
    return {
        ticketId: String(escalation.ticketId ?? ''),
        initiator: escalation.initiatorUserId != null
            ? String(escalation.initiatorUserId)
            : initiatorFallback,
        createdAt: escalation.escalatedAt ?? '',
        previousPriority: escalation.fromCriticalityLevelId != null
            ? String(escalation.fromCriticalityLevelId)
            : '',
        newPriority: escalation.toCriticalityLevelId != null
            ? String(escalation.toCriticalityLevelId)
            : '',
        recipients: (escalation.notifiedUserIds ?? []).map(String),
    };
}

function toScalarFields(value: Record<string, unknown> | null | undefined): Record<string, string | number | boolean | null> | undefined {
    if (!value || typeof value !== 'object' || Array.isArray(value)) return undefined;

    const fields: Record<string, string | number | boolean | null> = {};
    for (const [key, field] of Object.entries(value)) {
        if (field === null || ['string', 'number', 'boolean'].includes(typeof field)) {
            fields[key] = field as string | number | boolean | null;
        }
    }

    return Object.keys(fields).length ? fields : undefined;
}

function formatRemaining(deadline: string | null | undefined): string {
    if (!deadline) return '';
    const date = new Date(deadline);
    if (Number.isNaN(date.getTime())) return '';

    const diffMinutes = Math.floor((date.getTime() - Date.now()) / 60_000);
    if (diffMinutes <= 0) return 'Просрочено';

    const days = Math.floor(diffMinutes / 1440);
    const hours = Math.floor((diffMinutes % 1440) / 60);
    const minutes = diffMinutes % 60;
    if (days > 0) return `${days} д ${hours} ч`;
    if (hours > 0) return `${hours} ч ${minutes} мин`;
    return `${minutes} мин`;
}

function parseOptions(value: string | null): string[] {
    if (!value) return [];
    try {
        const parsed: unknown = JSON.parse(value);
        if (Array.isArray(parsed)) return parsed.map(String);
    } catch {
        return value.split(',').map(option => option.trim()).filter(Boolean);
    }
    return [];
}
