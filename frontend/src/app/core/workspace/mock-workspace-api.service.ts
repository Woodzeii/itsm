import { Injectable, inject } from '@angular/core';
import { Observable, of, throwError } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { WorkspaceApi } from './workspace-api';
import {
    AdminSettings,
    ServiceDeskHeadSetting,
    CreateUserRequest,
    CreatePortalAccountRequest,
    AssetDetails,
    AssetClassOption,
    AssetHistoryEntry,
    AssetMovement,
    AssetMovementRequest,
    AssetRecord,
    AssetLifecycle,
    CreateAssetRequest,
    CreateTenantRequest,
    UpdateTenantRequest,
    BlockTenantRequest,
    UnblockTenantRequest,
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
    FormFieldDefinition,
    OverviewData,
    PortalTicketType,
    RequesterOption,
    PortalTicketRequest,
    RepairCloseRequest,
    ReportSummary,
    ReportDetail,
    TicketAttachment,
    TicketComment,
    TicketHistory,
    TicketFormDefinition,
    TicketFormType,
    Ticket,
    TicketType,
    TenantRecord,
    ResetTenantOwnerPasswordResponse,
    SystemRoleOption,
    UserRecord,
} from './workspace.models';

@Injectable()
export class MockWorkspaceApiService extends WorkspaceApi {
    readonly supportsTicketTypeConfiguration = true;

    private tickets: Ticket[] = [
        { id: 'INC-1048', title: 'Не подключается VPN после обновления', requester: 'Анна Белова', team: 'Сетевая команда', priority: 'Высокий', status: 'В работе', createdAt: '10:42', slaRemaining: '01:18', type: 'Инцидент', assignee: 'Иван Петров', reactionSla: '00:08 / 00:30', resolutionSla: '01:18 / 04:00', assetId: 'LT-00231', createdOn: '2026-10-10', history: [{ id: 'h1', event: 'Заявка создана', actor: 'Анна Белова', createdAt: '10:12' }, { id: 'h2', event: 'Назначен исполнитель Иван Петров', actor: 'Администратор', createdAt: '10:20' }], comments: [{ id: 'c1', author: 'Иван Петров', message: 'Проверяю параметры подключения.', createdAt: '10:42', internal: false, attachments: [] }] },
        { id: 'SR-1047', title: 'Выдать доступ к корпоративному диску', requester: 'Пользователь портала', team: 'Сервис-деск', priority: 'Средний', status: 'Открыта', createdAt: '10:19', slaRemaining: '03:42', type: 'Запрос на обслуживание', assignee: 'Иван Петров', requesterLogin: 'demo-user', reactionSla: '00:11 / 00:30', resolutionSla: '03:42 / 08:00', createdOn: '2026-10-10', history: [{ id: 'h3', event: 'Заявка создана', actor: 'Пользователь портала', createdAt: '10:19' }], comments: [] },
        { id: 'INC-1046', title: 'Пропал доступ к принтеру на 3 этаже', requester: 'Елена Смирнова', team: 'Сервис-деск', priority: 'Средний', status: 'Ожидает выполнения', createdAt: '09:56', slaRemaining: '05:26', type: 'Инцидент', assignee: 'Сергей Волков', reactionSla: '00:15 / 00:30', resolutionSla: '05:26 / 08:00', createdOn: '2026-10-10', history: [], comments: [] },
        { id: 'SR-1045', title: 'Установка лицензии Figma', requester: 'Дмитрий Волков', team: 'ИТ-отдел', priority: 'Низкий', status: 'Проверка', createdAt: '09:41', slaRemaining: '07:10', type: 'Запрос на обслуживание', assignee: 'Иван Петров', reactionSla: '00:10 / 00:30', resolutionSla: '07:10 / 16:00', createdOn: '2026-10-09', history: [], comments: [] },
        { id: 'INC-1044', title: 'Медленная работа CRM', requester: 'Ольга Кузнецова', team: 'Приложения', priority: 'Высокий', status: 'В работе', createdAt: '09:12', slaRemaining: '00:34', type: 'Инцидент', assignee: 'Сергей Волков', reactionSla: '00:12 / 00:30', resolutionSla: '00:34 / 04:00', createdOn: '2026-10-09', history: [], comments: [] },
        { id: 'INC-1039', title: 'Недоступен файловый сервер', requester: 'Елена Смирнова', team: 'Инфраструктура', priority: 'Высокий', status: 'В работе', createdAt: '08:45', slaRemaining: '00:52', type: 'Инцидент', assignee: 'Сергей Волков', reactionSla: '00:10 / 00:15', resolutionSla: '00:52 / 04:00', createdOn: '2026-10-09', history: [], comments: [] },
        { id: 'SR-1031', title: 'Подключение нового офиса', requester: 'Мария Соколова', team: 'Сетевая команда', priority: 'Средний', status: 'В работе', createdAt: 'Вчера', slaRemaining: '02:18', type: 'Инцидент', assignee: 'Иван Петров', reactionSla: '00:18 / 01:00', resolutionSla: '02:18 / 08:00', createdOn: '2026-10-08', history: [], comments: [] },
        { id: 'RPR-1008', title: 'Диагностика ноутбука', requester: 'Иван Петров', team: 'Сервис-деск', priority: 'Средний', status: 'В работе', createdAt: 'Вчера', slaRemaining: '04:20', type: 'Тикет на ремонт', assignee: 'Иван Петров', assetId: 'LT-00231', createdOn: '2026-10-09', history: [], comments: [] },
    ];

    private readonly assets: AssetDetails[] = [
        { id: 'LT-00231', name: 'Ноутбук Lenovo ThinkPad', owner: 'Анна Белова', status: 'В эксплуатации', lifecycle: 'В эксплуатации', className: 'Ноутбук', type: 'Ноутбук', assetClassCode: 'laptop', assignedUserId: 3, serialNumber: 'SN-LT-231', history: [{ id: 'ah1', event: 'Выдан со склада', actor: 'Иван Петров', createdAt: '2026-09-28 09:10', details: 'Основной склад → Анна Белова' }], movements: [], relatedTickets: [] },
        { id: 'SRV-00084', name: 'Сервер приложений CRM', owner: 'ИТ-инфраструктура', status: 'В эксплуатации', lifecycle: 'В эксплуатации', className: 'Сервер', type: 'Сервер', warehouse: 'Основной склад', location: 'Серверная 1', department: 'ИТ-инфраструктура', attributes: { manufacturer: 'Dell', model: 'PowerEdge R650', rack: 'R1' }, history: [], movements: [], relatedTickets: [] },
        { id: 'MON-00142', name: 'Монитор Dell U2722D', owner: 'Анна Белова', status: 'В эксплуатации', lifecycle: 'В эксплуатации', className: 'Монитор', type: 'Монитор', warehouse: 'Основной склад', location: 'Офис, этаж 3', department: 'Дизайн', attributes: { manufacturer: 'Dell', model: 'U2722D', diagonal: '27' }, history: [], movements: [], relatedTickets: [] },
        { id: 'LIC-00097', name: 'Лицензия Figma Professional', owner: 'Дизайн-команда', status: 'Истекает через 14 дней', lifecycle: 'В эксплуатации', className: 'Лицензия', type: 'Лицензия', warehouse: '—', location: 'Облачная лицензия', department: 'Дизайн', attributes: { vendor: 'Figma', expiry_date: '2026-10-24' }, history: [], movements: [], relatedTickets: [] },
        { id: 'LT-00244', name: 'Ноутбук для выдачи', owner: 'Склад', status: 'На складе', lifecycle: 'На складе', className: 'Ноутбук', type: 'Ноутбук', warehouse: 'Основной склад', location: 'Ячейка B-14', department: '—', attributes: { manufacturer: 'Dell', model: 'Latitude 5440', serial_number: 'SN-LT-244' }, history: [], movements: [], relatedTickets: [] },
    ];

    private readonly assetClasses: AssetClassOption[] = [
        { id: 1, code: 'laptop', name: 'Ноутбук', active: true, attributes: [{ code: 'manufacturer', name: 'Производитель', dataType: 'string', required: true, options: [] }, { code: 'model', name: 'Модель', dataType: 'string', required: true, options: [] }, { code: 'serial_number', name: 'Серийный номер', dataType: 'string', required: false, options: [] }] },
        { id: 2, code: 'server', name: 'Сервер', active: true, attributes: [{ code: 'manufacturer', name: 'Производитель', dataType: 'string', required: true, options: [] }, { code: 'model', name: 'Модель', dataType: 'string', required: true, options: [] }, { code: 'rack', name: 'Стойка', dataType: 'string', required: false, options: [] }] },
        { id: 3, code: 'monitor', name: 'Монитор', active: true, attributes: [{ code: 'manufacturer', name: 'Производитель', dataType: 'string', required: true, options: [] }, { code: 'model', name: 'Модель', dataType: 'string', required: true, options: [] }, { code: 'diagonal', name: 'Диагональ, дюймы', dataType: 'number', required: false, options: [] }] },
        { id: 4, code: 'license', name: 'Лицензия', active: true, attributes: [{ code: 'vendor', name: 'Поставщик', dataType: 'string', required: true, options: [] }, { code: 'expiry_date', name: 'Дата окончания', dataType: 'date', required: false, options: [] }] },
    ];

