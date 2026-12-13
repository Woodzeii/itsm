import { CommonModule } from '@angular/common';
import { ChangeDetectorRef, Component, OnInit, inject } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { WorkspaceService } from '../../core/workspace/workspace.service';
import { WorkspaceApi } from '../../core/workspace/workspace-api';
import { HttpWorkspaceApiService } from '../../core/workspace/http-workspace-api.service';
import { TenantRecord } from '../../core/workspace/workspace.models';

@Component({
    selector: 'app-tenant-management',
    standalone: true,
    imports: [CommonModule, FormsModule],
    providers: [
        WorkspaceService,
        { provide: WorkspaceApi, useClass: HttpWorkspaceApiService },
    ],
    template: `
    <section class="page">
      <header>
        <p class="eyebrow">SaaS · Управление организациями</p>
        <h1>Тенанты</h1>
        <p class="intro">Управление учетными записями организаций, лимитами и блокировками.</p>
      </header>
      @if (error) { <p class="message error">{{ error }}</p> }
      @if (notice) { <p class="message success">{{ notice }}</p> }
      @if (detailLoading) { <p class="message">Загрузка карточки тенанта…</p> }
      @if (selectedTenant) {
        <section class="detail">
          <header><div><h2>{{ selectedTenant.name }}</h2><p>Карточка тенанта #{{ selectedTenant.id }}</p></div><button class="quiet" type="button" (click)="selectedTenant = null">Закрыть</button></header>
          <div class="detail-grid">
            <p><strong>Статус</strong>{{ selectedTenant.isBlocked ? 'Заблокирован' : (selectedTenant.isActive ? 'Активен' : 'Неактивен') }}</p>
            <p><strong>Причина блокировки</strong>{{ selectedTenant.blockReason || '—' }}</p>
            <p><strong>Создан</strong>{{ selectedTenant.createdAt | date:'dd.MM.yyyy, HH:mm' }}</p>
            <p><strong>Первый администратор / владелец</strong>{{ selectedTenant.firstAdmin?.fullName || '—' }}<small>{{ selectedTenant.firstAdmin?.login }} · {{ selectedTenant.firstAdmin?.email }}</small><small>Учётная запись: {{ selectedTenant.firstAdmin?.isBlocked ? 'заблокирована' : (selectedTenant.firstAdmin?.isActive ? 'активна' : 'неактивна') }}</small><small>MFA: {{ selectedTenant.firstAdmin?.isMfaEnabled ? 'включена' : 'не настроена' }}</small></p>
            <p><strong>Пользователи</strong>{{ selectedTenant.currentUserCount }} / {{ selectedTenant.maxUsers }}</p>
            <p><strong>Активы</strong>{{ selectedTenant.currentAssetCount }} / {{ selectedTenant.maxAssets }}</p>
            <p><strong>Заявки</strong>{{ selectedTenant.currentTicketCount }} / {{ selectedTenant.maxTickets }}</p>
          </div>
          <section class="detail-metrics">
            <h3>Заявки и SLA</h3>
            <div class="detail-grid">
              <p><strong>Открытые</strong>{{ selectedTenant.openTicketCount }}</p>
              <p><strong>Закрытые</strong>{{ selectedTenant.closedTicketCount }}</p>
              <p><strong>Просроченные SLA</strong>{{ selectedTenant.overdueSlaTicketCount }}</p>
            </div>
            <p class="status-breakdown"><strong>По статусам</strong>
              @for (status of selectedTenant.ticketStatusCounts; track status.code) {
                <span>{{ status.name }}: {{ status.count }}</span>
              } @empty {
                <span>Нет заявок</span>
              }
            </p>
          </section>
          <section class="detail-metrics">
            <h3>Пользователи и безопасность</h3>
            <div class="detail-grid">
              <p><strong>Неактивные учётные записи</strong>{{ selectedTenant.inactiveUserCount }}</p>
              <p><strong>Со статусом «Заблокирован»</strong>{{ selectedTenant.blockedUserCount }}</p>
              <p><strong>Активные учётные записи заблокированы</strong>{{ selectedTenant.lockedActiveUserCount }}</p>
              <p><strong>MFA у активных пользователей</strong>{{ selectedTenant.activeUsersWithMfa }} / {{ selectedTenant.currentUserCount }} ({{ selectedTenant.mfaCoveragePercentage | number:'1.0-1' }}%)</p>
            </div>
          </section>
          <section class="detail-metrics">
            <h3>Активность</h3>
            <div class="detail-grid">
              <p><strong>Новые заявки за 7 дней</strong>{{ selectedTenant.ticketsCreatedLast7Days }}</p>
              <p><strong>Новые заявки за 30 дней</strong>{{ selectedTenant.ticketsCreatedLast30Days }}</p>
              <p><strong>Последняя активность</strong>{{ selectedTenant.lastActivityAt ? (selectedTenant.lastActivityAt | date:'dd.MM.yyyy, HH:mm') : '—' }}</p>
            </div>
          </section>
          @if (selectedTenant.firstAdmin) {
            <div class="owner-actions">
              <button class="quiet" type="button" (click)="resetOwnerPassword(selectedTenant)" [disabled]="saving">Сбросить пароль</button>
              <button class="quiet" type="button" (click)="resetOwnerMfa(selectedTenant)" [disabled]="saving">Сбросить MFA</button>
            </div>
          }
        </section>
      }
      @if (temporaryPassword) {
        <div class="modal-backdrop">
          <section class="password-modal" role="dialog" aria-modal="true" aria-labelledby="temporary-password-title">
            <h2 id="temporary-password-title">Временный пароль владельца</h2>
            <p>Пароль отображается только сейчас. Сохраните его и передайте владельцу безопасным способом.</p>
            <code>{{ temporaryPassword }}</code>
            <div class="actions">
              <button class="primary" type="button" (click)="copyTemporaryPassword()">Скопировать</button>
              <button class="quiet" type="button" (click)="closeTemporaryPassword()">Закрыть</button>
            </div>
          </section>
        </div>
      }
      <form class="create" (ngSubmit)="create()">
        <h2>Создать тенант и владельца</h2>
        <label>Название организации<input name="name" [(ngModel)]="name" required maxlength="255" /></label>
        <label>Логин владельца<input name="adminLogin" [(ngModel)]="adminLogin" required minlength="3" maxlength="64" /></label>
        <label>Email владельца<input name="adminEmail" [(ngModel)]="adminEmail" type="email" required maxlength="255" /></label>
        <label>ФИО владельца<input name="adminFullName" [(ngModel)]="adminFullName" required maxlength="255" /></label>
        <label>Начальный пароль<input name="adminPassword" [(ngModel)]="adminPassword" type="password" required minlength="8" autocomplete="new-password" /></label>
        <button class="primary" type="submit" [disabled]="saving || !name.trim() || !adminLogin.trim() || !adminEmail.trim() || !adminFullName.trim() || adminPassword.length < 8">
          {{ saving ? 'Сохранение…' : 'Создать тенант' }}
        </button>
      </form>

      @if (editingTenant) {
        <form class="edit" (ngSubmit)="saveLimits()">
          <h2>Изменение лимитов: {{ editingTenant.name }}</h2>
          <label>Лимит пользователей<input name="editMaxUsers" [(ngModel)]="editMaxUsers" type="number" min="1" step="1" required /></label>
          <label>Лимит активов<input name="editMaxAssets" [(ngModel)]="editMaxAssets" type="number" min="1" step="1" required /></label>
          <label>Лимит заявок<input name="editMaxTickets" [(ngModel)]="editMaxTickets" type="number" min="1" step="1" required /></label>
          <div class="actions">
            <button class="primary" type="submit" [disabled]="saving || !editLimitsValid">{{ saving ? 'Сохранение…' : 'Сохранить лимиты' }}</button>
            <button class="quiet" type="button" (click)="cancelEdit()" [disabled]="saving">Отмена</button>
          </div>
        </form>
      }

      <section class="panel">
        <header><div><h2>Организации</h2><p>{{ tenants.length }} тенантов</p></div></header>
        <div class="table-scroll"><table>
          <thead><tr><th>Организация</th><th>Статус</th><th>Первый администратор / владелец</th><th>Активные пользователи</th><th>Активы</th><th>Управление</th></tr></thead>
          <tbody>
            @for (tenant of tenants; track tenant.id) {
              <tr>
                <td><strong>{{ tenant.name }}</strong><small>#{{ tenant.id }}</small></td>
                <td><span class="status" [class.blocked]="tenant.isBlocked || !tenant.isActive">{{ tenant.isBlocked ? 'Заблокирован' : (tenant.isActive ? 'Активен' : 'Неактивен') }}</span></td>
                <td>{{ tenant.firstAdmin?.fullName || '—' }}<small>{{ tenant.firstAdmin?.login }} · {{ tenant.firstAdmin?.email }}</small></td>
                <td><div class="usage">{{ tenant.currentUserCount }} / {{ tenant.maxUsers }}<div class="bar"><div class="fill" [style.width.%]="tenant.usersPercentage"></div></div></div></td>
                <td><div class="usage">{{ tenant.currentAssetCount }} / {{ tenant.maxAssets }}<div class="bar"><div class="fill" [style.width.%]="tenant.assetsPercentage"></div></div></div></td>
                <td><div class="actions">
                  <button class="quiet" type="button" (click)="showDetails(tenant)">Просмотр</button>
                  <button class="quiet" type="button" (click)="editLimits(tenant)">Изменить лимиты</button>
                  @if (!tenant.isBlocked) {
                    <button class="quiet" type="button" (click)="block(tenant)">Заблокировать</button>
                  } @else {
                    <button class="quiet" type="button" (click)="unblock(tenant)">Разблокировать</button>
                  }
                  <button class="danger" type="button" (click)="remove(tenant)">Удалить</button>
                </div></td>
              </tr>
            }
            @if (!tenants.length && !loading) { <tr><td colspan="6" class="empty">Тенанты не созданы</td></tr> }
            @if (loading) { <tr><td colspan="6" class="empty">Загрузка…</td></tr> }
          </tbody>
        </table></div>
      </section>
    </section>
  `,
    styles: [`
      :host { display:block; color:#202734; } .page { max-width:1200px; margin:auto; padding:28px 30px 40px; }
      .eyebrow { margin:0 0 5px; color:#8792a0; font-size:10px; } h1 { margin:0; font-size:24px; }
      .intro { color:#778392; font-size:11px; }       .panel,.create,.edit,.detail { border:1px solid #e2e7ed; border-radius:7px; background:#fff; }
      .create,.detail { display:grid; grid-template-columns:repeat(3,minmax(0,1fr)); align-items:end; gap:12px; margin:20px 0 14px; padding:16px; }
      .create h2 { grid-column:1/-1; margin:0; font-size:13px; } label { display:grid; gap:5px; color:#657181; font-size:10px; }
      .edit { display:grid; grid-template-columns:repeat(3,minmax(0,1fr)); align-items:end; gap:12px; margin:20px 0 14px; padding:16px; } .edit h2 { grid-column:1/-1; margin:0; font-size:13px; }
      .detail { grid-template-columns:1fr; align-items:stretch; } .detail header { display:flex; justify-content:space-between; align-items:center; } .detail h2,.detail p { margin:0; } .detail header p { color:#8993a1; font-size:10px; } .detail-grid { display:grid; grid-template-columns:repeat(4,minmax(0,1fr)); gap:14px; } .detail-grid p { display:grid; gap:4px; color:#536173; font-size:11px; } .detail-grid strong { color:#8993a1; font-size:9px; text-transform:uppercase; } .detail-grid small { overflow-wrap:anywhere; } .detail-metrics { display:grid; gap:10px; padding-top:12px; border-top:1px solid #edf0f4; } .detail-metrics h3 { margin:0; color:#536173; font-size:11px; } .status-breakdown { display:flex; flex-wrap:wrap; gap:8px 14px; color:#536173; font-size:10px; } .status-breakdown strong { color:#8993a1; font-size:9px; text-transform:uppercase; } .owner-actions { display:flex; gap:8px; }
      input { min-height:36px; padding:7px 9px; border:1px solid #dfe4ea; border-radius:5px; font:inherit; font-size:11px; }
      .primary,.quiet,.danger { min-height:34px; padding:0 10px; border:0; border-radius:4px; cursor:pointer; font:inherit; font-size:9px; font-weight:650; white-space:nowrap; }
      .primary { background:#2563eb; color:#fff; } .quiet { border:1px solid #dfe4ea; background:#fff; color:#536173; } .danger { background:#fff0ef; color:#ae4545; }
      button:disabled { opacity:.55; cursor:default; }
      .panel { overflow:hidden; } .panel header { padding:14px 16px; border-bottom:1px solid #edf0f4; } .panel header h2 { margin:0; font-size:13px; } .panel header p { margin:4px 0 0; color:#8993a1; font-size:9px; }
      .table-scroll { overflow:auto; } table { width:100%; min-width:800px; border-collapse:collapse; text-align:left; }
      th,td { padding:12px; border-bottom:1px solid #eff1f4; font-size:10px; } th { color:#8993a1; font-size:9px; text-transform:uppercase; }
      td { color:#526070; } td strong,td small { display:block; } td strong { color:#394352; } td small { margin-top:4px; color:#8993a1; font-size:9px; }
      .status { padding:4px 7px; border-radius:4px; background:#edf8f2; color:#237957; font-size:9px; } .status.blocked { background:#fff0ef; color:#ae4545; }
      .usage { font-size:9px; } .bar { height:4px; background:#edf0f4; border-radius:2px; margin-top:4px; overflow:hidden; } .bar .fill { height:100%; background:#10b981; }
      .actions { display:flex; gap:6px; } .empty { color:#8993a1; text-align:center; } .message { padding:9px 12px; border-radius:4px; font-size:10px; } .error { color:#a93232; background:#fff0ef; } .success { color:#176f52; background:#edf8f2; }
      .modal-backdrop { position:fixed; inset:0; z-index:1000; display:grid; place-items:center; padding:20px; background:rgba(15,23,42,.48); } .password-modal { width:min(100%,440px); display:grid; gap:14px; padding:22px; border-radius:10px; background:#fff; box-shadow:0 16px 48px rgba(15,23,42,.25); } .password-modal h2,.password-modal p { margin:0; } .password-modal p { color:#657181; font-size:12px; line-height:1.5; } .password-modal code { padding:12px; overflow-wrap:anywhere; border:1px solid #dfe4ea; border-radius:5px; background:#f7f9fc; font-size:14px; }
      @media(max-width:900px) { .page { padding:20px 13px 30px; } .create,.edit,.detail-grid { grid-template-columns:1fr; } .create h2,.edit h2 { grid-column:auto; } .actions,.owner-actions { flex-wrap:wrap; } }
    `],
})
export class TenantManagementComponent implements OnInit {
    private readonly workspace = inject(WorkspaceService);
    private readonly changeDetector = inject(ChangeDetectorRef);
    tenants: TenantRecord[] = [];
    name = '';
    adminLogin = '';
    adminEmail = '';
    adminFullName = '';
    adminPassword = '';
    error = '';
    notice = '';
    loading = false;
    detailLoading = false;
    selectedTenant: TenantRecord | null = null;
    temporaryPassword: string | null = null;
    saving = false;
    editingTenant: TenantRecord | null = null;
    editMaxUsers = 0;
    editMaxAssets = 0;
    editMaxTickets = 0;

