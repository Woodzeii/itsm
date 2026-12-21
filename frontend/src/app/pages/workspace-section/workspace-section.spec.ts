import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { AuthService } from '../../core/auth/auth.service';
import { Escalation } from '../../core/workspace/workspace.models';
import { WorkspaceService } from '../../core/workspace/workspace.service';
import { WorkspaceSectionComponent } from './workspace-section';

describe('WorkspaceSectionComponent escalations', () => {
    const escalation: Escalation = {
        escalationId: 7,
        ticketId: 42,
        ticketNumber: 'INC-042',
        title: 'Не работает VPN',
        ticketTypeId: 1,
        ticketTypeName: 'Инцидент',
        statusId: 3,
        statusName: 'В работе',
        managerUserId: 8,
        reason: 'OnManual',
        isMaximumCriticality: true,
        criticalityLevelId: 3,
        criticalityName: 'Критический',
        escalationLevel: 1,
        assigneeId: null,
        assigneeName: null,
        initiatorUserId: null,
        initiatorName: 'Автоматически (SLA)',
        escalatedAt: '2026-12-01T10:00:00Z',
        acceptedByUserId: null,
        acceptedAt: null,
    };

    let fixture: ComponentFixture<WorkspaceSectionComponent>;
    let workspace: {
        getEscalationAssignees: ReturnType<typeof vi.fn>;
        getAdminSettings: ReturnType<typeof vi.fn>;
        getEscalations: ReturnType<typeof vi.fn>;
        rejectEscalation: ReturnType<typeof vi.fn>;
        acceptEscalation: ReturnType<typeof vi.fn>;
    };
    let auth: {
        isAdmin: ReturnType<typeof vi.fn>;
        getUserId: ReturnType<typeof vi.fn>;
        getRole: ReturnType<typeof vi.fn>;
    };

    beforeEach(async () => {
        workspace = {
            getEscalationAssignees: vi.fn().mockReturnValue(of([])),
            getAdminSettings: vi.fn().mockReturnValue(of({})),
            getEscalations: vi.fn().mockReturnValue(of([escalation])),
            rejectEscalation: vi.fn().mockReturnValue(of(undefined)),
            acceptEscalation: vi.fn().mockReturnValue(of(undefined)),
        };
        auth = {
            isAdmin: vi.fn().mockReturnValue(false),
            getUserId: vi.fn().mockReturnValue(8),
            getRole: vi.fn().mockReturnValue('agent'),
        };

        await TestBed.configureTestingModule({
            imports: [WorkspaceSectionComponent],
            providers: [
                provideRouter([]),
                { provide: WorkspaceService, useValue: workspace },
                { provide: AuthService, useValue: auth },
            ],
        }).compileComponents();

        fixture = TestBed.createComponent(WorkspaceSectionComponent);
        fixture.detectChanges();
    });

    it('loads the API queue and filters its entries by query and criticality', () => {
        const component = fixture.componentInstance;

        expect(workspace.getEscalations).toHaveBeenCalledOnce();
        expect(component.escalations).toEqual([escalation]);

        component.query = 'vpn';
        expect(component.filteredEscalations).toEqual([escalation]);

        component.selectedPriority = 'Средний';
        expect(component.filteredEscalations).toEqual([]);
    });

    it('refreshes the queue periodically without a page interaction', () => {
        fixture.destroy();
        workspace.getEscalations.mockClear();
        workspace.getEscalations
            .mockReturnValueOnce(of([escalation]))
            .mockReturnValueOnce(of([
                escalation,
                {
                    ...escalation,
                    escalationId: 8,
                    ticketId: 43,
                    ticketNumber: 'INC-043',
                    title: 'Восстановить VPN',
                },
            ]));

        const setIntervalSpy = vi.spyOn(globalThis, 'setInterval');
        fixture = TestBed.createComponent(WorkspaceSectionComponent);
        fixture.detectChanges();

        const pollCallback = setIntervalSpy.mock.calls.find(([, delay]) => delay === 10_000)?.[0];
        expect(typeof pollCallback).toBe('function');
        if (typeof pollCallback === 'function') pollCallback();
        fixture.detectChanges();

        expect(workspace.getEscalations).toHaveBeenCalledTimes(2);
        expect(fixture.componentInstance.escalations.map(item => item.ticketNumber))
            .toEqual(['INC-042', 'INC-043']);
        setIntervalSpy.mockRestore();
    });

    it('accepts the escalation, refreshes the queue, and displays success feedback', () => {
        workspace.getEscalations.mockClear();
        auth.getRole.mockReturnValue('manager');
        workspace.acceptEscalation.mockClear();
        workspace.getEscalations
            .mockReturnValueOnce(of([escalation]))
            .mockReturnValueOnce(of([]));
        fixture.destroy();
        fixture = TestBed.createComponent(WorkspaceSectionComponent);
        fixture.detectChanges();

        const acceptButton: HTMLButtonElement = fixture.nativeElement.querySelector('.accept-button');
        acceptButton.click();
        fixture.detectChanges();

        expect(workspace.acceptEscalation).toHaveBeenCalledWith('INC-042', 7, undefined);
        expect(workspace.getEscalations).toHaveBeenCalledTimes(2);
        expect(fixture.componentInstance.escalations).toEqual([]);
        expect(fixture.nativeElement.textContent).toContain('Заявка INC-042 принята под контроль.');
    });

    it.each(['manager', 'admin', 'tenant_owner'])('requires a reason before %s can reject the selected escalation', role => {
        expect(fixture.nativeElement.querySelector('.reject-button')).toBeNull();
        fixture.destroy();
        auth.getRole.mockReturnValue(role);
        auth.isAdmin.mockReturnValue(role === 'admin' || role === 'tenant_owner');
        fixture = TestBed.createComponent(WorkspaceSectionComponent);
        fixture.detectChanges();
        fixture.nativeElement.querySelector('.reject-button').click();
        fixture.detectChanges();
        const submit = fixture.nativeElement.querySelector('button[type="submit"]');
        expect(submit.disabled).toBe(true);
        const reason = fixture.nativeElement.querySelector('textarea');
        reason.value = '  Ошибочная эскалация  ';
        reason.dispatchEvent(new Event('input'));
        fixture.detectChanges();
        submit.click();
        fixture.detectChanges();
        expect(workspace.rejectEscalation).toHaveBeenCalledWith('INC-042', 7, 'Ошибочная эскалация');
        expect(fixture.nativeElement.textContent).toContain('отклонена');
    });

    it('limits administrators to maximum criticality and forbids automatic rejection', () => {
        auth.isAdmin.mockReturnValue(true);
        const component = fixture.componentInstance;
        expect(component.canDecide({ ...escalation, isMaximumCriticality: false })).toBe(false);
        component.escalations = [{ ...escalation, reason: 'OnSlaBreach:resolution' }];
        fixture.detectChanges();
        expect(fixture.nativeElement.querySelector('.accept-button')).not.toBeNull();
        expect(fixture.nativeElement.querySelector('.reject-button')).toBeNull();
        auth.isAdmin.mockReturnValue(false);
        auth.getRole.mockReturnValue('manager');
        expect(component.canDecide({ ...escalation, managerUserId: 9 })).toBe(false);
    });

    it('does not show the accept action to users without escalation-queue access', () => {
        fixture.destroy();
        auth.getRole.mockReturnValue('portal_user');
        fixture = TestBed.createComponent(WorkspaceSectionComponent);
        fixture.detectChanges();

        expect(fixture.nativeElement.querySelector('.accept-button')).toBeNull();
    });
});
