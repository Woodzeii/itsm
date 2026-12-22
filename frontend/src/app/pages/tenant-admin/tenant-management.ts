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
      <header class="page-header">
        <div>
          <p class="eyebrow">SaaS · Управление организациями</p>
          <h1>Тенанты</h1>
          <p class="intro">Управление учетными записями организаций, лимитами и блокировками.</p>
        </div>
        <button class="primary create-trigger" type="button" (click)="openCreateTenant()">+ Создать тенант</button>
      </header>
      @if (error) { <p class="message error">{{ error }}</p> }
      @if (notice) { <p class="message success">{{ notice }}</p> }
      @if (detailLoading) { <p class="message">Загрузка карточки тенанта…</p> }
      @if (selectedTenant) {
        <section class="detail">
          <header class="detail-header">
            <div><h2>{{ selectedTenant.name }}</h2><p>Карточка тенанта #{{ selectedTenant.id }}</p></div>
            <button class="quiet" type="button" (click)="selectedTenant = null">Закрыть</button>
          </header>
          <div class="tenant-meta">
            <p><strong>Статус</strong><span class="status" [class.blocked]="selectedTenant.isBlocked || !selectedTenant.isActive">{{ selectedTenant.isBlocked ? 'Заблокирован' : (selectedTenant.isActive ? 'Активен' : 'Неактивен') }}</span></p>
            <p><strong>Причина блокировки</strong>{{ selectedTenant.blockReason || '—' }}</p>
            <p><strong>Создан</strong>{{ selectedTenant.createdAt | date:'dd.MM.yyyy, HH:mm' }}</p>
          </div>
          <div class="detail-layout">
            <div class="detail-main">
              <div class="quota-grid">
                <article class="quota-card">
                  <div class="quota-heading"><strong>Пользователи</strong><span>{{ selectedTenant.currentUserCount }} / {{ selectedTenant.maxUsers }}</span></div>
                  <div class="quota-track"><div class="quota-fill" [style.width.%]="selectedTenant.usersPercentage"></div></div>
                </article>
                <article class="quota-card">
                  <div class="quota-heading"><strong>Активы</strong><span>{{ selectedTenant.currentAssetCount }} / {{ selectedTenant.maxAssets }}</span></div>
                  <div class="quota-track"><div class="quota-fill" [style.width.%]="selectedTenant.assetsPercentage"></div></div>
                </article>
                <article class="quota-card">
                  <div class="quota-heading"><strong>Заявки</strong><span>{{ selectedTenant.currentTicketCount }} / {{ selectedTenant.maxTickets }}</span></div>
                  <div class="quota-track"><div class="quota-fill" [style.width.%]="selectedTenant.ticketsPercentage"></div></div>
                </article>
              </div>
              <section class="detail-metrics">
                <h3>Заявки и SLA</h3>
                <div class="metric-grid">
                  <p><strong>Открытые</strong><span>{{ selectedTenant.openTicketCount }}</span></p>
                  <p><strong>Закрытые</strong><span>{{ selectedTenant.closedTicketCount }}</span></p>
                  <p><strong>Просрочено SLA</strong><span class="metric-value" [class.alert]="selectedTenant.overdueSlaTicketCount > 0">{{ selectedTenant.overdueSlaTicketCount }}</span></p>
                </div>
                <div class="status-breakdown">
                  <strong>По статусам</strong>
                  @for (status of selectedTenant.ticketStatusCounts; track status.code) {
                    <span>{{ status.name }}: {{ status.count }}</span>
                  } @empty {
                    <span>Нет заявок</span>
                  }
                </div>
              </section>
              <section class="detail-metrics">
                <h3>Пользователи и активность</h3>
                <div class="metric-grid">
                  <p><strong>Неактивные учётные записи</strong><span>{{ selectedTenant.inactiveUserCount }}</span></p>
                  <p><strong>Со статусом «Заблокирован»</strong><span>{{ selectedTenant.blockedUserCount }}</span></p>
                  <p><strong>Временная блокировка входа</strong><span>{{ selectedTenant.lockedActiveUserCount }}</span></p>
                  <p><strong>MFA настроена у активных</strong><span>{{ selectedTenant.activeUsersWithMfa }} / {{ selectedTenant.currentUserCount }} ({{ selectedTenant.mfaCoveragePercentage | number:'1.0-1' }}%)</span></p>
                  <p><strong>Новых заявок за 7 дней</strong><span>{{ selectedTenant.ticketsCreatedLast7Days }}</span></p>
                  <p><strong>Новых заявок за 30 дней</strong><span>{{ selectedTenant.ticketsCreatedLast30Days }}</span></p>
                  <p><strong>Последняя активность</strong><span>{{ selectedTenant.lastActivityAt ? (selectedTenant.lastActivityAt | date:'dd.MM.yyyy, HH:mm') : '—' }}</span></p>
                </div>
              </section>
            </div>
            <aside class="owner-card">
              <h3>Первый администратор / владелец</h3>
              @if (selectedTenant.firstAdmin; as owner) {
                <div class="owner-identity">
                  <strong>{{ owner.fullName }}</strong>
                  <span>{{ owner.login }}</span>
                  <div class="owner-email"><span>{{ owner.email }}</span><button class="copy-button" type="button" (click)="copyOwnerEmail(owner.email)">Скопировать email</button></div>
                </div>
                <div class="owner-badges">
                  <span class="badge" [class.badge-good]="!owner.isBlocked && owner.isActive" [class.badge-danger]="owner.isBlocked || !owner.isActive">
                    Учётная запись: {{ owner.isBlocked ? 'заблокирована' : (owner.isActive ? 'активна' : 'неактивна') }}
                  </span>
                  <span class="badge" [class.badge-mfa]="!owner.isMfaEnabled" [class.badge-good]="owner.isMfaEnabled">
                    MFA: {{ owner.isMfaEnabled ? 'настроена' : 'не настроена' }}
                  </span>
                </div>
                <div class="owner-actions">
                  <button class="quiet" type="button" (click)="resetOwnerPassword(selectedTenant)" [disabled]="saving">Сбросить пароль</button>
                  <button class="quiet" type="button" (click)="resetOwnerMfa(selectedTenant)" [disabled]="saving">Сбросить MFA</button>
                </div>
              } @else {
                <p class="owner-missing">Данные владельца не найдены.</p>
              }
            </aside>
          </div>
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
      @if (createTenantOpen) {
        <div class="modal-backdrop">
          <form class="create-modal" (ngSubmit)="create()" role="dialog" aria-modal="true" aria-labelledby="create-tenant-title">
            <header>
              <div><h2 id="create-tenant-title">Создать тенант и владельца</h2><p>Будет создана организация и её первый администратор.</p></div>
              <button class="quiet" type="button" (click)="closeCreateTenant()" [disabled]="saving">Закрыть</button>
            </header>
            <label>Название организации<input name="name" [(ngModel)]="name" required maxlength="255" /></label>
            <label>Логин владельца<input name="adminLogin" [(ngModel)]="adminLogin" required minlength="3" maxlength="64" /></label>
            <label>Email владельца<input name="adminEmail" [(ngModel)]="adminEmail" type="email" required maxlength="255" /></label>
            <label>ФИО владельца<input name="adminFullName" [(ngModel)]="adminFullName" required maxlength="255" /></label>
            <label>Начальный пароль<input name="adminPassword" [(ngModel)]="adminPassword" type="password" required minlength="8" autocomplete="new-password" /></label>
            <div class="modal-actions">
              <button class="primary" type="submit" [disabled]="saving || !name.trim() || !adminLogin.trim() || !adminEmail.trim() || !adminFullName.trim() || adminPassword.length < 8">
                {{ saving ? 'Сохранение…' : 'Создать тенант' }}
              </button>
              <button class="quiet" type="button" (click)="closeCreateTenant()" [disabled]="saving">Отмена</button>
            </div>
          </form>
        </div>
      }
    </section>
  `,
    styles: [`
      :host { display:block; color:var(--app-text); }
      .page { max-width:1440px; margin:auto; padding:28px 32px 40px; }
      .page-header { display:flex; justify-content:space-between; align-items:center; gap:20px; margin-bottom:22px; }
      .eyebrow { margin:0 0 5px; color:var(--app-muted); font-size:10px; }
      h1 { margin:0; font-size:24px; }
      .intro { margin:6px 0 0; color:var(--app-muted); font-size:12px; }
      .panel,.edit,.detail { border:1px solid var(--app-border); border-radius:9px; background:var(--app-surface); }
      .detail { display:grid; gap:18px; margin:20px 0; padding:22px; }
      .detail-header { display:flex; justify-content:space-between; align-items:center; gap:16px; }
      .detail-header h2,.detail-header p { margin:0; }
      .detail-header h2 { font-size:18px; }
      .detail-header p { margin-top:4px; color:var(--app-muted); font-size:12px; }
      .tenant-meta { display:grid; grid-template-columns:repeat(3,minmax(0,1fr)); gap:14px; padding:14px 0; border-top:1px solid var(--app-divider); border-bottom:1px solid var(--app-divider); }
      .tenant-meta p { display:grid; justify-items:start; gap:7px; margin:0; color:var(--app-muted-strong); font-size:12px; }
      .tenant-meta strong,.metric-grid strong { color:var(--app-muted); font-size:10px; font-weight:650; text-transform:uppercase; }
      .detail-layout { display:grid; grid-template-columns:minmax(0,1.85fr) minmax(320px,1fr); align-items:start; gap:22px; }
      .detail-main { display:grid; min-width:0; gap:20px; }
      .quota-grid { display:grid; grid-template-columns:repeat(3,minmax(0,1fr)); gap:12px; }
      .quota-card { display:grid; gap:15px; padding:16px; border:1px solid var(--app-border); border-radius:8px; background:var(--app-surface-2); }
      .quota-heading { display:flex; justify-content:space-between; align-items:center; gap:8px; color:var(--app-text); font-size:13px; }
      .quota-heading strong { font-weight:650; }
      .quota-track { height:4px; overflow:hidden; border-radius:4px; background:var(--app-control-border); }
      .quota-fill { max-width:100%; height:100%; border-radius:inherit; background:#3b82f6; }
      .detail-metrics { display:grid; gap:13px; padding-top:16px; border-top:1px solid var(--app-divider); }
      .detail-metrics h3,.owner-card h3 { margin:0; color:var(--app-text); font-size:14px; }
      .metric-grid { display:grid; grid-template-columns:repeat(3,minmax(0,1fr)); gap:16px; }
      .metric-grid p { display:grid; align-content:start; gap:6px; margin:0; color:var(--app-text); font-size:13px; }
      .metric-value.alert { color:#c2413b; font-weight:700; }
      .status-breakdown { display:flex; flex-wrap:wrap; align-items:center; gap:8px 16px; color:var(--app-muted-strong); font-size:12px; }
      .status-breakdown strong { color:var(--app-muted); font-size:10px; text-transform:uppercase; }
      .owner-card { display:grid; align-content:start; gap:18px; min-width:0; padding:22px; border:1px solid var(--app-border); border-radius:9px; background:var(--app-surface-2); }
      .owner-identity { display:grid; gap:6px; min-width:0; color:var(--app-muted-strong); font-size:13px; }
      .owner-identity > strong { color:var(--app-text); font-size:17px; }
      .owner-email { display:flex; justify-content:space-between; align-items:center; gap:10px; min-width:0; }
      .owner-email > span { overflow-wrap:anywhere; }
      .copy-button { flex:none; padding:5px 8px; border:1px solid var(--app-border); border-radius:5px; background:var(--app-surface); color:var(--app-primary); cursor:pointer; font:inherit; font-size:11px; }
      .owner-badges { display:flex; flex-wrap:wrap; gap:8px; }
      .badge { padding:6px 9px; border-radius:999px; background:var(--app-surface); color:var(--app-muted-strong); font-size:11px; }
      .badge-good { background:var(--app-success-bg); color:var(--app-success-text); }
      .badge-danger { background:var(--app-error-bg); color:var(--app-error-text); }
      .badge-mfa { background:var(--app-warning-bg); color:var(--app-warning-text); }
      .owner-actions { display:flex; flex-wrap:wrap; gap:8px; padding-top:14px; border-top:1px solid var(--app-border); }
      .owner-missing { margin:0; color:var(--app-muted); font-size:13px; }
      label { display:grid; gap:6px; color:var(--app-muted-strong); font-size:12px; }
      input { min-height:40px; padding:8px 10px; border:1px solid var(--app-control-border); border-radius:6px; background:var(--app-input-bg); color:var(--app-input-text); font:inherit; font-size:13px; }
      .primary,.quiet,.danger { min-height:38px; padding:0 13px; border:0; border-radius:5px; cursor:pointer; font:inherit; font-size:12px; font-weight:650; white-space:nowrap; }
      .primary { background:#2563eb; color:#fff; }
      .quiet { border:1px solid var(--app-border); background:var(--app-surface-2); color:var(--app-text); }
      .danger { background:#fff0ef; color:#ae4545; }
      button:disabled { opacity:.55; cursor:default; }
      .create-trigger { min-height:42px; padding:0 16px; border:0; border-radius:5px; font-size:12px; font-weight:650; }
      .edit { display:grid; grid-template-columns:repeat(3,minmax(0,1fr)); align-items:end; gap:14px; margin:0 0 18px; padding:18px; }
      .edit h2 { grid-column:1/-1; margin:0; font-size:15px; }
      .panel { overflow:hidden; }
      .panel header { display:flex; justify-content:space-between; padding:17px 20px; border-bottom:1px solid var(--app-divider); }
      .panel header h2 { margin:0; font-size:16px; }
      .panel header p { margin:4px 0 0; color:var(--app-muted); font-size:11px; }
      .table-scroll { overflow:auto; }
      table { width:100%; min-width:1120px; border-collapse:collapse; text-align:left; }
      th,td { padding:14px 16px; border-bottom:1px solid var(--app-divider); font-size:12px; }
      th { color:var(--app-muted); font-size:10px; text-transform:uppercase; }
      td { color:var(--app-muted-strong); }
      td strong,td small { display:block; }
      td strong { color:var(--app-text); font-size:13px; }
      td small { margin-top:5px; color:var(--app-muted); font-size:11px; }
      td:last-child { min-width:370px; }
      .status { padding:5px 8px; border-radius:5px; background:#edf8f2; color:#237957; font-size:11px; white-space:nowrap; }
      .status.blocked { background:#fff0ef; color:#ae4545; }
      .usage { min-width:100px; font-size:12px; }
      .bar { height:4px; margin-top:6px; overflow:hidden; border-radius:3px; background:var(--app-divider); }
      .bar .fill { height:100%; background:#10b981; }
      .actions { display:flex; flex-wrap:wrap; align-items:center; gap:7px; }
      .empty { color:var(--app-muted); text-align:center; }
      .message { padding:11px 14px; border-radius:5px; font-size:12px; }
      .error { color:var(--app-error-text); background:var(--app-error-bg); }
      .success { color:var(--app-success-text); background:var(--app-success-bg); }
      .modal-backdrop { position:fixed; inset:0; z-index:1000; display:grid; place-items:center; overflow-y:auto; padding:24px; background:rgba(15,23,42,.48); }
      .create-modal { display:grid; grid-template-columns:repeat(2,minmax(0,1fr)); align-content:start; gap:16px; width:min(100%,720px); max-height:calc(100vh - 48px); overflow:auto; padding:24px; border:1px solid var(--app-border); border-radius:10px; background:var(--app-surface); box-shadow:0 16px 48px rgba(15,23,42,.25); }
      .create-modal header,.modal-actions { display:flex; grid-column:1/-1; justify-content:space-between; align-items:center; gap:12px; }
      .create-modal h2,.create-modal p { margin:0; }
      .create-modal h2 { font-size:18px; }
      .create-modal header p { margin-top:5px; color:var(--app-muted); font-size:12px; }
      .modal-actions { justify-content:flex-end; padding-top:8px; }
      .password-modal { display:grid; gap:14px; width:min(100%,440px); padding:22px; border:1px solid var(--app-border); border-radius:10px; background:var(--app-surface); box-shadow:0 16px 48px rgba(15,23,42,.25); }
      .password-modal h2,.password-modal p { margin:0; }
      .password-modal h2 { font-size:18px; }
      .password-modal p { color:var(--app-muted-strong); font-size:13px; line-height:1.5; }
      .password-modal code { padding:12px; overflow-wrap:anywhere; border:1px solid var(--app-border); border-radius:5px; background:var(--app-surface-2); color:var(--app-text); font-size:14px; }
      @media(max-width:1000px) {
        .detail-layout { grid-template-columns:minmax(0,1.35fr) minmax(280px,1fr); gap:16px; }
        .quota-grid { grid-template-columns:1fr; }
        .metric-grid { grid-template-columns:repeat(2,minmax(0,1fr)); }
      }
      @media(max-width:760px) {
        .page { padding:20px 16px 30px; }
        .page-header { align-items:flex-start; }
        .detail-layout { grid-template-columns:1fr; }
        .owner-card { grid-row:1; }
        .tenant-meta { grid-template-columns:1fr; }
      }
      @media(max-width:560px) {
        .page-header { flex-direction:column; align-items:stretch; }
        .create-trigger { align-self:flex-start; }
        .detail { padding:16px; }
        .quota-grid,.metric-grid,.create-modal,.edit { grid-template-columns:1fr; }
        .create-modal { padding:18px; }
        .create-modal header,.modal-actions,.edit h2 { grid-column:auto; }
        .create-modal header { align-items:flex-start; }
        .detail-header { align-items:flex-start; }
        .owner-email { align-items:flex-start; flex-direction:column; }
      }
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
    createTenantOpen = false;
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

    openCreateTenant(): void {
        this.error = '';
        this.notice = '';
        this.name = '';
        this.adminLogin = '';
        this.adminEmail = '';
        this.adminFullName = '';
        this.adminPassword = '';
        this.createTenantOpen = true;
    }

    closeCreateTenant(): void {
        if (this.saving) return;
        this.createTenantOpen = false;
        this.name = '';
        this.adminLogin = '';
        this.adminEmail = '';
        this.adminFullName = '';
        this.adminPassword = '';
    }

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
                this.createTenantOpen = false;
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

    copyOwnerEmail(email: string): void {
        if (!navigator.clipboard) {
            this.error = 'Буфер обмена недоступен. Выделите email и скопируйте его вручную.';
            this.changeDetector.markForCheck();
            return;
        }
        navigator.clipboard.writeText(email).then(
            () => {
                this.notice = 'Email владельца скопирован.';
                this.changeDetector.markForCheck();
            },
            () => {
                this.error = 'Не удалось скопировать email. Выделите его и скопируйте вручную.';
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