    get editLimitsValid(): boolean {
        return Number.isInteger(this.editMaxUsers) && this.editMaxUsers > 0
            && Number.isInteger(this.editMaxAssets) && this.editMaxAssets > 0
            && Number.isInteger(this.editMaxTickets) && this.editMaxTickets > 0;
    }

    ngOnInit(): void { this.load(); }

    create(): void {
        this.error = '';
        this.notice = '';
        this.saving = true;
        this.workspace.createTenant({
            name: this.name.trim(),
            firstAdminLogin: this.adminLogin.trim(),
            firstAdminEmail: this.adminEmail.trim(),
            firstAdminFullName: this.adminFullName.trim(),
            firstAdminPassword: this.adminPassword,
        }).subscribe({
            next: (tenant: TenantRecord) => {
                this.tenants = [tenant, ...this.tenants];
                this.name = '';
                this.adminLogin = '';
                this.adminEmail = '';
                this.adminFullName = '';
                this.adminPassword = '';
                this.notice = `Тенант «${tenant.name}» и первый администратор созданы.`;
                this.saving = false;
                this.changeDetector.markForCheck();
            },
            error: (err: unknown) => {
                this.error = this.getErrorMessage(err);
                this.saving = false;
                this.changeDetector.markForCheck();
            },
        });
    }