    private readonly escalations: Escalation[] = [
        { escalationId: 1, ticketId: 1044, ticketNumber: 'INC-1044', title: 'Медленная работа CRM', ticketTypeId: 1, ticketTypeName: 'Инцидент', statusId: 3, statusName: 'В работе', reason: 'OnSlaBreach:resolution', criticalityLevelId: 3, criticalityName: 'Высокий', escalationLevel: 1, assigneeId: null, assigneeName: null, initiatorUserId: null, initiatorName: 'Автоматически (SLA)', escalatedAt: '2026-10-10T09:00:00Z', acceptedByUserId: null, acceptedAt: null },
        { escalationId: 2, ticketId: 1039, ticketNumber: 'INC-1039', title: 'Недоступен файловый сервер', ticketTypeId: 1, ticketTypeName: 'Инцидент', statusId: 3, statusName: 'В работе', reason: 'OnSlaBreach:resolution', criticalityLevelId: 3, criticalityName: 'Высокий', escalationLevel: 1, assigneeId: null, assigneeName: null, initiatorUserId: null, initiatorName: 'Автоматически (SLA)', escalatedAt: '2026-10-10T08:30:00Z', acceptedByUserId: null, acceptedAt: null },
        { escalationId: 3, ticketId: 1031, ticketNumber: 'SR-1031', title: 'Подключение нового офиса', ticketTypeId: 2, ticketTypeName: 'Запрос на обслуживание', statusId: 3, statusName: 'В работе', reason: 'OnSlaBreach:resolution', criticalityLevelId: 2, criticalityName: 'Средний', escalationLevel: 1, assigneeId: null, assigneeName: null, initiatorUserId: null, initiatorName: 'Автоматически (SLA)', escalatedAt: '2026-10-10T08:00:00Z', acceptedByUserId: null, acceptedAt: null },
    ];

    private readonly ticketTypes: TicketType[] = [
        { id: 'incident', name: 'Инцидент', portalAvailable: true, repair: false, slaEnabled: true, reactionSla: '30 мин', resolutionSla: '4 ч', slaByCriticality: { Низкий: { reaction: '1 ч', resolution: '16 ч' }, Средний: { reaction: '30 мин', resolution: '8 ч' }, Высокий: { reaction: '15 мин', resolution: '4 ч' } } },
        { id: 'service-request', name: 'Запрос на обслуживание', portalAvailable: true, repair: false, slaEnabled: true, reactionSla: '1 ч', resolutionSla: '16 ч', slaByCriticality: { Низкий: { reaction: '4 ч', resolution: '24 ч' }, Средний: { reaction: '1 ч', resolution: '16 ч' }, Высокий: { reaction: '30 мин', resolution: '8 ч' } } },
        { id: 'repair', name: 'Тикет на ремонт', portalAvailable: false, repair: true, slaEnabled: true, reactionSla: '30 мин', resolutionSla: '8 ч', slaByCriticality: { Низкий: { reaction: '2 ч', resolution: '16 ч' }, Средний: { reaction: '30 мин', resolution: '8 ч' }, Высокий: { reaction: '15 мин', resolution: '4 ч' } } },
    ];

    private readonly assetHistory = new Map<string, AssetHistoryEntry[]>();
    private readonly assetMovements = new Map<string, AssetMovement[]>();
    private readonly escalationHistory: EscalationHistoryEntry[] = [];
    private manualAssignerUserId: number | null = null;
    private readonly agentGroups: AgentGroupOption[] = [
        { id: 1, code: 'network', name: 'Сеть', memberCount: 1 },
        { id: 2, code: 'workplace', name: 'Рабочие места', memberCount: 1 },
    ];
    private readonly auth = inject(AuthService);
    private tenants: TenantRecord[] = [
        {
            id: 1, code: 'nocode', name: 'Nocode', isActive: true, createdAt: '2026-01-15T10:00:00Z',
            maxUsers: 50, maxAssets: 500, maxTickets: 5000,
            isBlocked: false, currentUserCount: 12, currentAssetCount: 120, currentTicketCount: 1250,
            inactiveUserCount: 2, blockedUserCount: 0, lockedActiveUserCount: 0, activeUsersWithMfa: 9, mfaCoveragePercentage: 75,
            openTicketCount: 48, closedTicketCount: 1202, overdueSlaTicketCount: 3,
            ticketsCreatedLast7Days: 26, ticketsCreatedLast30Days: 104, lastActivityAt: '2026-02-01T10:00:00Z',
            ticketStatusCounts: [
                { code: 'new', name: 'Открыта', count: 12 },
                { code: 'in_progress', name: 'В работе', count: 36 },
                { code: 'closed', name: 'Закрыта', count: 1202 },
            ],
            firstAdmin: { userId: 1, login: 'owner.nocode', fullName: 'Владелец Nocode', email: 'owner@nocode.local', role: 'tenant_owner', isActive: true, isBlocked: false, isMfaEnabled: true },
            usersPercentage: 24, assetsPercentage: 24, ticketsPercentage: 25
        },
        {
            id: 2, code: 'demo', name: 'Демонстрационный тенант', isActive: true, createdAt: '2026-02-01T14:30:00Z',
            maxUsers: 100, maxAssets: 1000, maxTickets: 10000,
            isBlocked: false, currentUserCount: 25, currentAssetCount: 300, currentTicketCount: 2500,
            inactiveUserCount: 3, blockedUserCount: 1, lockedActiveUserCount: 1, activeUsersWithMfa: 10, mfaCoveragePercentage: 40,
            openTicketCount: 96, closedTicketCount: 2404, overdueSlaTicketCount: 8,
            ticketsCreatedLast7Days: 54, ticketsCreatedLast30Days: 218, lastActivityAt: '2026-02-02T14:00:00Z',
            ticketStatusCounts: [
                { code: 'new', name: 'Открыта', count: 38 },
                { code: 'in_progress', name: 'В работе', count: 58 },
                { code: 'closed', name: 'Закрыта', count: 2404 },
            ],
            firstAdmin: { userId: 2, login: 'owner.demo', fullName: 'Владелец Demo', email: 'owner@demo.local', role: 'tenant_owner', isActive: true, isBlocked: false, isMfaEnabled: false },
            usersPercentage: 25, assetsPercentage: 30, ticketsPercentage: 25
        },
    ];

    private readonly users: UserRecord[] = [
        { id: 1, fullName: 'Иван Петров', email: 'ivan.petrov@itsm.local', username: 'ivan.petrov', department: 'Сервис-деск', managerId: null, isActive: true, roleIds: [3, 4] },
        { id: 2, fullName: 'Сергей Волков', email: 'sergey.volkov@itsm.local', username: 'sergey.volkov', department: 'ИТ-инфраструктура', managerId: 1, isActive: true, roleIds: [3] },
        { id: 3, fullName: 'Анна Белова', email: 'anna.belova@itsm.local', username: 'anna.belova', department: 'Дизайн', managerId: 1, isActive: true, roleIds: [5] },
    ];

    private readonly systemRoles: SystemRoleOption[] = [
        { id: 1, code: 'tenant_admin', name: 'Администратор тенантов' },
        { id: 2, code: 'admin', name: 'Администратор' },
        { id: 3, code: 'agent', name: 'Инженер ТП' },
        { id: 4, code: 'manager', name: 'Руководитель' },
        { id: 5, code: 'portal_user', name: 'Пользователь портала' },
    ];

    private settings: AdminSettings = {
        assignmentMode: 'automatic',
        manager: 'Иван Петров',
        slaEnabled: true,
        slaMode: 'working-hours',
        workingHours: 'Пн–Пт, 09:00–18:00',
        workingDays: ['Пн', 'Вт', 'Ср', 'Чт', 'Пт'],
        holidays: [],
        criticalities: ['Низкий', 'Средний', 'Высокий'],
        statuses: [
            { name: 'Открыта', pausesSla: false, immutable: true },
            { name: 'Ожидает выполнения', pausesSla: false, immutable: true },
            { name: 'В работе', pausesSla: false, immutable: true },
            { name: 'Проверка', pausesSla: true, immutable: true },
            { name: 'Закрыта', pausesSla: true, immutable: true },
            { name: 'Ожидание пользователя', pausesSla: true, immutable: false },
        ],
        statusTransitions: {
            'Открыта': ['Ожидает выполнения'],
            'Ожидает выполнения': ['В работе'],
            'В работе': ['Проверка'],
            'Проверка': ['Закрыта', 'Ожидает выполнения'],
            'Закрыта': [],
            'Ожидание пользователя': [],
        },
        portalSlaFields: ['Время реакции', 'Время решения'],
        portalAccounts: ['portal.user'],
        engineers: ['Иван Петров', 'Сергей Волков'],
        tenantMode: 'saas',
        passwordPolicy: { minLength: 12, requireUppercase: true, requireSpecial: true, expiryDays: 90, maxFailedAttempts: 5, lockoutMinutes: 15 },
        reportAccessRoles: ['admin', 'manager'],
        allowAdminsCreateAdmins: true,
    };
    private serviceDeskHead: ServiceDeskHeadSetting = {
        userId: 1,
        login: 'ivan.petrov',
        fullName: 'Иван Петров',
    };

