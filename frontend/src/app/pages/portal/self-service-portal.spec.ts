import { TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { AuthService } from '../../core/auth/auth.service';
import { HttpWorkspaceApiService } from '../../core/workspace/http-workspace-api.service';
import { WorkspaceService } from '../../core/workspace/workspace.service';
import { Ticket } from '../../core/workspace/workspace.models';
import { SelfServicePortalComponent } from './self-service-portal';

describe('SelfServicePortalComponent escalation', () => {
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
        const escalatedTicket: Ticket = { ...ticket, priority: 'Высокий', status: 'Эскалирована' };
        const api = {
            getPortalTickets: vi.fn()
                .mockReturnValueOnce(of([ticket]))
                .mockReturnValueOnce(of([escalatedTicket])),
            getPortalTicketTypes: vi.fn().mockReturnValue(of([])),
            getTicketComments: vi.fn().mockReturnValue(of([])),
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
        expect(component.active?.status).toBe('Эскалирована');
        expect(component.notice).toBe('Эскалация успешно запущена.');
    });
});