    resetOwnerPassword(tenant: TenantRecord): void {
        if (!confirm(`Сбросить пароль владельца тенанта «${tenant.name}»?`)) return;
        this.error = '';
        this.notice = '';
        this.saving = true;
        this.workspace.resetTenantOwnerPassword(tenant.id).subscribe({
            next: result => {
                this.temporaryPassword = result.temporaryPassword;
                this.saving = false;
                this.changeDetector.markForCheck();
            },
            error: (err: unknown) => {
                this.error = this.getErrorMessage(err);
                this.saving = false;
                this.changeDetector.markForCheck();
            },
        });
    }

    resetOwnerMfa(tenant: TenantRecord): void {
        if (!confirm(`Сбросить MFA владельца тенанта «${tenant.name}»?`)) return;
        this.error = '';
        this.notice = '';
        this.saving = true;
        this.workspace.resetTenantOwnerMfa(tenant.id).subscribe({
            next: result => {
                if (this.selectedTenant?.id === tenant.id && this.selectedTenant.firstAdmin) {
                    this.selectedTenant = {
                        ...this.selectedTenant,
                        firstAdmin: { ...this.selectedTenant.firstAdmin, isMfaEnabled: false },
                    };
                }
                this.notice = result.message;
                this.saving = false;
                this.changeDetector.markForCheck();
            },
            error: (err: unknown) => {
                this.error = this.getErrorMessage(err);
                this.saving = false;
                this.changeDetector.markForCheck();
            },
        });
    }