    private forms: TicketFormDefinition[] = this.ticketTypes.map(type => ({
        ticketTypeId: type.id,
        ticketTypeName: type.name,
        fields: [
            { id: `${type.id}-title`, name: 'Тема', type: 'string', required: true, visibleToRequester: true, immutable: true },
            { id: `${type.id}-description`, name: 'Описание', type: 'textarea', required: true, visibleToRequester: true, immutable: true },
            { id: `${type.id}-priority`, name: 'Критичность', type: 'dictionary', required: true, visibleToRequester: true, options: [...this.settings.criticalities], immutable: true },
            ...(type.repair ? [{ id: 'repair-asset', name: 'Актив', type: 'asset' as const, required: true, visibleToRequester: false, immutable: true }] : []),
            { id: `${type.id}-asset`, name: 'Связанный актив', type: 'asset', required: false, visibleToRequester: true },
            { id: `${type.id}-details`, name: 'Дополнительные сведения', type: 'textarea', required: false, visibleToRequester: true, hint: 'Укажите данные, которые помогут обработать заявку.' },
        ],
    }));

    private policies: EscalationPolicy[] = this.ticketTypes.map((type, index) => ({
        ticketTypeId: index + 1,
        ticketTypeName: type.name,
        onSlaBreach: !type.repair,
        onManual: true,
        isActive: true,
        managerUserId: 1,
    }));

    getOverview(periodDays = 7, _timeZoneId = 'UTC'): Observable<OverviewData> {
        const tickets = this.tickets.slice(0, 10);
        const buckets = createOverviewBuckets(new Date(), periodDays);
        return of({
            metrics: [
                { key: 'openTickets', label: 'Открытые заявки', value: this.tickets.filter(ticket => !isClosedStatus(ticket.status)).length },
                { key: 'overdueSla', label: 'Просроченные SLA', value: this.tickets.filter(ticket => ticket.slaRemaining === 'Просрочено').length },
                { key: 'trackedAssets', label: 'Активы в учёте', value: this.assets.filter(asset => asset.lifecycle !== 'Списан').length },
                { key: 'monthlyEscalations', label: 'Эскалации за месяц', value: this.escalationHistory.length },
            ],
            series: buckets.map(bucket => {
                const resolved = this.tickets.filter(ticket =>
                    isClosedStatus(ticket.status)
                    && ticket.closedOn
                    && new Date(ticket.closedOn) >= bucket.start
                    && new Date(ticket.closedOn) < bucket.endExclusive);
                return {
                    date: localDateKey(bucket.start),
                    endDate: localDateKey(new Date(bucket.endExclusive.getTime() - 86_400_000)),
                    resolvedOnTime: resolved.filter(ticket => ticket.slaRemaining !== 'Просрочено').length,
                    resolvedOverdue: resolved.filter(ticket => ticket.slaRemaining === 'Просрочено').length,
                };
            }),
            recentTickets: tickets.map(ticket => ({
                id: Number(ticket.id.replace(/\D/g, '')) || 0,
                ticketNumber: ticket.ticketNumber ?? ticket.id,
                title: ticket.title,
                status: ticket.status,
                priority: ticket.priority,
                assignee: ticket.assignee ?? null,
                slaDeadline: ticket.resolutionSlaDeadline ?? null,
                slaOverdue: ticket.slaRemaining === 'Просрочено',
                updatedAt: ticket.createdOn ?? new Date().toISOString(),
            })),
            auditEntries: [],
        });
    }

    getTickets(includeClosed = false, statusCodes?: string[], search?: string): Observable<Ticket[]> {
        let tickets = [...this.tickets];
        if (statusCodes?.length) {
            const statusNames = statusCodes.map(code => code === 'closed' ? 'Закрыта' : code);
            tickets = tickets.filter(ticket => statusNames.includes(ticket.status));
        } else if (!includeClosed) {
            tickets = tickets.filter(ticket => ticket.status !== 'Закрыта');
        }
        if (search?.trim()) {
            const term = search.trim().toLocaleLowerCase();
            tickets = tickets.filter(ticket => `${ticket.ticketNumber ?? ticket.id} ${ticket.title} ${ticket.requester}`.toLocaleLowerCase().includes(term));
        }
        return of(tickets);
    }
    getAssets(includeWrittenOff = false, stages?: string[], search?: string): Observable<AssetRecord[]> {
        let assets = this.assets.map(({ history, movements, relatedTickets, ...asset }) => asset);
        if (!includeWrittenOff) assets = assets.filter(asset => asset.lifecycle !== 'Списан');
        if (stages?.length) {
            const stageNames = stages.map(stage => stage === 'Decommissioned' ? 'Списан' : stage);
            assets = assets.filter(asset => !!asset.lifecycle && stageNames.includes(asset.lifecycle));
        }
        if (search?.trim()) {
            const term = search.trim().toLocaleLowerCase();
            assets = assets.filter(asset => `${asset.id} ${asset.name}`.toLocaleLowerCase().includes(term));
        }
        return of(assets);
    }
    getRepairAssets(): Observable<AssetRecord[]> {
        const userId = this.auth.getUserId();
        return of(this.assets
            .filter(asset => asset.assignedUserId === userId && asset.lifecycle === 'В эксплуатации')
            .map(({ history, movements, relatedTickets, ...asset }) => asset));
    }
    getAssetClasses(): Observable<AssetClassOption[]> { return of(this.assetClasses.filter(assetClass => assetClass.active).map(assetClass => ({ ...assetClass, attributes: assetClass.attributes.map(attribute => ({ ...attribute, options: [...attribute.options] })) }))); }
    getEscalations(): Observable<Escalation[]> { return of([...this.escalations]); }
    rejectEscalation(ticketRef: string, escalationId: number, reason: string): Observable<void> {
        const index = this.escalations.findIndex(item => item.ticketNumber === ticketRef && item.escalationId === escalationId);
        if (index < 0 || !reason.trim()) return this.fail('Проверьте эскалацию и причину отклонения.');
        if (this.escalations[index].reason !== 'OnManual') return this.fail('Автоматическую эскалацию нельзя отклонить.');
        const ticket = this.findTicket(ticketRef);
        const entry = this.escalationHistory.find(item => item.ticketId === ticketRef);
        if (entry && ticket.priority === entry.newPriority) ticket.priority = entry.previousPriority;
        ticket.escalationState = 'Rejected';
        this.escalations.splice(index, 1);
        this.recordTicketHistory(ticket, 'Эскалация отклонена. Причина: ' + reason, 'Руководитель');
        return of(undefined);
    }

    getEscalationAssignees() {
        const role = this.systemRoles.find(item => item.code === 'agent');
        return of(this.users.filter(user => user.isActive && role && user.roleIds.includes(role.id))
            .map(user => ({ id: user.id, name: user.fullName })));
    }
    acceptEscalation(ticketRef: string, escalationId?: number, assigneeId?: number): Observable<void> {
        const index = this.escalations.findIndex(item =>
            item.ticketNumber === ticketRef || String(item.ticketId) === ticketRef,
        );
        if (index < 0) return this.fail(`Эскалация по заявке «${ticketRef}» не найдена.`);
        const item = this.escalations[index];
        if (escalationId != null && item.escalationId !== escalationId) return this.fail('Эскалация изменилась.');
        const ticket = this.tickets.find(value => value.id === item.ticketNumber);
        if (ticket) {
            ticket.escalationState = 'Controlled';
            const user = this.users.find(value => value.id === assigneeId);
            if (user) {
                ticket.assigneeId = user.id;
                ticket.assignee = user.fullName;
            }
        }
        this.escalations.splice(index, 1);
        return of(undefined);
    }

    createTicket(request: CreateTicketRequest): Observable<Ticket> {
        const requester = this.users.find(user => user.id === request.requesterId);
        const requesterName = request.requesterId != null && requester ? requester.fullName : request.requester;
        const ticket: Ticket = {
            id: this.nextTicketId('SR'),
            title: request.title,
            requester: requesterName,
            team: request.category || 'Сервис-деск',
            priority: request.priority || 'Средний',
            status: 'Открыта',
            createdAt: new Intl.DateTimeFormat('ru-RU', { hour: '2-digit', minute: '2-digit' }).format(new Date()),
            slaRemaining: '—',
            type: request.type || 'Запрос на обслуживание',
            assignee: this.settings.assignmentMode === 'automatic' ? this.leastLoadedEngineer() : undefined,
            reactionSla: '00:00 / 00:30',
            resolutionSla: '00:00 / 04:00',
            assetId: request.assetId,
            createdOn: new Date().toISOString().slice(0, 10),
            fields: request.fields ?? {},
            requesterLogin: request.requesterLogin,
            requesterId: request.requesterId,
            creatorName: request.requester,
            history: [{ id: this.id('history'), event: 'Заявка создана', actor: request.requester, createdAt: this.now() }],
            comments: request.description ? [{ id: this.id('comment'), author: request.requester, message: request.description, createdAt: this.now(), internal: false, attachments: [] }] : [],
        };
        this.tickets = [ticket, ...this.tickets];
        if (ticket.assetId) this.findAsset(ticket.assetId).relatedTickets.unshift(ticket);
        return of(ticket);
    }

    getTicketTypes(): Observable<TicketType[]> { return of(this.ticketTypes.map(type => ({ ...type }))); }
    saveTicketTypes(ticketTypes: TicketType[]): Observable<TicketType[]> {
        if (!ticketTypes.some(type => type.repair && type.id === 'repair')) return this.fail('Встроенный тип «Тикет на ремонт» нельзя удалить.');
        this.ticketTypes.splice(0, this.ticketTypes.length, ...ticketTypes.map(type => ({ ...type })));
        return this.getTicketTypes();
    }

