import { TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { AuthService } from '../../core/auth/auth.service';
import { HttpWorkspaceApiService } from '../../core/workspace/http-workspace-api.service';
import { WorkspaceService } from '../../core/workspace/workspace.service';
import { Ticket } from '../../core/workspace/workspace.models';
import { SelfServicePortalComponent } from './self-service-portal';

describe('SelfServicePortalComponent escalation', () => {
    it('shows the public ticket number and a readable date, and restores the list heading on return', async () => {
        const ticket: Ticket = {
            id: '1', ticketNumber: 'ACV-840-13735', title: 'Не работает VPN',
            requester: 'Иван Иванов', team: '', priority: 'Средний', status: 'Открыта',
            createdAt: '2026-12-22T00:30:24Z', slaRemaining: '', type: 'Инцидент',
        };
        const api = {
            getPortalTickets: () => of([ticket]),
            getPortalTicketTypes: () => of([]),
            getPortalSlaVisibility: () => of({ showReactionTime: false, showResolutionTime: false }),
            getTicketComments: () => of([]),
        };
        await TestBed.configureTestingModule({
            imports: [SelfServicePortalComponent],
            providers: [
                { provide: HttpWorkspaceApiService, useValue: api },
                { provide: WorkspaceService, useValue: {} },
                { provide: AuthService, useValue: { getLogin: () => 'ivan' } },
            ],
        }).compileComponents();
        const fixture = TestBed.createComponent(SelfServicePortalComponent);
        fixture.detectChanges();
        const component = fixture.componentInstance;
        const heading = () => fixture.nativeElement.querySelector('h1').textContent.trim();
        expect(heading()).toBe('Мои заявки');
        expect(fixture.nativeElement.textContent).toContain('ACV-840-13735');
        expect(fixture.nativeElement.textContent).not.toContain('2026-12-22T');
        expect(component.formatPortalDate(ticket.createdAt)).toMatch(/\d{2}\.\d{2}\.2026,?\s+\d{2}:\d{2}/);
        component.openTicket(ticket);
        fixture.detectChanges();
        expect(heading()).toBe('Заявка ACV-840-13735');
        component.backToList();
        fixture.detectChanges();
        expect(heading()).toBe('Мои заявки');
        expect(component.ticketLabel({ ...ticket, ticketNumber: undefined })).toBe('Без номера');
    });

    it('sends the author escalation request and refreshes the ticket without loading admin-only rules', async () => {
        const ticket: Ticket = {
            id: '42',
            ticketNumber: 'INC-042',
            title: 'Не работает VPN',
            requester: 'Иван Иванов',
            team: 'Поддержка',
            priority: 'Средний',
            status: 'Открыта',
            createdAt: '2026-12-01T10:00:00Z',
            slaRemaining: '2 ч',
            type: 'Инцидент',
        };
        const escalatedTicket: Ticket = { ...ticket, priority: 'Высокий', escalationState: 'Pending' };
        const api = {
            getPortalTickets: vi.fn()
                .mockReturnValueOnce(of([ticket]))
                .mockReturnValueOnce(of([escalatedTicket])),
            getPortalTicketTypes: vi.fn().mockReturnValue(of([])),
            getTicketComments: vi.fn().mockReturnValue(of([])),
            getPortalSlaVisibility: vi.fn().mockReturnValue(of({
                showReactionTime: true,
                showResolutionTime: false,
            })),
        };
        const workspace = {
            getAdminSettings: vi.fn().mockReturnValue(of({ criticalities: [], portalSlaFields: [] })),
            escalateTicket: vi.fn().mockReturnValue(of({
                ticketId: '42',
                initiator: 'Автор заявки',
                createdAt: '2026-12-01T10:01:00Z',
                previousPriority: 'Средний',
                newPriority: 'Высокий',
                recipients: [],
            })),
        };

        await TestBed.configureTestingModule({
            imports: [SelfServicePortalComponent],
            providers: [
                { provide: HttpWorkspaceApiService, useValue: api },
                { provide: WorkspaceService, useValue: workspace },
                { provide: AuthService, useValue: { getLogin: () => 'ivan' } },
            ],
        }).compileComponents();

        const fixture = TestBed.createComponent(SelfServicePortalComponent);
        fixture.detectChanges();
        const component = fixture.componentInstance;
        component.openTicket(ticket);
        fixture.detectChanges();
        expect(fixture.nativeElement.textContent).toContain('Повысить критичность и эскалировать');

        component.escalate();

        expect(workspace.escalateTicket).toHaveBeenCalledWith('INC-042', 'Автор заявки');
        expect(api.getPortalTickets).toHaveBeenCalledTimes(2);
        expect(component.active?.status).toBe(ticket.status);
        expect(component.active?.escalationState).toBe('Pending');
        expect(component.notice).toBe('Эскалация успешно запущена.');
        expect(api.getPortalSlaVisibility).toHaveBeenCalledOnce();
        expect(workspace.getAdminSettings).not.toHaveBeenCalled();
    });

    it('sends accept and rework actions to the backend without requesting admin settings', async () => {
        const ticket: Ticket = {
            id: '42',
            ticketNumber: 'INC-042',
            title: 'Не работает VPN',
            requester: 'Иван Иванов',
            team: 'Поддержка',
            priority: 'Средний',
            status: 'Проверка',
            createdAt: '2026-12-01T10:00:00Z',
            slaRemaining: '2 ч',
            type: 'Инцидент',
        };
        const closedTicket = { ...ticket, status: 'Закрыта' };
        const pendingTicket = { ...ticket, status: 'Ожидает выполнения' };
        const api = {
            getPortalTickets: vi.fn().mockReturnValue(of([ticket])),
            getPortalTicketTypes: vi.fn().mockReturnValue(of([])),
            getPortalSlaVisibility: vi.fn().mockReturnValue(of({
                showReactionTime: true,
                showResolutionTime: true,
            })),
        };
        const workspace = {
            getAdminSettings: vi.fn(),
            reviewPortalTicket: vi.fn()
                .mockReturnValueOnce(of(closedTicket))
                .mockReturnValueOnce(of(pendingTicket)),
        };

        await TestBed.configureTestingModule({
            imports: [SelfServicePortalComponent],
            providers: [
                { provide: HttpWorkspaceApiService, useValue: api },
                { provide: WorkspaceService, useValue: workspace },
                { provide: AuthService, useValue: { getLogin: () => 'ivan' } },
            ],
        }).compileComponents();

        const fixture = TestBed.createComponent(SelfServicePortalComponent);
        fixture.detectChanges();
        const component = fixture.componentInstance;
        component.active = ticket;
        component.reply = 'Please correct the issue.';

        component.review(true);
        expect(workspace.reviewPortalTicket).toHaveBeenNthCalledWith(1, 'INC-042', true, undefined);
        expect(component.active?.status).toBe('Закрыта');

        component.active = ticket;
        component.review(false);
        expect(workspace.reviewPortalTicket).toHaveBeenNthCalledWith(2, 'INC-042', false, 'Please correct the issue.');
        expect(component.active?.status).toBe('Ожидает выполнения');
        expect(component.reply).toBe('');
        expect(workspace.getAdminSettings).not.toHaveBeenCalled();
    });
});