    editLimits(tenant: TenantRecord): void {
        this.error = '';
        this.notice = '';
        this.editingTenant = tenant;
        this.editMaxUsers = tenant.maxUsers;
        this.editMaxAssets = tenant.maxAssets;
        this.editMaxTickets = tenant.maxTickets;
    }

    saveLimits(): void {
        if (!this.editingTenant || !this.editLimitsValid) return;
        this.error = '';
        this.notice = '';
        this.saving = true;
        this.workspace.updateTenant(this.editingTenant.id, {
            maxUsers: this.editMaxUsers,
            maxAssets: this.editMaxAssets,
            maxTickets: this.editMaxTickets,
        }).subscribe({
            next: updated => {
                this.tenants = this.tenants.map(item => item.id === updated.id ? updated : item);
                if (this.selectedTenant?.id === updated.id) this.selectedTenant = updated;
                this.notice = `Лимиты тенанта «${updated.name}» сохранены.`;
                this.editingTenant = null;
                this.saving = false;
                this.changeDetector.markForCheck();
            },
            error: (err: unknown) => {
                this.error = this.getErrorMessage(err);
                this.saving = false;
                this.changeDetector.markForCheck();
            },
        });
    }

    cancelEdit(): void {
        this.editingTenant = null;
    }

    copyTemporaryPassword(): void {
        if (!this.temporaryPassword) return;
        if (!navigator.clipboard) {
            this.error = 'Буфер обмена недоступен. Выделите пароль и скопируйте его вручную.';
            this.changeDetector.markForCheck();
            return;
        }
        navigator.clipboard.writeText(this.temporaryPassword).then(
            () => {
                this.notice = 'Временный пароль скопирован.';
                this.changeDetector.markForCheck();
            },
            () => {
                this.error = 'Не удалось скопировать пароль. Выделите его и скопируйте вручную.';
                this.changeDetector.markForCheck();
            },
        );
    }