    changeTicketStatus(ticketId: string, statusId: number): Observable<Ticket> {
        const status = this.settings.statuses[statusId - 1]?.name;
        if (!status) return this.fail('Указан несуществующий статус заявки.');
        const ticket = this.findTicket(ticketId);
        if (!this.settings.statusTransitions[ticket.status]?.includes(status)) return this.fail(`Недопустимый переход: ${ticket.status} → ${status}`);
        const repairAsset = ticket.type === 'Тикет на ремонт' && status === 'В работе' && ticket.assetId
            ? this.findAsset(ticket.assetId)
            : null;
        if (repairAsset && !['На складе', 'В эксплуатации'].includes(repairAsset.lifecycle ?? '')
            && repairAsset.lifecycle !== 'В ремонте')
            return this.fail('Перед началом ремонта актив должен быть на складе или в эксплуатации.');
        ticket.status = status;
        if (repairAsset && repairAsset.lifecycle !== 'В ремонте') {
            const previousStage = repairAsset.lifecycle;
            repairAsset.lifecycle = 'В ремонте';
            repairAsset.status = 'В ремонте';
            this.addAssetHistory(repairAsset, 'Этап изменен: В ремонте', 'Инженер ТП', `${previousStage} → В ремонте · Заявка ${ticket.id}`);
        }
        if (status === 'Закрыта') ticket.closedOn = new Date().toISOString().slice(0, 10);
        this.recordTicketHistory(ticket, `Статус изменен: ${status}`, 'Инженер ТП');
        return of(ticket);
    }

    assignTicket(ticketId: string, assigneeId: number): Observable<Ticket> {
        if (this.settings.assignmentMode !== 'manual') return this.fail('Ручное назначение отключено настройками.');
        const assignee = this.settings.engineers?.[assigneeId - 1];
        if (!assignee) return this.fail('Исполнитель должен быть инженером ТП.');
        const ticket = this.findTicket(ticketId);
        ticket.assignee = assignee;
        this.recordTicketHistory(ticket, `Назначен исполнитель: ${assignee}`, 'Администратор');
        return of(ticket);
    }

    autoAssignTicket(ticketId: string): Observable<AutoAssignResult> {
        const ticket = this.findTicket(ticketId);
        if (ticket.status === 'Закрыта') return this.fail('Закрытую заявку нельзя перераспределить.');
        const engineers = this.settings.engineers ?? [];
        if (!engineers.length) return this.fail('Нет доступных активных инженеров для назначения.');
        const assignee = this.leastLoadedEngineer() ?? engineers[0];
        ticket.assignee = assignee;
        this.recordTicketHistory(ticket, `Автораспределение: назначен ${assignee}`, 'Система');
        const openTicketsCount = this.tickets.filter(item => item.assignee === assignee && item.status !== 'Закрыта').length;
        return of({
            ticketId,
            assigneeId: engineers.indexOf(assignee) + 1,
            assigneeName: assignee,
            openTicketsCount,
            reason: 'Назначен наименее загруженный инженер.',
        } satisfies AutoAssignResult);
    }

    getAssignmentSetting(): Observable<AssignmentSetting> {
        return of({
            mode: this.settings.assignmentMode === 'manual' ? 'manual' : 'auto',
            manualAssignerUserId: this.manualAssignerUserId,
            manualAssignerName: null,
            activeAgentsCount: this.settings.engineers?.length ?? 0,
        });
    }

    saveAssignmentSettingWithAssigner(mode: 'auto' | 'manual', manualAssignerUserId?: number | null): Observable<AssignmentSetting> {
        this.settings.assignmentMode = mode === 'manual' ? 'manual' : 'automatic';
        this.manualAssignerUserId = manualAssignerUserId ?? null;
        return this.getAssignmentSetting();
    }

    getAssignmentHistory(assigneeId?: number): Observable<AssignmentHistoryItem[]> {
        return of(this.tickets
            .filter(ticket => assigneeId == null || ticket.assigneeId === assigneeId)
            .map(ticket => ({
                ticketId: Number(ticket.id.replace(/\D/g, '')) || 0,
                ticketNumber: ticket.ticketNumber ?? ticket.id,
                title: ticket.title,
                previousAssigneeId: null,
                previousAssigneeName: null,
                newAssigneeId: ticket.assigneeId ?? null,
                newAssigneeName: ticket.assignee ?? null,
                strategy: 'least-loaded',
                openTicketsCount: 0,
                createdAt: ticket.createdAt ?? '',
                actorName: 'Система',
            } satisfies AssignmentHistoryItem)));
    }

    getAgentGroups(): Observable<AgentGroupOption[]> {
        return of(this.agentGroups.map(group => ({ ...group })));
    }

    saveAssignmentSetting(mode: 'auto' | 'manual'): Observable<AssignmentSetting> {
        this.settings.assignmentMode = mode === 'manual' ? 'manual' : 'automatic';
        return this.getAssignmentSetting();
    }

    changeTicketPriority(ticketId: string, priority: string): Observable<Ticket> {
        if (!this.settings.criticalities.includes(priority)) return this.fail('Выберите критичность из настроенной шкалы.');
        const ticket = this.findTicket(ticketId);
        const previous = ticket.priority;
        ticket.priority = priority;
        this.recordTicketHistory(ticket, `Критичность изменена: ${previous} → ${priority}`, 'Инженер ТП');
        return of(ticket);
    }

    getTicketComments(ticketId: string): Observable<TicketComment[]> {
        const ticket = this.findTicket(ticketId);
        const isOwner = ticket.requesterLogin === this.auth.getLogin();
        const isStaff = this.auth.getRole() === 'admin' || this.auth.getRole() === 'agent';
        if (!isOwner && !isStaff) return this.fail('Доступны только собственные заявки.');
        return of((ticket.comments ?? [])
            .filter(comment => isStaff || !comment.internal)
            .map(comment => ({ ...comment, attachments: [...comment.attachments] })));
    }

    getTicketHistory(ticketId: string): Observable<TicketHistory[]> {
        return of((this.findTicket(ticketId).history ?? []).map(entry => ({ ...entry })));
    }

    addTicketComment(
        ticketId: string,
        comment: Omit<TicketComment, 'id' | 'createdAt' | 'attachments' | 'attachmentRecords'>,
        attachments: File[],
    ): Observable<TicketComment> {
        const ticket = this.findTicket(ticketId);
        const isStaff = this.auth.getRole() === 'admin' || this.auth.getRole() === 'agent';
        if (comment.internal && !isStaff) return this.fail('Внутренние сообщения доступны только сотрудникам службы поддержки.');
        const added: TicketComment = {
            ...comment,
            id: this.id('comment'),
            createdAt: this.now(),
            attachments: attachments.map(file => file.name),
        };
        ticket.comments = [...(ticket.comments ?? []), added];
        this.recordTicketHistory(ticket, added.internal ? 'Добавлен внутренний комментарий' : 'Добавлен комментарий', added.author);
        return of(added);
    }

    downloadTicketAttachment(_ticketId: string, _attachment: TicketAttachment): Observable<Blob> {
        return throwError(() => new Error('Скачивание вложений недоступно в демонстрационном режиме.'));
    }

    escalateTicket(ticketId: string, initiator: string): Observable<EscalationHistoryEntry> {
        const ticket = this.findTicket(ticketId);
        if (ticket.status === 'Закрыта') return this.fail('Нельзя эскалировать закрытую заявку.');
        if (this.escalations.some(item => item.ticketNumber === ticket.id)) {
            return this.fail('Заявка уже эскалирована и ожидает принятия.');
        }
        const policy = this.policies.find(item => item.ticketTypeName === ticket.type);
        if (policy && (!policy.isActive || !policy.onManual)) return this.fail('Ручная эскалация отключена для этого типа заявки.');
        const previousPriority = ticket.priority;
        const current = this.settings.criticalities.indexOf(previousPriority);
        if (current < 0) return this.fail(`Критичность «${previousPriority}» отсутствует в настроенной шкале.`);
        const nextPriority = this.settings.criticalities[Math.min(current + 1, this.settings.criticalities.length - 1)] ?? previousPriority;
        ticket.priority = nextPriority;
        ticket.escalationState = 'Pending';
        const head = this.settings.manager || 'Руководитель службы поддержки';
        const recipients = current >= this.settings.criticalities.length - 1 ? [head, 'Администратор'] : [head];
        const entry: EscalationHistoryEntry = { ticketId, initiator, createdAt: this.now(), previousPriority, newPriority: nextPriority, recipients };
        this.escalationHistory.unshift(entry);
        const existingEscalation = this.escalations.findIndex(item => item.ticketNumber === ticket.id);
        if (existingEscalation >= 0) this.escalations.splice(existingEscalation, 1);
        this.escalations.unshift({
            escalationId: Math.max(0, ...this.escalations.map(item => item.escalationId)) + 1,
            ticketId: Number(ticket.id.replace(/\D/g, '')) || 0,
            ticketNumber: ticket.id,
            title: ticket.title,
            ticketTypeId: Number(ticket.typeId) || 1,
            ticketTypeName: ticket.type ?? '',
            statusId: ticket.statusId ?? 1,
            reason: 'OnManual',
            managerUserId: policy?.managerUserId ?? this.serviceDeskHead.userId,
            isMaximumCriticality: nextPriority === this.settings.criticalities.at(-1),
            statusName: ticket.status,
            criticalityLevelId: null,
            criticalityName: ticket.priority,
            escalationLevel: 1,
            assigneeId: ticket.assigneeId ?? null,
            assigneeName: ticket.assignee ?? null,
            initiatorUserId: null,
            initiatorName: initiator,
            escalatedAt: new Date().toISOString(),
            acceptedByUserId: null,
            acceptedAt: null,
        });
        this.recordTicketHistory(ticket, `Эскалация: ${previousPriority} → ${nextPriority}; уведомлены ${recipients.join(', ')}`, initiator);
        return of(entry);
    }

