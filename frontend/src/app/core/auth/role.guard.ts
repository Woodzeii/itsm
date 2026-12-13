import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from './auth.service';
import { WorkspaceService } from '../workspace/workspace.service';
import { map } from 'rxjs';

/// Не пускает в рабочие разделы, пока мультиролевой пользователь не выбрал активную роль.
export const roleSelectionRequiredGuard: CanActivateFn = () => {
    const auth = inject(AuthService);
    const router = inject(Router);
    if (!auth.isAuthenticated()) return router.parseUrl('/login');
    if (auth.mustChangePassword()) return router.parseUrl('/change-password');
    return auth.needsRoleSelection() ? router.parseUrl('/select-role') : true;
};

export const passwordChangeGuard: CanActivateFn = () => {
    const auth = inject(AuthService);
    const router = inject(Router);
    if (!auth.isAuthenticated()) return router.parseUrl('/login');
    return auth.mustChangePassword()
        ? true
        : router.parseUrl(auth.homeUrlForRole(auth.getActiveRole() ?? auth.getRole()));
};

/// Защита промежуточного экрана: доступен пока роль не выбрана
/// или когда пользователь осознанно меняет активную роль (`?switch=1`).
export const selectRoleGuard: CanActivateFn = (route) => {
    const auth = inject(AuthService);
    const router = inject(Router);
    if (!auth.isAuthenticated()) return router.parseUrl('/login');
    if (auth.mustChangePassword()) return router.parseUrl('/change-password');

    const isSwitching = route.queryParamMap.get('switch') === '1';
    if (isSwitching) {
        // Менять активную роль могут только пользователи с несколькими ролями.
        return auth.hasMultipleRoles()
            ? true
            : router.parseUrl(auth.homeUrlForRole(auth.getActiveRole() ?? auth.getRole()));
    }

    if (auth.needsRoleSelection()) return true;

    return router.parseUrl(auth.homeUrlForRole(auth.getActiveRole() ?? auth.getRole()));
};

export const internalAccessGuard: CanActivateFn = () => {
    const auth = inject(AuthService);
    const router = inject(Router);
    if (!auth.isAuthenticated()) return router.parseUrl('/login');
    if (auth.isTenantAdmin()) return router.parseUrl('/admin/tenants');
    return auth.canRead() ? true : router.parseUrl('/portal');
};

export const portalAccessGuard: CanActivateFn = () => {
    const auth = inject(AuthService);
    const router = inject(Router);
    if (!auth.isAuthenticated()) return router.parseUrl('/login');
    if (auth.isTenantAdmin()) return router.parseUrl('/admin/tenants');
    return auth.isPortalUser() ? true : router.parseUrl(auth.isAdmin() || auth.canRead() ? '/dashboard' : '/login');
};

export const adminAccessGuard: CanActivateFn = () => {
    const auth = inject(AuthService);
    const router = inject(Router);
    if (!auth.isAuthenticated()) return router.parseUrl('/login');
    if (auth.isTenantAdmin()) return router.parseUrl('/admin/tenants');
    const role = auth.getRole();
    return auth.isAdmin() || role === 'agent'
        ? true
        : router.parseUrl(auth.canRead() ? '/dashboard' : '/portal');
};

export const adminOnlyAccessGuard: CanActivateFn = () => {
    const auth = inject(AuthService);
    const router = inject(Router);
    if (!auth.isAuthenticated()) return router.parseUrl('/login');
    if (auth.isTenantAdmin()) return router.parseUrl('/admin/tenants');
    return auth.isAdmin() ? true : router.parseUrl(auth.canRead() ? '/dashboard' : '/portal');
};

export const reportAccessGuard: CanActivateFn = () => {
    const auth = inject(AuthService);
    const router = inject(Router);
    if (!auth.isAuthenticated()) return router.parseUrl('/login');
    if (auth.isTenantAdmin()) return router.parseUrl('/admin/tenants');
    const role = auth.getRole();
    return inject(WorkspaceService).getAdminSettings().pipe(map(settings => (
        settings.reportAccessRoles?.includes(role)
        || (role === 'tenant_owner' && settings.reportAccessRoles?.includes('admin'))
    ) ? true : router.parseUrl('/dashboard')));
};

export const tenantAdminAccessGuard: CanActivateFn = () => {
    const auth = inject(AuthService);
    const router = inject(Router);
    if (!auth.isAuthenticated()) return router.parseUrl('/login');
    if (auth.mustChangePassword()) return router.parseUrl('/change-password');
    if (auth.isOnPremiseDeployment()) return router.parseUrl('/dashboard');
    if (!auth.isTenantAdmin()) return router.parseUrl(auth.canRead() ? '/dashboard' : '/portal');
    return true;
};