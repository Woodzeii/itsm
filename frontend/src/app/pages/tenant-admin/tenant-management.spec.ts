import { TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { WorkspaceService } from '../../core/workspace/workspace.service';
import { TenantRecord, UpdateTenantRequest } from '../../core/workspace/workspace.models';
import { TenantManagementComponent } from './tenant-management';

describe('TenantManagementComponent', () => {
    const tenant: TenantRecord = {
        id: 2,
        code: 'demo',
        name: 'Demo',
        isActive: true,
        createdAt: '2026-02-01T14:30:00Z',
        maxUsers: 10,
        maxAssets: 20,
        maxTickets: 30,
        isBlocked: false,
        currentUserCount: 2,
        currentAssetCount: 3,
        currentTicketCount: 4,
        inactiveUserCount: 1,
        blockedUserCount: 1,
        lockedActiveUserCount: 1,
        activeUsersWithMfa: 1,
        mfaCoveragePercentage: 50,
        openTicketCount: 2,
        closedTicketCount: 2,
        overdueSlaTicketCount: 1,
        ticketsCreatedLast7Days: 3,
        ticketsCreatedLast30Days: 4,
        lastActivityAt: '2026-02-02T14:30:00Z',
        ticketStatusCounts: [{ code: 'new', name: 'Открыта', count: 2 }],
        firstAdmin: {
            userId: 7,
            login: 'demo.owner',
            fullName: 'Demo Owner',
            email: 'owner@example.test',
            role: 'tenant_owner',
            isActive: true,
            isBlocked: false,
            isMfaEnabled: false,
        },
        usersPercentage: 20,
        assetsPercentage: 15,
        ticketsPercentage: 13,
    };

    it('shows aggregate ticket, account security, and activity metrics in tenant details', async () => {
        const workspace = {
            getTenants: vi.fn().mockReturnValue(of([tenant])),
        };
        await TestBed.configureTestingModule({
            imports: [TenantManagementComponent],
        }).overrideComponent(TenantManagementComponent, {
            set: { providers: [{ provide: WorkspaceService, useValue: workspace }] },
        }).compileComponents();

        const fixture = TestBed.createComponent(TenantManagementComponent);
        fixture.detectChanges();
        fixture.componentInstance.selectedTenant = tenant;
        fixture.detectChanges();

        const text = fixture.nativeElement.textContent as string;
        expect(text).toContain('Просрочено SLA');
        expect(text).toContain('Неактивные учётные записи');
        expect(text).toContain('MFA настроена у активных');
        expect(text).toContain('Новых заявок за 7 дней');
        expect(text).toContain('Новых заявок за 30 дней');
        expect(text).toContain('Последняя активность');
        expect(text).toContain('Открыта: 2');
        expect(text).toContain('Первый администратор / владелец');
        expect(text).toContain('Скопировать email');
        expect(text).toContain('Сбросить пароль');
    });

    it('opens tenant creation in a modal instead of keeping the form on the page', async () => {
        const workspace = {
            getTenants: vi.fn().mockReturnValue(of([tenant])),
        };
        await TestBed.configureTestingModule({
            imports: [TenantManagementComponent],
        }).overrideComponent(TenantManagementComponent, {
            set: { providers: [{ provide: WorkspaceService, useValue: workspace }] },
        }).compileComponents();

        const fixture = TestBed.createComponent(TenantManagementComponent);
        fixture.detectChanges();

        expect(fixture.nativeElement.textContent).not.toContain('Создать тенант и владельца');
        (fixture.nativeElement.querySelector('.create-trigger') as HTMLButtonElement).click();
        fixture.detectChanges();

        expect(fixture.nativeElement.textContent).toContain('Создать тенант и владельца');
        expect(fixture.nativeElement.querySelector('[role="dialog"]')).not.toBeNull();
    });

    it('saves only the three supported quotas and refreshes the tenant row', async () => {
        const workspace = {
            getTenants: vi.fn().mockReturnValue(of([tenant])),
            updateTenant: vi.fn((_id: number, request: UpdateTenantRequest) =>
                of({ ...tenant, ...request, maxUsers: request.maxUsers ?? tenant.maxUsers })),
        };

        await TestBed.configureTestingModule({
            imports: [TenantManagementComponent],
        }).overrideComponent(TenantManagementComponent, {
            set: { providers: [{ provide: WorkspaceService, useValue: workspace }] },
        }).compileComponents();

        const fixture = TestBed.createComponent(TenantManagementComponent);
        fixture.detectChanges();
        const component = fixture.componentInstance;

        expect(fixture.nativeElement.textContent).toContain('Изменить лимиты');
        component.editLimits(tenant);
        component.editMaxUsers = 12;
        component.saveLimits();

        expect(workspace.updateTenant).toHaveBeenCalledWith(tenant.id, {
            maxUsers: 12,
            maxAssets: tenant.maxAssets,
            maxTickets: tenant.maxTickets,
        });
        expect(component.tenants[0].maxUsers).toBe(12);
        expect(component.editingTenant).toBeNull();
    });
});