    getAssetDetails(assetId: string): Observable<AssetDetails> {
        const asset = this.findAsset(assetId);
        return of({ ...asset, history: [...asset.history], movements: [...asset.movements], relatedTickets: this.tickets.filter(ticket => ticket.assetId === asset.id) });
    }

    updateAsset(assetId: string, changes: Partial<CreateAssetRequest>): Observable<AssetDetails> {
        const asset = this.findAsset(assetId);
        if (changes.warehouseCode != null && changes.warehouseCode !== asset.warehouseCode)
            return this.fail('Склад можно изменить только через движение актива.');
        if (changes.assignedUserId != null && changes.assignedUserId !== asset.assignedUserId)
            return this.fail('Сотрудника можно назначить только при выдаче актива со склада.');
        if (changes.id === '' && asset.lifecycle !== 'Закуплен' && !asset.serialNumber)
            return this.fail('Для актива после закупки необходим инвентарный номер.');
        const oldValues = { name: asset.name, owner: asset.owner, location: asset.location, department: asset.department };
        const oldAttributes = { ...(asset.attributes ?? {}) };
        if (changes.id && changes.id !== asset.id && this.assets.some(item => item.id === changes.id)) return this.fail('Идентификатор актива должен быть уникальным.');
        Object.assign(asset, changes);
        for (const [key, value] of Object.entries(changes)) {
            const previous = oldValues[key as keyof typeof oldValues];
            if (previous !== undefined && previous !== value) this.addAssetHistory(asset, `Изменен атрибут «${key}»`, 'Инженер ТП', `${previous} → ${value}`);
        }
        for (const [code, value] of Object.entries(changes.attributes ?? {})) {
            if (oldAttributes[code] !== value) this.addAssetHistory(asset, `Изменен атрибут «${code}»`, 'Инженер ТП', `${oldAttributes[code] ?? '—'} → ${value}`);
        }
        return of({ ...asset, history: [...asset.history], movements: [...asset.movements], relatedTickets: [...asset.relatedTickets] });
    }

    deleteAsset(assetId: string): Observable<void> {
        const asset = this.findAsset(assetId);
        if (asset.lifecycle !== 'Закуплен') return this.fail('Удалить можно только актив на этапе «Закуплен».');
        this.assets.splice(this.assets.indexOf(asset), 1);
        return of(void 0);
    }

    createAsset(request: CreateAssetRequest): Observable<AssetDetails> {
        if (!request.id && !request.serialNumber) return this.fail('Укажите инвентарный или серийный номер актива.');
        if (request.warehouseCode && !request.id) return this.fail('Для размещения актива на складе укажите инвентарный номер.');
        if (request.assignedUserId) return this.fail('Сотрудника можно назначить только при выдаче актива со склада.');
        const lifecycle: AssetLifecycle = request.id && request.warehouseCode ? 'На складе' : 'Закуплен';
        const asset: AssetDetails = {
            recordId: request.id || this.id('asset'), id: request.id || '', name: request.name, type: request.type, className: request.className,
            owner: '—', status: lifecycle, lifecycle, warehouse: request.warehouse || (request.warehouseCode ? 'Склад' : '—'),
            location: request.location || '—', department: request.department || '—', attributes: request.attributes ?? {},
            serialNumber: request.serialNumber, warehouseCode: request.warehouseCode ?? null,
            history: [], movements: [], relatedTickets: [],
        };
        if (asset.id && this.assets.some(item => item.id === asset.id)) return this.fail('Идентификатор актива должен быть уникальным.');
        this.assets.unshift(asset);
        this.addAssetHistory(asset, `Создан актив на этапе «${lifecycle}»`, asset.id || 'Закупка', `${asset.className}: ${asset.name}`);
        return of({ ...asset });
    }

    moveAsset(assetId: string, request: AssetMovementRequest): Observable<AssetDetails> {
        const asset = this.findAsset(assetId);
        if (asset.lifecycle === 'Списан') return this.fail('Списанный актив нельзя перемещать.');
        if (request.kind === 'Выдача со склада') {
            if (asset.lifecycle !== 'На складе') return this.fail('Выдать можно только актив со склада.');
            if (!request.toUserId) return this.fail('Для выдачи укажите ID сотрудника.');
            asset.lifecycle = 'В эксплуатации';
            asset.owner = request.to;
            asset.assignedUserId = request.toUserId;
            asset.warehouseCode = null;
        } else if (request.kind === 'Возврат на склад') {
            if (asset.lifecycle !== 'В эксплуатации') return this.fail('Вернуть на склад можно только актив в эксплуатации.');
            if (!request.toWarehouseCode) return this.fail('Для возврата укажите код склада.');
            asset.lifecycle = 'На складе';
            asset.owner = 'Склад';
            asset.assignedUserId = null;
            asset.warehouseCode = request.toWarehouseCode;
        } else if (request.kind === 'Перемещение') {
            return this.fail('Перемещение допустимо только между складами.');
        } else if (request.kind === 'Перемещение между складами') {
            if (asset.lifecycle !== 'На складе') return this.fail('Перемещать между складами можно только актив на складе.');
            if (!request.toWarehouseCode) return this.fail('Для перемещения укажите код склада.');
            if (request.toWarehouseCode === asset.warehouseCode) return this.fail('Склад назначения должен отличаться от текущего.');
            asset.warehouseCode = request.toWarehouseCode;
        } else {
            return this.fail(`Неизвестный тип движения актива: ${request.kind}.`);
        }
        asset.status = asset.lifecycle ?? asset.status;
        const movement: AssetMovement = { id: this.id('movement'), ...request, actor: 'Инженер ТП', createdAt: this.now() };
        asset.movements.unshift(movement);
        this.addAssetHistory(asset, request.kind, movement.actor, `${request.from} → ${request.to}`);
        return of({ ...asset, history: [...asset.history], movements: [...asset.movements], relatedTickets: [...asset.relatedTickets] });
    }

    createRepairTicket(assetId: string, title: string): Observable<Ticket> {
        const asset = this.findAsset(assetId);
        if (!['На складе', 'В эксплуатации'].includes(asset.lifecycle ?? '')) return this.fail('Ремонт доступен для активов на складе или в эксплуатации.');
        if (asset.lifecycle === 'На складе' && !asset.warehouseCode) return this.fail('Для ремонта актив на складе должен быть привязан к складу.');
        if (asset.lifecycle === 'В эксплуатации' && !asset.assignedUserId) return this.fail('Для ремонта актив должен быть закреплен за сотрудником.');
        const ticket = this.createTicket({ title, requester: 'Инженер ТП', type: 'Тикет на ремонт', priority: 'Средний', assetId }).pipe();
        const created = this.tickets[0];
        asset.lifecycle = 'В ремонте';
        asset.status = 'В ремонте';
        this.addAssetHistory(asset, 'Создан тикет на ремонт', 'Инженер ТП', `${created.id}: ${title}`);
        return ticket;
    }

    closeRepairTicket(ticketId: string, request: RepairCloseRequest): Observable<Ticket> {
        if (!request.workDescription.trim()) return this.fail('Опишите, что ремонтировалось и что было заменено.');
        const ticket = this.findTicket(ticketId);
        if (ticket.type !== 'Тикет на ремонт' || !ticket.assetId) return this.fail('Тикет не связан с активом для ремонта.');
        if (ticket.status === 'Закрыта') return this.fail('Закрытая заявка не может быть открыта повторно.');
        const asset = this.findAsset(ticket.assetId);
        const lifecycle: AssetLifecycle = request.result === 'В эксплуатацию' ? 'В эксплуатации' : request.result === 'На склад' ? 'На складе' : 'Списан';
        if (request.result === 'В эксплуатацию') {
            const userId = asset.assignedUserId ?? request.repairToUserId;
            if (!userId) return this.fail('Для возврата в эксплуатацию укажите ID сотрудника.');
            asset.assignedUserId = userId;
            asset.warehouseCode = null;
        } else if (request.result === 'На склад') {
            const warehouseCode = asset.warehouseCode ?? request.repairToWarehouseCode;
            if (!warehouseCode) return this.fail('Для возврата на склад укажите код склада.');
            asset.warehouseCode = warehouseCode;
            asset.assignedUserId = null;
        } else {
            asset.warehouseCode = null;
            asset.assignedUserId = null;
        }
        asset.lifecycle = lifecycle;
        asset.status = lifecycle;
        ticket.status = 'Закрыта';
        ticket.closedOn = new Date().toISOString().slice(0, 10);
        this.recordTicketHistory(ticket, `Ремонт закрыт: ${request.workDescription}`, 'Инженер ТП');
        this.addAssetHistory(asset, 'Тикет на ремонт закрыт', 'Инженер ТП', `${request.workDescription}; этап: ${lifecycle}`);
        return of(ticket);
    }

