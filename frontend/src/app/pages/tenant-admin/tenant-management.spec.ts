import { TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { WorkspaceService } from '../../core/workspace/workspace.service';
import { TenantRecord, UpdateTenantRequest } from '../../core/workspace/workspace.models';
import { TenantManagementComponent } from './tenant-management';

describe('TenantManagementComponent quota editing', () => {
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
        firstAdmin: null,
        usersPercentage: 20,
        assetsPercentage: 15,
        ticketsPercentage: 13,
    };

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