    closeTemporaryPassword(): void {
        this.temporaryPassword = null;
    }

    showDetails(tenant: TenantRecord): void {
        this.error = '';
        this.detailLoading = true;
        this.workspace.getTenant(tenant.id).subscribe({
            next: (details: TenantRecord) => {
                this.selectedTenant = details;
                this.detailLoading = false;
                this.changeDetector.markForCheck();
            },
            error: (err: unknown) => {
                this.error = this.getErrorMessage(err);
                this.detailLoading = false;
                this.changeDetector.markForCheck();
            },
        });
    }

    block(tenant: TenantRecord): void {
        const reason = prompt('Причина блокировки:');
        if (reason === null) return;

        this.error = '';
        this.notice = '';
        this.workspace.blockTenant(tenant.id, { reason: reason.trim() }).subscribe({
            next: (updated: TenantRecord) => {
                this.tenants = this.tenants.map(item => item.id === updated.id ? updated : item);
                this.notice = 'Тенант заблокирован.';
                this.changeDetector.markForCheck();
            },
            error: (err: unknown) => {
                this.error = this.getErrorMessage(err);
                this.changeDetector.markForCheck();
            },
        });
    }

    unblock(tenant: TenantRecord): void {
        this.error = '';
        this.notice = '';
        this.workspace.unblockTenant(tenant.id).subscribe({
            next: (updated: TenantRecord) => {
                this.tenants = this.tenants.map(item => item.id === updated.id ? updated : item);
                this.notice = 'Тенант разблокирован.';
                this.changeDetector.markForCheck();
            },
            error: (err: unknown) => {
                this.error = this.getErrorMessage(err);
                this.changeDetector.markForCheck();
            },
        });
    }

    remove(tenant: TenantRecord): void {
        if (!confirm(`Удалить тенант «${tenant.name}»?`)) return;
        this.error = '';
        this.notice = '';
        this.workspace.deleteTenant(tenant.id).subscribe({
            next: () => {
                this.tenants = this.tenants.filter(item => item.id !== tenant.id);
                this.notice = 'Тенант удалён.';
                this.changeDetector.markForCheck();
            },
            error: (err: unknown) => {
                this.error = this.getErrorMessage(err);
                this.changeDetector.markForCheck();
            },
        });
    }

    private load(): void {
        this.loading = true;
        this.workspace.getTenants().subscribe({
            next: (tenants: TenantRecord[]) => {
                this.tenants = tenants;
                this.loading = false;
                this.changeDetector.markForCheck();
            },
            error: (err: unknown) => {
                this.error = this.getErrorMessage(err);
                this.loading = false;
                this.changeDetector.markForCheck();
            },
        });
    }

    private getErrorMessage(error: unknown): string {
        if (error instanceof HttpErrorResponse) {
            const body = error.error as { message?: unknown } | null;
            if (body && typeof body.message === 'string') return body.message;
        }
        return error instanceof Error ? error.message : 'Не удалось выполнить запрос.';
    }
}