    getFormTicketTypes(): Observable<TicketFormType[]> {
        return of(this.ticketTypes.map(type => ({
            id: type.id,
            name: type.name,
            code: type.repair ? 'repair' : null,
            isBuiltIn: type.builtIn ?? type.repair,
            isPortalAvailable: type.portalAvailable,
        })));
    }

    getFormTemplate(ticketTypeId: string, includeCommon = true): Observable<TicketFormDefinition> {
        const form = this.forms.find(item => item.ticketTypeId === ticketTypeId);
        if (ticketTypeId === 'common') {
            return of(form
                ? { ...form, fields: form.fields.map(field => ({ ...field, options: field.options ? [...field.options] : undefined })) }
                : { ticketTypeId: 'common', ticketTypeName: 'Общие поля', fields: [] });
        }
        if (!form) return this.fail('Форма для выбранного типа заявки не найдена.');
        const commonFields = includeCommon
            ? this.forms.find(item => item.ticketTypeId === 'common')?.fields ?? []
            : [];
        const mergedFields = [...commonFields, ...form.fields.filter(field => !commonFields.some(common => common.id === field.id))];
        return of({ ...form, fields: mergedFields.map(field => ({ ...field, options: field.options ? [...field.options] : undefined })) });
    }

    getForms(): Observable<TicketFormDefinition[]> { return of(this.forms.map(form => ({ ...form, fields: form.fields.map(field => ({ ...field, options: field.options ? [...field.options] : undefined })) }))); }

    saveForm(form: TicketFormDefinition): Observable<TicketFormDefinition> {
        const index = this.forms.findIndex(item => item.ticketTypeId === form.ticketTypeId);
        const oldForm = this.forms[index];
        if (form.ticketTypeId !== 'common' && !this.ticketTypes.some(type => type.id === form.ticketTypeId)) return this.fail('Тип заявки не найден.');
        if (form.ticketTypeId !== 'common') {
            for (const required of ['Тема', 'Описание', 'Критичность']) {
                if (!form.fields.some(field => field.name === required && field.immutable)) return this.fail(`Встроенное поле «${required}» нельзя удалить или изменить.`);
            }
        }
        const oldFields = new Set((oldForm?.fields ?? []).map(field => field.id));
        const nextFields = new Set(form.fields.map(field => field.id));
        const removed = [...oldFields].filter(id => !nextFields.has(id));
        if (removed.some(id => oldForm?.fields.find(field => field.id === id)?.type === 'asset' && this.tickets.some(ticket => ticket.type === form.ticketTypeName && ticket.assetId))) return this.fail('Нельзя удалить поле выбора актива, использованное в заявках.');
        for (const ticket of this.tickets) {
            for (const fieldId of removed) if (ticket.fields) delete ticket.fields[fieldId];
        }
        const saved = { ...form, fields: form.fields.map(field => ({ ...field })) };
        if (index < 0) this.forms.push(saved); else this.forms[index] = saved;
        return of(saved);
    }

    getEscalationPolicies(): Observable<EscalationPolicy[]> { return of(this.policies.map(policy => ({ ...policy }))); }
    saveEscalationPolicies(policies: EscalationPolicy[]): Observable<EscalationPolicy[]> { this.policies = policies.map(policy => ({ ...policy })); return of(this.policies); }
    getEscalationManagerOptions(): Observable<EscalationManagerOption[]> {
        const roleIds = new Set(this.systemRoles.filter(role => role.code === 'manager').map(role => role.id));
        return of(this.users
            .filter(user => user.isActive && user.roleIds.some(roleId => roleIds.has(roleId)))
            .map(user => {
                return {
                    id: user.id,
                    fullName: user.fullName,
                    roleName: 'Руководитель',
                };
            }));
    }
    getEscalationHistory(): Observable<EscalationHistoryRecord[]> {
        return of(this.escalationHistory.map((entry, index) => ({
            id: index + 1,
            ticketNumber: entry.ticketId,
            ticketTitle: this.tickets.find(ticket => ticket.id === entry.ticketId)?.title ?? '',
            initiator: entry.initiator,
            reason: 'OnManual',
            previousCriticality: entry.previousPriority,
            newCriticality: entry.newPriority,
            recipients: [...entry.recipients],
            createdAt: entry.createdAt,
            acceptedBy: null,
            acceptedAt: null,
        })));
    }
    getAdminSettings(): Observable<AdminSettings> { return of({ ...this.settings, ticketTypes: structuredClone(this.ticketTypes), criticalities: [...this.settings.criticalities], statuses: this.settings.statuses.map(status => ({ ...status })), statusTransitions: Object.fromEntries(Object.entries(this.settings.statusTransitions).map(([status, targets]) => [status, [...targets]])), workingDays: [...this.settings.workingDays], holidays: [...this.settings.holidays],     portalSlaFields: [...this.settings.portalSlaFields], portalAccounts: [...(this.settings.portalAccounts ?? [])], engineers: [...(this.settings.engineers ?? [])], passwordPolicy: this.settings.passwordPolicy ? { ...this.settings.passwordPolicy } : undefined, reportAccessRoles: [...(this.settings.reportAccessRoles ?? [])], allowAdminsCreateAdmins: this.settings.allowAdminsCreateAdmins ?? true }); }
    getServiceDeskHead(): Observable<ServiceDeskHeadSetting> { return of({ ...this.serviceDeskHead }); }
    saveServiceDeskHead(userId: number): Observable<ServiceDeskHeadSetting> {
        const user = this.users.find(candidate => candidate.id === userId && candidate.isActive && candidate.roleIds.includes(4));
        if (!user) return this.fail('Выберите активного руководителя.');
        this.serviceDeskHead = { userId: user.id, login: user.username, fullName: user.fullName };
        return this.getServiceDeskHead();
    }
    saveAdminSettings(settings: AdminSettings, ticketTypes?: TicketType[]): Observable<AdminSettings> {
        if (settings.criticalities.length < 3 || settings.criticalities.length > 5) return this.fail('Шкала критичности должна содержать от 3 до 5 уровней.');
        if (settings.slaMode === 'working-hours' && !settings.workingDays.length) return this.fail('Выберите хотя бы один рабочий день.');
        for (const required of ['Открыта', 'Ожидает выполнения', 'В работе', 'Проверка', 'Закрыта']) {
            if (!settings.statuses.some(status => status.name === required && status.immutable)) return this.fail(`Стандартный статус «${required}» нельзя удалить.`);
        }
        if ((settings.statusTransitions['Закрыта'] ?? []).length) return this.fail('Из закрытого статуса нельзя повторно открыть заявку.');
        const statusNames = new Set(settings.statuses.map(status => status.name));
        if (Object.entries(settings.statusTransitions).some(([source, targets]) => !statusNames.has(source) || targets.some(target => !statusNames.has(target) || target === 'Открыта' || target === source))) return this.fail('Переходы должны ссылаться на существующие статусы и не открывать закрытые заявки заново.');
        this.settings = { ...settings, criticalities: [...settings.criticalities], statuses: settings.statuses.map(status => ({ ...status })), statusTransitions: Object.fromEntries(Object.entries(settings.statusTransitions).map(([status, targets]) => [status, [...targets]])), workingDays: [...settings.workingDays], holidays: [...settings.holidays], portalSlaFields: [...settings.portalSlaFields], portalAccounts: [...(settings.portalAccounts ?? [])], engineers: [...(settings.engineers ?? [])], passwordPolicy: settings.passwordPolicy ? { ...settings.passwordPolicy } : undefined, reportAccessRoles: [...(settings.reportAccessRoles ?? [])], allowAdminsCreateAdmins: settings.allowAdminsCreateAdmins ?? true };
        if (ticketTypes) {
            this.settings.archivedTicketTypes = [...(settings.archivedTicketTypes ?? []), ...this.ticketTypes]
                .filter(type => !ticketTypes.some(active => active.id === type.id));
        }
        if (ticketTypes) this.ticketTypes.splice(0, this.ticketTypes.length, ...ticketTypes.map(type => ({ ...type, slaByCriticality: type.slaByCriticality ? { ...type.slaByCriticality } : undefined })));
        return this.getAdminSettings();
    }

    getReports(_from?: string, _to?: string): Observable<ReportSummary[]> {
        const open = this.tickets.filter(ticket => ticket.status !== 'Закрыта').length;
        return of([
            { id: 'tickets-status', title: 'Заявки по статусам', description: 'Количество заявок в статусах за период', value: open, count: open },
            { id: 'tickets-type', title: 'Заявки по типам', description: 'Распределение заявок по типам', value: this.tickets.length, count: this.tickets.length },
            { id: 'engineer-load', title: 'Нагрузка исполнителей', description: 'Назначенные заявки исполнителям', value: this.tickets.filter(ticket => ticket.assignee).length, count: this.tickets.filter(ticket => ticket.assignee).length },
            { id: 'returns', title: 'Возвраты активов', description: 'Возвраты активов на склад за период', value: 2, count: 2 },
            { id: 'repairs', title: 'Ремонты', description: 'Заявки на ремонт за период', value: this.tickets.filter(ticket => ticket.type === 'Тикет на ремонт').length, count: this.tickets.filter(ticket => ticket.type === 'Тикет на ремонт').length },
            { id: 'assets-stage', title: 'Активы по этапам', description: 'Активы по этапам жизненного цикла', value: this.assets.length, count: this.assets.length },
            { id: 'asset-movements', title: 'Движения активов', description: 'Операции перемещения активов', value: this.assets.reduce((count, asset) => count + asset.movements.length, 0), count: this.assets.reduce((count, asset) => count + asset.movements.length, 0) },
        ]);
    }

