import { ComponentFixture, TestBed } from '@angular/core/testing';
import { HttpErrorResponse } from '@angular/common/http';
import { ActivatedRoute, convertToParamMap } from '@angular/router';
import { BehaviorSubject, of, throwError } from 'rxjs';
import { AuthService } from '../../core/auth/auth.service';
import { HttpWorkspaceApiService } from '../../core/workspace/http-workspace-api.service';
import { WorkspaceService } from '../../core/workspace/workspace.service';
import { Ticket, TicketComment, TicketFormDefinition } from '../../core/workspace/workspace.models';
import { TicketQueueComponent } from './ticket-queue';
import { DictionaryApiService } from '../../core/dictionaries/dictionary.service';

describe('TicketQueueComponent real queue', () => {
    const openTicket: Ticket = {
        id: '42',
        title: 'Не подключается VPN',
        requester: 'Иван Иванов',
        team: '',
        priority: 'Высокий',
        status: 'Открыта',
        createdAt: '2026-10-31T10:00:00Z',
        slaRemaining: '2 ч',
        type: 'Инцидент',
        statusId: 1,
        reactionSlaDeadline: '2030-10-31T12:00:00Z',
        resolutionSlaDeadline: '2030-11-01T10:00:00Z',
    };
    const assignedTicket: Ticket = {
        ...openTicket,
        id: '43',
        title: 'Не работает принтер',
        status: 'В работе',
        statusId: 3,
        assignee: 'Пётр Петров',
        assigneeId: 5,
    };

    let api: {
        getTickets: ReturnType<typeof vi.fn>;
        getUsers: ReturnType<typeof vi.fn>;
        getTicketLookups: ReturnType<typeof vi.fn>;
        getAssetDetails: ReturnType<typeof vi.fn>;
        getTicketStatusTransitions: ReturnType<typeof vi.fn>;
        knownAssigneeNames: ReturnType<typeof vi.fn>;
        knownAssignableAssignees: ReturnType<typeof vi.fn>;
        resolveStatusId: ReturnType<typeof vi.fn>;
        resolveAssigneeId: ReturnType<typeof vi.fn>;
        changeTicketStatus: ReturnType<typeof vi.fn>;
        escalateTicket: ReturnType<typeof vi.fn>;
        assignTicket: ReturnType<typeof vi.fn>;
        getTicketComments: ReturnType<typeof vi.fn>;
        getTicketCommentsPage: ReturnType<typeof vi.fn>;
        getTicketHistory: ReturnType<typeof vi.fn>;
        getTicketHistoryPage: ReturnType<typeof vi.fn>;
        addTicketComment: ReturnType<typeof vi.fn>;
        getPortalTicketTypes: ReturnType<typeof vi.fn>;
        getFormTemplate: ReturnType<typeof vi.fn>;
        getRequesters: ReturnType<typeof vi.fn>;
        createPortalTicket: ReturnType<typeof vi.fn>;
    };
    let queryParams: BehaviorSubject<ReturnType<typeof convertToParamMap>>;

    beforeEach(async () => {
        queryParams = new BehaviorSubject(convertToParamMap({}));
        api = {
            getTickets: vi.fn().mockReturnValue(of([openTicket, assignedTicket])),
            getUsers: vi.fn().mockReturnValue(of([])),
            getTicketLookups: vi.fn().mockReturnValue(of({
                types: [{ id: 1, code: 'incident', name: 'Инцидент' }],
                statuses: [
                    { id: 1, code: 'new', name: 'Открыта' },
                    { id: 2, code: 'pending', name: 'Ожидает выполнения' },
                    { id: 3, code: 'in_progress', name: 'В работе' },
                    { id: 4, code: 'verification', name: 'Проверка' },
                    { id: 5, code: 'closed', name: 'Закрыта' },
                ],
                transitions: [],
                assignees: [{ id: 5, name: 'Пётр Петров' }],
            })),
            getAssetDetails: vi.fn().mockReturnValue(of({
                ...openTicket,
                assignedUserId: null,
                warehouseCode: null,
            })),
            getTicketStatusTransitions: vi.fn().mockReturnValue(of([
                { fromStatusId: 1, toStatusId: 2, fromStatusName: 'Открыта', toStatusName: 'Ожидает выполнения' },
                { fromStatusId: 2, toStatusId: 3, fromStatusName: 'Ожидает выполнения', toStatusName: 'В работе' },
                { fromStatusId: 3, toStatusId: 4, fromStatusName: 'В работе', toStatusName: 'Проверка' },
                { fromStatusId: 4, toStatusId: 5, fromStatusName: 'Проверка', toStatusName: 'Закрыта' },
            ])),
            knownAssigneeNames: vi.fn().mockReturnValue(['Пётр Петров']),
            knownAssignableAssignees: vi.fn().mockReturnValue([{ id: 5, name: 'Пётр Петров' }]),
            resolveStatusId: vi.fn((name: string) => name === 'В работе' ? 3 : undefined),
            resolveAssigneeId: vi.fn((name: string) => name === 'Пётр Петров' ? 5 : undefined),
            changeTicketStatus: vi.fn().mockImplementation((_id: string, statusId: number) => of({
                ...openTicket,
                status: statusId === 2 ? 'Ожидает выполнения' : 'В работе',
                statusId,
            })),
            escalateTicket: vi.fn().mockReturnValue(of({
                ticketId: '42',
                initiator: 'Инженер ТП',
                createdAt: '2026-11-07T08:00:00Z',
                previousPriority: '2',
                newPriority: '3',
                recipients: ['7'],
            })),
            assignTicket: vi.fn().mockReturnValue(of({ ...openTicket, assignee: 'Пётр Петров', assigneeId: 5 })),
            getTicketComments: vi.fn().mockReturnValue(of([])),
            getTicketCommentsPage: vi.fn().mockReturnValue(of([])),
            getTicketHistory: vi.fn().mockReturnValue(of([])),
            getTicketHistoryPage: vi.fn().mockReturnValue(of([])),
            addTicketComment: vi.fn().mockReturnValue(of({
                id: 'm3',
                author: 'agent',
                message: 'Проверяю',
                createdAt: '2026-11-07T08:00:00Z',
                internal: true,
                attachments: [],
            } satisfies TicketComment)),
            getPortalTicketTypes: vi.fn().mockReturnValue(of([{ id: 1, name: 'Инцидент' }])),
            getFormTemplate: vi.fn().mockReturnValue(of({
                ticketTypeId: '1',
                ticketTypeName: 'Инцидент',
                fields: [
                    { id: 'subject', name: 'Тема', type: 'string', required: true, visibleToRequester: true, immutable: true },
                    { id: 'description', name: 'Описание', type: 'textarea', required: true, visibleToRequester: true, immutable: true },
                    { id: 'criticality', name: 'Критичность', type: 'dictionary', required: true, visibleToRequester: true, immutable: true, options: ['Высокий', 'Средний'] },
                    { id: 'location', name: 'Кабинет', type: 'string', required: false, visibleToRequester: true },
                ],
            } satisfies TicketFormDefinition)),
            getRequesters: vi.fn().mockReturnValue(of([
                { id: 7, username: 'anna.belova', fullName: 'Анна Белова', department: 'Бухгалтерия', email: 'anna@itsm.local' },
            ])),
            createPortalTicket: vi.fn().mockReturnValue(of({ ...openTicket, id: '44', title: 'Новая заявка' })),
        };

        await TestBed.configureTestingModule({
            imports: [TicketQueueComponent],
            providers: [
                { provide: HttpWorkspaceApiService, useValue: api },
                {
                    provide: WorkspaceService,
                    useValue: {
                        getAdminSettings: () => of({
                            assignmentMode: 'manual',
                            engineers: ['Пётр Петров'],
                            criticalities: ['Высокий', 'Средний'],
                            statuses: [
                                { name: 'Открыта', pausesSla: false, immutable: true },
                                { name: 'Ожидает выполнения', pausesSla: false, immutable: true },
                                { name: 'В работе', pausesSla: false, immutable: true },
                            ],
                            statusTransitions: {
                                'Открыта': ['В работе'],
                                'В работе': [],
                            },
                        }),
                        getAssignmentSetting: () => of({
                            mode: 'manual',
                            manualAssignerUserId: null,
                            manualAssignerName: null,
                            activeAgentsCount: 2,
                        }),
                        getRequesters: () => of([
                            { id: 7, username: 'anna.belova', fullName: 'Анна Белова', department: 'Бухгалтерия', email: 'anna@itsm.local' },
                        ]),
                    },
                },
                {
                    provide: AuthService,
                    useValue: {
                        canRead: () => true,
                        getLogin: () => 'agent',
                        getRole: () => 'agent',
                        getActiveRole: () => 'agent',
                        getUserId: () => 5,
                    },
                },
                {
                    provide: ActivatedRoute,
                    useValue: { queryParamMap: queryParams.asObservable() },
                },
                {
                    provide: DictionaryApiService,
                    useValue: { getValues: () => of([]) },
                },
            ],
        }).compileComponents();
    });

    function createFixture(): ComponentFixture<TicketQueueComponent> {
        const fixture = TestBed.createComponent(TicketQueueComponent);
        fixture.detectChanges();
        return fixture;
    }

    function createComponent(): TicketQueueComponent {
        return createFixture().componentInstance;
    }

    it('loads the engineer queue from GET /api/tickets through the HTTP service', () => {
        const component = createComponent();

        expect(api.getTickets).toHaveBeenCalled();
        expect(component.tickets.map(ticket => ticket.id)).toEqual(['42', '43']);
    });

    it('shows absolute reaction and resolution deadlines in the queue and ticket details', () => {
        const fixture = createFixture();
        const rowDeadlines = fixture.nativeElement.querySelectorAll('tbody tr:first-child .sla-deadline time');

        expect(Array.from(rowDeadlines, (time: HTMLTimeElement) => time.getAttribute('datetime'))).toEqual([
            '2030-10-31T12:00:00Z',
            '2030-11-01T10:00:00Z',
        ]);

        fixture.componentInstance.select(openTicket);
        fixture.detectChanges();
        const detailDeadlines = fixture.nativeElement.querySelectorAll('.ticket-detail .sla-deadline time');
        expect(Array.from(detailDeadlines, (time: HTMLTimeElement) => time.getAttribute('datetime'))).toEqual([
            '2030-10-31T12:00:00Z',
            '2030-11-01T10:00:00Z',
        ]);
    });

    it('updates the visible SLA countdown and marks it breached at the deadline', () => {
        vi.useFakeTimers();
        vi.setSystemTime(new Date('2030-10-31T11:57:00Z'));
        const fixture = createFixture();
        const ticket = { ...openTicket, reactionSlaDeadline: '2030-10-31T12:00:00Z' };
        const component = fixture.componentInstance;

        try {
            expect(component.slaDisplayValue(ticket, 'reaction')).toBe('3 мин');
            vi.advanceTimersByTime(60_000);
            expect(component.slaDisplayValue(ticket, 'reaction')).toBe('2 мин');
            vi.advanceTimersByTime(120_000);
            expect(component.slaDisplayValue(ticket, 'reaction')).toBe('Просрочено');
            expect(component.slaState(ticket, 'reaction')).toBe('breached');
            expect(component.slaState({
                ...ticket,
                isSlaPaused: true,
                reactionSlaBreachedAt: '2030-10-31T11:59:00Z',
            }, 'reaction')).toBe('breached');
        } finally {
            fixture.destroy();
            vi.useRealTimers();
        }
    });

    it('allows only the configured manager to reassign tickets in automatic mode', () => {
        vi.spyOn(TestBed.inject(WorkspaceService), 'getAssignmentSetting').mockReturnValue(of({
            mode: 'auto',
            manualAssignerUserId: 5,
            manualAssignerName: 'Manager',
            activeAgentsCount: 2,
        }));
        const auth = TestBed.inject(AuthService);
        vi.spyOn(auth, 'getActiveRole').mockReturnValue('manager');
        const getUserId = vi.spyOn(auth, 'getUserId').mockReturnValue(6);
        const fixture = createFixture();
        const component = fixture.componentInstance;

        component.select(openTicket);
        fixture.detectChanges();
        expect(component.canManageAssignment).toBe(false);
        expect(fixture.nativeElement.querySelector('.assignment')).toBeNull();
        fixture.destroy();

        getUserId.mockReturnValue(5);
        const authorizedFixture = createFixture();
        authorizedFixture.componentInstance.select(openTicket);
        authorizedFixture.detectChanges();
        expect(authorizedFixture.componentInstance.canManageAssignment).toBe(true);
        expect(authorizedFixture.nativeElement.querySelector('.assignment')).not.toBeNull();
    });

    it('filters the real queue by status and assignee', () => {
        const component = createComponent();

        component.onStatusSelectionChange(['in_progress']);
        expect(api.getTickets).toHaveBeenCalledWith(false, ['in_progress'], '');

        component.assigneeFilter = 'Пётр Петров';
        expect(component.filteredTickets.map(ticket => ticket.id)).toEqual(['43']);
    });

    it('offers only the next allowed status and advances to the following transition', () => {
        const component = createComponent();
        component.select(openTicket);

        expect(component.availableStatuses[0]).toEqual({ name: 'Ожидает выполнения', statusId: 2 });

        component.changeStatus(2);
        expect(api.changeTicketStatus).toHaveBeenCalledWith('42', 2);
        expect(component.availableStatuses[0]).toEqual({ name: 'В работе', statusId: 3 });

        component.changeStatus(3);
        expect(api.changeTicketStatus).toHaveBeenCalledWith('42', 3);
    });

    it('sends a manual escalation and reloads the ticket and its history from the API', () => {
        const fixture = createFixture();
        const component = fixture.componentInstance;
        const escalatedTicket: Ticket = {
            ...openTicket,
            priority: 'Критический',
            escalationState: 'Pending',
        };
        const escalationHistory = [{
            id: 'h7',
            event: 'Эскалация: критичность повышена',
            actor: 'Инженер ТП',
            createdAt: '2026-11-07T08:00:00Z',
        }];
        component.selected = openTicket;
        api.getTickets.mockClear();
        api.getTickets.mockReturnValueOnce(of([escalatedTicket, assignedTicket]));
        api.getTicketHistoryPage.mockReturnValue(of(escalationHistory));

        component.escalate();

        expect(api.escalateTicket).toHaveBeenCalledWith('42', 'Инженер ТП');
        expect(component.selected?.status).toBe(openTicket.status);
        expect(component.selected?.escalationState).toBe('Pending');
        expect(component.selected?.priority).toBe('Критический');
        expect(component.selected?.history).toEqual(escalationHistory);
        expect(component.notice).toBe('Заявка успешно эскалирована.');
        expect(component.isEscalating).toBe(false);
    });

    it('shows the backend detail when manual escalation is rejected', () => {
        const component = createComponent();
        component.selected = openTicket;
        api.escalateTicket.mockReturnValue(throwError(() => new HttpErrorResponse({
            status: 409,
            error: {
                title: 'Эскалация невозможна',
                detail: 'Заявка уже эскалирована и ожидает принятия.',
            },
        })));

        component.escalate();

        expect(component.error).toBe('Заявка уже эскалирована и ожидает принятия.');
        expect(component.isEscalating).toBe(false);
    });

    it('shows the OnManual policy rejection returned by the backend', () => {
        const component = createComponent();
        component.selected = openTicket;
        api.escalateTicket.mockReturnValue(throwError(() => new HttpErrorResponse({
            status: 403,
            error: {
                title: 'Ручная эскалация отключена',
                detail: 'Ручная эскалация отключена для этого типа заявки.',
            },
        })));

        component.escalate();

        expect(component.error).toBe('Ручная эскалация отключена для этого типа заявки.');
        expect(component.isEscalating).toBe(false);
    });

    it('shows distinct icons for manual, automatic, and accepted escalation history events', () => {
        const component = createComponent();
        expect(component.historyEventKind('Ручная эскалация запущена')).toBe('manual');
        expect(component.historyEventKind('Автоматическая эскалация по SLA: OnSlaBreach')).toBe('automatic');
        expect(component.historyEventKind('Эскалация принята в работу')).toBe('accepted');
        expect(component.historyEventIcon('Ручная эскалация запущена')).toBe('↗');
        expect(component.historyEventIcon('Автоматическая эскалация по SLA: OnSlaBreach')).toBe('⚙');
        expect(component.historyEventIcon('Эскалация принята в работу')).toBe('✓');
    });

    it('loads ticket form schemas from the backend API', () => {
        const component = createComponent();

        component.select({ ...openTicket, typeId: 1 });

        expect(api.getFormTemplate).toHaveBeenCalledWith('1');
    });

    it('resolves the assignee id from the real queue and assigns the ticket', () => {
        const component = createComponent();
        component.select(openTicket);
        component.assigneeDraft = 'Пётр Петров';

        component.assign();

        expect(api.resolveAssigneeId).toHaveBeenCalledWith('Пётр Петров');
        expect(api.assignTicket).toHaveBeenCalledWith('42', 5);
    });

    it('loads the selected ticket conversation and retains internal message flags for staff', () => {
        const messages: TicketComment[] = [
            { id: 'm1', author: 'agent', message: 'Внутренняя заметка', createdAt: '', internal: true, attachments: [] },
            { id: 'm2', author: 'Иван', message: 'Публичный ответ', createdAt: '', internal: false, attachments: [] },
        ];
        api.getTicketCommentsPage.mockReturnValue(of(messages));
        const component = createComponent();

        component.select(openTicket);

        expect(api.getTicketCommentsPage).toHaveBeenCalledWith('42', 0, 30);
        expect(component.visibleComments).toEqual(messages);
    });

    it('opens the full history and conversation in separate activity panels', () => {
        const fixture = TestBed.createComponent(TicketQueueComponent);
        const component = fixture.componentInstance;
        fixture.detectChanges();
        component.select(openTicket);
        fixture.detectChanges();

        fixture.nativeElement.querySelector('.history .activity-open').click();
        fixture.detectChanges();
        expect(component.activityPanel).toBe('history');
        expect(fixture.nativeElement.querySelector('#ticket-history-dialog-title')?.textContent.trim()).toBe('История заявки');

        fixture.nativeElement.querySelector('.comments .activity-open').click();
        fixture.detectChanges();
        expect(component.activityPanel).toBe('comments');
        expect(fixture.nativeElement.querySelector('#ticket-comments-dialog-title')?.textContent.trim()).toBe('Переписка');

        fixture.nativeElement.querySelector('[aria-label="Закрыть панель"]').click();
        fixture.detectChanges();
        expect(component.activityPanel).toBeNull();
        expect(fixture.nativeElement.querySelector('[role="dialog"]')).toBeNull();
    });

    it('filters internal comments when the active user is not staff', () => {
        const fixture = TestBed.createComponent(TicketQueueComponent);
        const component = fixture.componentInstance;
        component.canUseInternalComments = false;
        component.selected = {
            ...openTicket,
            comments: [
                { id: 'm1', author: 'agent', message: 'Внутренняя заметка', createdAt: '', internal: true, attachments: [] },
                { id: 'm2', author: 'Иван', message: 'Публичный ответ', createdAt: '', internal: false, attachments: [] },
            ],
        };

        expect(component.visibleComments.map(comment => comment.id)).toEqual(['m2']);
    });

    it('opens the creation form from the overview create query parameter', () => {
        const component = createComponent();
        queryParams.next(convertToParamMap({ create: 'true' }));

        expect(component.showCreateForm).toBe(true);
        expect(api.getTicketLookups).toHaveBeenCalled();
        expect(component.newTicketTypeId).toBe('1');
    });

    it('loads requester options for staff so a ticket can be created on behalf of a user', () => {
        const component = createComponent();
        component.openCreate();

        expect(api.getRequesters).toHaveBeenCalled();
        expect(component.requesters.map(requester => requester.id)).toEqual([7]);
    });

    it('filters requester choices by name as the search text changes', () => {
        const fixture = createFixture();
        const component = fixture.componentInstance;
        api.getRequesters.mockReturnValue(of([
            { id: 7, username: 'anna.belova', fullName: 'Анна Белова', department: 'Бухгалтерия', email: 'anna@itsm.local' },
            { id: 8, username: 'ivan.petrov', fullName: 'Иван Петров', department: 'ИТ', email: 'ivan@itsm.local' },
        ]));
        component.openCreate();
        component.setRequesterMode('other');
        fixture.detectChanges();

        const search = fixture.nativeElement.querySelector('[aria-label="Поиск заявителя по имени"]') as HTMLInputElement;
        expect(search.type).toBe('search');
        component.onRequesterQueryChange('иван');
        expect(component.requesterQuery).toBe('иван');
        expect(component.filteredRequesters.map(requester => requester.fullName)).toEqual(['Иван Петров']);
        fixture.detectChanges();

        let options = fixture.nativeElement.querySelectorAll('.requester-option') as NodeListOf<HTMLButtonElement>;
        expect(options.length).toBe(1);
        expect(options[0].textContent).toContain('Иван Петров');
        options[0].click();
        expect(component.newTicketRequesterId).toBe('8');

        component.onRequesterQueryChange('не найден');
        fixture.detectChanges();

        expect(component.newTicketRequesterId).toBe('');
        expect(component.filteredRequesters).toEqual([]);
        options = fixture.nativeElement.querySelectorAll('.requester-option');
        expect(options.length).toBe(0);
        expect(fixture.nativeElement.textContent).toContain('Сотрудники не найдены.');
        component.setRequesterMode('self');
        fixture.detectChanges();
        expect(fixture.nativeElement.querySelector('[name="requesterSearch"]')).toBeNull();
    });

    it('passes the selected requester when a staff member creates a ticket on behalf of a user', () => {
        const fixture = createFixture();
        const component = fixture.componentInstance;
        component.openCreate();
        fixture.detectChanges();
        component.createTicketForm!.controlFor(component.createTicketForm!.displayedFields[0]!).setValue('Не работает 1С');
        component.createTicketForm!.controlFor(component.createTicketForm!.displayedFields[1]!).setValue('Бухгалтер не может открыть базу');
        component.createTicketForm!.controlFor(component.createTicketForm!.displayedFields[2]!).setValue('Средний');
        component.setRequesterMode('other');
        component.selectRequester(7);

        component.createTicket();

        expect(api.createPortalTicket).toHaveBeenCalledWith(expect.objectContaining({
            typeId: 1,
            requesterId: 7,
        }));
    });

    it('creates a ticket from the queue form and adds it to the queue', () => {
        const fixture = createFixture();
        const component = fixture.componentInstance;
        component.openCreate();
        fixture.detectChanges();
        component.createTicketForm!.controlFor(component.createTicketForm!.displayedFields[0]!).setValue('Новая заявка');
        component.createTicketForm!.controlFor(component.createTicketForm!.displayedFields[1]!).setValue('Подробное описание');
        component.createTicketForm!.controlFor(component.createTicketForm!.displayedFields[2]!).setValue('Средний');
        component.createTicketForm!.controlFor(component.createTicketForm!.displayedFields[3]!).setValue('Кабинет 12');

        component.createTicket();

        expect(api.createPortalTicket).toHaveBeenCalledWith({
            title: 'Новая заявка',
            description: 'Подробное описание',
            requester: 'agent',
            type: 'Инцидент',
            typeId: 1,
            priority: 'Средний',
            fields: { location: 'Кабинет 12' },
        });
        expect(component.tickets[0].id).toBe('44');
        expect(component.showCreateForm).toBe(false);
    });
});