    getReportDetails(_reportType: string, _from: string | undefined, _to: string | undefined, skip: number, take: number): Observable<ReportDetail> {
        const items = this.tickets.slice(skip, skip + take).map(ticket => ({
            values: { number: ticket.ticketNumber || ticket.id, title: ticket.title, status: ticket.status },
        }));
        return of({
            columns: [{ key: 'number', label: 'Номер' }, { key: 'title', label: 'Тема' }, { key: 'status', label: 'Статус' }],
            items,
            total: this.tickets.length,
            skip,
            take,
        });
    }

    downloadReportCsv(_reportType: string, _from: string | undefined, _to: string | undefined): Observable<Blob> {
        return of(new Blob(['\uFEFFНомер;Тема;Статус\r\n'], { type: 'text/csv;charset=utf-8' }));
    }

    getPortalTickets(): Observable<Ticket[]> {
        const login = this.auth.getLogin();
        return of(this.tickets.filter(ticket => ticket.requesterLogin === login).map(ticket => ({ ...ticket })));
    }

    getPortalTicketTypes(): Observable<PortalTicketType[]> {
        return of(this.ticketTypes
            .filter(type => type.portalAvailable || type.repair)
            .map((type, index) => ({ id: index + 1, name: type.name, repair: type.repair })));
    }

    getRequesters(): Observable<RequesterOption[]> {
        return of(this.users
            .filter(user => user.isActive)
            .map(user => ({
                id: user.id,
                username: user.username,
                fullName: user.fullName,
                department: user.department || null,
                email: user.email || null,
            })));
    }

    createPortalTicket(request: PortalTicketRequest): Observable<Ticket> {
        const type = this.ticketTypes.find(item => item.name === request.type);
        if (!type || type.repair || !type.portalAvailable) return this.fail('Этот тип заявки недоступен на портале.');
        const ticket = this.createTicket({ ...request, requesterLogin: this.auth.getLogin() });
        const created = this.tickets[0];
        created.comments = [...(created.comments ?? []), ...(request.attachments?.length ? [{ id: this.id('comment'), author: request.requester, message: `${request.attachments.length} файл(а) приложено к заявке.`, createdAt: this.now(), internal: false, attachments: request.attachments.map(file => file.name) }] : [])];
        return ticket;
    }

    addPortalComment(ticketId: string, message: string, attachments: File[]): Observable<TicketComment> {
        const ticket = this.findTicket(ticketId);
        if (ticket.requesterLogin !== this.auth.getLogin()) return this.fail('Доступны только собственные заявки.');
        return this.addTicketComment(ticketId, { author: ticket.requester, message, internal: false }, attachments);
    }

    reviewPortalTicket(ticketId: string, accepted: boolean, comment?: string): Observable<Ticket> {
        const ticket = this.findTicket(ticketId);
        if (ticket.requesterLogin !== this.auth.getLogin()) return this.fail('Доступны только собственные заявки.');
        if (ticket.status !== 'Проверка') return this.fail('Заявку можно проверить только в статусе «Проверка».');
        const statusName = accepted ? 'Закрыта' : 'Ожидает выполнения';
        const statusId = this.settings.statuses.findIndex(status => status.name === statusName) + 1;
        if (!accepted && comment?.trim()) {
            ticket.comments = [...(ticket.comments ?? []), {
                id: this.id('comment'),
                author: ticket.requester,
                message: comment.trim(),
                createdAt: this.now(),
                internal: false,
                attachments: [],
            }];
        }
        return this.changeTicketStatus(ticketId, statusId);
    }

    createPortalAccount(request: CreatePortalAccountRequest): Observable<string> {
        const username = request.username.trim();
        const policy = this.settings.passwordPolicy;
        if (!username) return this.fail('Укажите логин пользователя.');
        if ((this.settings.portalAccounts ?? []).includes(username)) return this.fail('Учетная запись уже существует.');
        if (request.temporaryPassword.length < (policy?.minLength ?? 12)) return this.fail(`Пароль должен содержать минимум ${policy?.minLength ?? 12} символов.`);
        if (policy?.requireUppercase && !/[A-ZА-Я]/.test(request.temporaryPassword)) return this.fail('В пароле должна быть заглавная буква.');
        if (policy?.requireSpecial && !/[^a-zA-Zа-яА-Я0-9]/.test(request.temporaryPassword)) return this.fail('В пароле должен быть специальный символ.');
        this.settings.portalAccounts = [...(this.settings.portalAccounts ?? []), username];
        return of(username);
    }

    getTenants(): Observable<TenantRecord[]> {
        if (this.settings.tenantMode !== 'saas') return this.fail('Управление тенантами доступно только в SaaS-поставке.');
        return of(this.tenants.map(tenant => ({ ...tenant })));
    }

    getTenant(tenantId: number): Observable<TenantRecord> {
        if (this.settings.tenantMode !== 'saas') return this.fail('Управление тенантами доступно только в SaaS-поставке.');
        const tenant = this.tenants.find(t => t.id === tenantId);
        if (!tenant) return this.fail('Тенант не найден.');
        return of({ ...tenant });
    }

    resetTenantOwnerPassword(tenantId: number): Observable<ResetTenantOwnerPasswordResponse> {
        if (this.settings.tenantMode !== 'saas') return this.fail('Управление тенантами доступно только в SaaS-поставке.');
        const tenant = this.tenants.find(item => item.id === tenantId);
        if (!tenant?.firstAdmin) return this.fail('Владелец тенанта не найден.');
        return of({ tenantId, ownerUserId: tenant.firstAdmin.userId, temporaryPassword: 'Mock-Temporary-Password-9!' });
    }

    resetTenantOwnerMfa(tenantId: number): Observable<{ message: string }> {
        if (this.settings.tenantMode !== 'saas') return this.fail('Управление тенантами доступно только в SaaS-поставке.');
        const tenant = this.tenants.find(item => item.id === tenantId);
        if (!tenant?.firstAdmin) return this.fail('Владелец тенанта не найден.');
        tenant.firstAdmin = { ...tenant.firstAdmin, isMfaEnabled: false };
        return of({ message: 'MFA владельца сброшена.' });
    }

    createTenant(request: CreateTenantRequest): Observable<TenantRecord> {
        if (this.settings.tenantMode !== 'saas') return this.fail('Управление тенантами доступно только в SaaS-поставке.');
        const name = request.name.trim();
        if (!name || !request.firstAdminLogin) return this.fail('Название тенанта и логин администратора обязательны.');
        
        const tenant: TenantRecord = {
            id: Math.max(0, ...this.tenants.map(t => typeof t.id === 'number' ? t.id : 0)) + 1,
            code: name.toLowerCase().replace(/\s+/g, '-'),
            name,
            isActive: true,
            createdAt: new Date().toISOString(),
            maxUsers: request.maxUsers ?? 100,
            maxAssets: request.maxAssets ?? 1000,
            maxTickets: request.maxTickets ?? 10000,
            isBlocked: false,
            currentUserCount: 0,
            currentAssetCount: 0,
            currentTicketCount: 0,
            inactiveUserCount: 0,
            blockedUserCount: 0,
            lockedActiveUserCount: 0,
            activeUsersWithMfa: 0,
            mfaCoveragePercentage: 0,
            openTicketCount: 0,
            closedTicketCount: 0,
            overdueSlaTicketCount: 0,
            ticketsCreatedLast7Days: 0,
            ticketsCreatedLast30Days: 0,
            lastActivityAt: null,
            ticketStatusCounts: [],
            usersPercentage: 0,
            assetsPercentage: 0,
            ticketsPercentage: 0,
            firstAdmin: {
                userId: 0,
                login: request.firstAdminLogin,
                fullName: request.firstAdminFullName,
                email: request.firstAdminEmail,
                role: 'tenant_owner',
                isActive: true,
                isBlocked: false,
                isMfaEnabled: false,
            },
        };
        this.tenants.unshift(tenant);
        return of({ ...tenant });
    }

    updateTenant(tenantId: number, request: UpdateTenantRequest): Observable<TenantRecord> {
        if (this.settings.tenantMode !== 'saas') return this.fail('Управление тенантами доступно только в SaaS-поставке.');
        const tenant = this.tenants.find(t => t.id === tenantId);
        if (!tenant) return this.fail('Тенант не найден.');
        
        if (request.maxUsers) tenant.maxUsers = request.maxUsers;
        if (request.maxAssets) tenant.maxAssets = request.maxAssets;
        if (request.maxTickets) tenant.maxTickets = request.maxTickets;
        
        // Пересчитываем проценты
        tenant.usersPercentage = tenant.maxUsers > 0 ? (tenant.currentUserCount / tenant.maxUsers) * 100 : 0;
        tenant.assetsPercentage = tenant.maxAssets > 0 ? (tenant.currentAssetCount / tenant.maxAssets) * 100 : 0;
        tenant.ticketsPercentage = tenant.maxTickets > 0 ? (tenant.currentTicketCount / tenant.maxTickets) * 100 : 0;
        
        return of({ ...tenant });
    }

    setTenantActive(tenantId: number, isActive: boolean): Observable<TenantRecord> {
        if (this.settings.tenantMode !== 'saas') return this.fail('Управление тенантами доступно только в SaaS-поставке.');
        const tenant = this.tenants.find(t => t.id === tenantId);
        if (!tenant) return this.fail('Тенант не найден.');
        tenant.isActive = isActive;
        return of({ ...tenant });
    }

    blockTenant(tenantId: number, request: BlockTenantRequest): Observable<TenantRecord> {
        if (this.settings.tenantMode !== 'saas') return this.fail('Управление тенантами доступно только в SaaS-поставке.');
        const tenant = this.tenants.find(t => t.id === tenantId);
        if (!tenant) return this.fail('Тенант не найден.');
        
        tenant.isBlocked = true;
        tenant.blockReason = request.reason;
        tenant.blockedAt = new Date().toISOString();
        tenant.blockedUntil = request.blockedUntil;
        
        return of({ ...tenant });
    }

    unblockTenant(tenantId: number): Observable<TenantRecord> {
        if (this.settings.tenantMode !== 'saas') return this.fail('Управление тенантами доступно только в SaaS-поставке.');
        const tenant = this.tenants.find(t => t.id === tenantId);
        if (!tenant) return this.fail('Тенант не найден.');
        
        tenant.isBlocked = false;
        tenant.blockReason = undefined;
        tenant.blockedAt = undefined;
        tenant.blockedUntil = undefined;
        
        return of({ ...tenant });
    }

    deleteTenant(tenantId: number): Observable<void> {
        if (this.settings.tenantMode !== 'saas') return this.fail('Управление тенантами доступно только в SaaS-поставке.');
        const index = this.tenants.findIndex(t => t.id === tenantId);
        if (index === -1) return this.fail('Тенант не найден.');
        this.tenants.splice(index, 1);
        return of(void 0);
    }

    getUsers(): Observable<UserRecord[]> {
        return of(this.users.map(user => ({ ...user, roleIds: [...user.roleIds] })));
    }

    getSystemRoles(): Observable<SystemRoleOption[]> {
        return of(this.systemRoles.map(role => ({ ...role })));
    }

    setUserActive(userId: number, isActive: boolean): Observable<UserRecord> {
        const user = this.users.find(item => item.id === userId);
        if (!user) return this.fail('Пользователь не найден.');
        user.isActive = isActive;
        return of({ ...user, roleIds: [...user.roleIds] });
    }

    createUser(request: CreateUserRequest): Observable<UserRecord> {
        const email = request.email.trim().toLocaleLowerCase();
        const username = request.username.trim();
        const policy = this.settings.passwordPolicy;

        if (!request.fullName.trim() || !request.department.trim() || !email || !username) return this.fail('Заполните все основные данные пользователя.');
        if (this.users.some(user => user.email.toLocaleLowerCase() === email || user.username.toLocaleLowerCase() === username.toLocaleLowerCase())) return this.fail('Пользователь с таким email или username уже существует.');
        if (!request.roleIds.length) return this.fail('Назначьте пользователю хотя бы одну роль.');
        if (request.managerId && !this.users.some(user => user.id === request.managerId && user.isActive)) return this.fail('Выберите действующего руководителя из списка.');
        if (request.password.length < (policy?.minLength ?? 12)) return this.fail(`Пароль должен содержать минимум ${policy?.minLength ?? 12} символов.`);
        if (policy?.requireUppercase && !/[A-ZА-Я]/.test(request.password)) return this.fail('В пароле должна быть заглавная буква.');
        if (policy?.requireSpecial && !/[^a-zA-Zа-яА-Я0-9]/.test(request.password)) return this.fail('В пароле должен быть специальный символ.');

        const user: UserRecord = {
            id: Math.max(0, ...this.users.map(item => item.id)) + 1,
            fullName: request.fullName.trim(),
            email,
            username,
            department: request.department.trim(),
            managerId: request.managerId,
            isActive: true,
            roleIds: [...request.roleIds],
        };
        this.users.unshift(user);
        return of({ ...user, roleIds: [...user.roleIds] });
    }

    updateUser(userId: number, changes: Partial<UserRecord>): Observable<UserRecord> {
        const user = this.users.find(u => u.id === userId);
        if (!user) return this.fail('Пользователь не найден.');

        const email = changes.email?.trim().toLocaleLowerCase();
        const username = changes.username?.trim();
        const policy = this.settings.passwordPolicy;

        if (email && email !== user.email && this.users.some(u => u.id !== userId && u.email.toLocaleLowerCase() === email)) return this.fail('Пользователь с таким email уже существует.');
        if (username && username !== user.username && this.users.some(u => u.id !== userId && u.username.toLocaleLowerCase() === username.toLocaleLowerCase())) return this.fail('Пользователь с таким username уже существует.');
        if (changes.managerId && !this.users.some(u => u.id === changes.managerId && u.isActive)) return this.fail('Выберите действующего руководителя из списка.');
        if (changes.roleIds && !changes.roleIds.length) return this.fail('Назначьте пользователю хотя бы одну роль.');

        if (changes.fullName !== undefined) user.fullName = changes.fullName.trim();
        if (email) user.email = email;
        if (username) user.username = username;
        if (changes.department !== undefined) user.department = changes.department.trim();
        if (changes.managerId !== undefined) user.managerId = changes.managerId;
        if (changes.isActive !== undefined) user.isActive = changes.isActive;
        if (changes.roleIds !== undefined) user.roleIds = [...changes.roleIds];

        return of({ ...user, roleIds: [...user.roleIds] });
    }

    private nextTicketId(prefix: string): string {
        const highest = this.tickets.reduce((value, ticket) => {
            const match = ticket.id.match(/(\d+)$/);
            return match ? Math.max(value, Number(match[1])) : value;
        }, 1000);
        return `${prefix}-${String(highest + 1).padStart(4, '0')}`;
    }

    private leastLoadedEngineer(): string | undefined {
        return (this.settings.engineers ?? []).map(engineer => ({
            engineer,
            openCount: this.tickets.filter(ticket => ticket.assignee === engineer && ticket.status !== 'Закрыта').length,
        })).sort((left, right) => left.openCount - right.openCount)[0]?.engineer;
    }

    private id(prefix: string): string { return `${prefix}-${Date.now()}-${Math.random().toString(36).slice(2, 7)}`; }
    private now(): string { return new Intl.DateTimeFormat('ru-RU', { dateStyle: 'short', timeStyle: 'short' }).format(new Date()); }
    private fail<T>(message: string): Observable<T> { return new Observable(subscriber => subscriber.error(new Error(message))); }
    private findTicket(ticketId: string): Ticket { const ticket = this.tickets.find(item => item.id === ticketId); if (!ticket) throw new Error('Заявка не найдена.'); return ticket; }
    private findAsset(assetId: string): AssetDetails { const asset = this.assets.find(item => item.id === assetId || item.recordId === assetId); if (!asset) throw new Error('Актив не найден.'); return asset; }
    private recordTicketHistory(ticket: Ticket, event: string, actor: string): void { ticket.history = [{ id: this.id('history'), event, actor, createdAt: this.now() }, ...(ticket.history ?? [])]; }
    private addAssetHistory(asset: AssetDetails, event: string, actor: string, details: string): void {
        const entry: AssetHistoryEntry = { id: this.id('asset-history'), event, actor, details, createdAt: this.now() };
        asset.history.unshift(entry);
        this.assetHistory.set(asset.id, asset.history);
    }
}

function isClosedStatus(status: string): boolean {
    const normalized = status.toLocaleLowerCase();
    return normalized.includes('закрыт') || normalized.includes('решён') || normalized.includes('решен');
}

function createOverviewBuckets(today: Date, periodDays: number): { start: Date; end: Date; endExclusive: Date }[] {
    const localToday = new Date(today.getFullYear(), today.getMonth(), today.getDate());
    const makeBucket = (start: Date, end: Date) => {
        const endExclusive = new Date(end);
        endExclusive.setDate(endExclusive.getDate() + 1);
        return { start, end, endExclusive };
    };

    if (periodDays === 7) {
        const firstDay = new Date(localToday);
        firstDay.setDate(firstDay.getDate() - 6);
        return Array.from({ length: 7 }, (_, index) => {
            const date = new Date(firstDay);
            date.setDate(firstDay.getDate() + index);
            return makeBucket(date, date);
        });
    }

    if (periodDays === 30) {
        const monthStart = new Date(localToday.getFullYear(), localToday.getMonth(), 1);
        const monthEnd = new Date(localToday.getFullYear(), localToday.getMonth() + 1, 0);
        const buckets = [];
        for (let start = monthStart; start <= monthEnd;) {
            const end = new Date(start);
            end.setDate(end.getDate() + (7 - end.getDay()) % 7);
            if (end > monthEnd) end.setTime(monthEnd.getTime());
            buckets.push(makeBucket(start, end));
            start = new Date(end);
            start.setDate(start.getDate() + 1);
        }
        return buckets;
    }

    const firstMonth = new Date(localToday.getFullYear(), localToday.getMonth() - 2, 1);
    return Array.from({ length: 3 }, (_, index) => {
        const start = new Date(firstMonth.getFullYear(), firstMonth.getMonth() + index, 1);
        const end = new Date(start.getFullYear(), start.getMonth() + 1, 0);
        return makeBucket(start, end);
    });
}

function localDateKey(date: Date): string {
    const year = date.getFullYear();
    const month = String(date.getMonth() + 1).padStart(2, '0');
    const day = String(date.getDate()).padStart(2, '0');
    return `${year}-${month}-${day}`;
}
