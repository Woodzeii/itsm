import { CommonModule } from '@angular/common';
import { ChangeDetectorRef, Component, OnDestroy, OnInit, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Subscription } from 'rxjs';
import { WorkspaceService } from '../../core/workspace/workspace.service';
import { OverviewData, TenantUserQuota } from '../../core/workspace/workspace.models';
import { AuthService } from '../../core/auth/auth.service';
import { TenantUserQuotaService } from '../../core/workspace/tenant-user-quota.service';

@Component({
    selector: 'app-overview',
    standalone: true,
    imports: [CommonModule, RouterLink],
    template: `
    <section class="page">
      <header class="page-heading">
        <div><p class="eyebrow">{{ today }}</p><h1>Обзор</h1></div>
        <a class="primary-button" routerLink="/tickets" [queryParams]="{ create: true }"><span aria-hidden="true">+</span> Новая заявка</a>
      </header>

      @if (error) { <p class="notice error">{{ error }}</p> }
      @if (quotaError) { <p class="notice error">{{ quotaError }}</p> }
      @if (userQuota?.usersOverLimit) {
        <aside class="quota-warning" role="alert">
          <strong>Превышен лимит пользователей тенанта «{{ userQuota.tenantName }}»</strong>
          <p>Активных пользователей: {{ userQuota.activeUserCount }} из {{ userQuota.maxUsers }}. Нужно освободить {{ userQuota.usersOverLimit }} мест.</p>
          @if (userQuota.graceEndsAt && quotaDaysRemaining > 0) {
            <p>Если не освободить места до {{ userQuota.graceEndsAt | date:'short' }}, система деактивирует до {{ usersScheduledForDeactivation }} случайных пользователей. Администраторы защищены.</p>
          } @else if (userQuota.graceEndsAt) {
            <p>Срок освобождения мест истёк. Деактивация выполнена для доступных пользователей; администраторы защищены. Остаток превышения: {{ userQuota.usersOverLimit }}.</p>
          } @else {
            <p>Начинается 7-дневный срок для освобождения мест.</p>
          }
        </aside>
      }
      @if (data; as overview) {
        <div class="metric-grid">
          @for (metric of overview.metrics; track metric.label) {
            @if (metric.key !== 'trackedAssets' || !isManager) {
              <article class="metric"><span>{{ metric.label }}</span><strong>{{ metric.value }}</strong></article>
            }
          }
        </div>
        <div class="content-grid">
          <section class="panel performance">
            <header class="panel-header">
              <div><h2>Производительность Service Desk</h2><p>Поступило и решено за {{ periodDays }} дней</p></div>
              <div class="period-switch" aria-label="Период графика">
                @for (period of periods; track period) {
                  <button type="button" [class.selected]="periodDays === period" [attr.aria-pressed]="periodDays === period"
                    (click)="selectPeriod(period)">{{ period }} дн.</button>
                }
              </div>
            </header>
            <div class="chart">
              @for (point of overview.series; track point.date) {
                <div class="chart-day">
                  <div class="bar-pair">
                    <span class="bar incoming" [style.height.%]="barHeight(point.incoming, overview.series)"></span>
                    <span class="bar resolved" [style.height.%]="barHeight(point.resolved, overview.series)"></span>
                  </div>
                  <small>{{ chartDate(point.date) }}</small>
                </div>
              }
            </div>
            <footer class="legend"><span><i class="incoming-dot"></i>Поступило</span><span><i class="resolved-dot"></i>Решено</span></footer>
          </section>
          <section class="panel quick-panel">
            <header class="panel-header"><div><h2>Быстрый переход</h2><p>Рабочие разделы</p></div></header>
            <a routerLink="/tickets" [queryParams]="{ create: true }"><span>Новая заявка</span><b>→</b></a>
            <a routerLink="/tickets"><span>Моя очередь</span><b>→</b></a>
            <a routerLink="/escalations"><span>Эскалация</span><b>→</b></a>
            @if (canManageUsers) { <a routerLink="/admin/users"><span>Управление пользователями</span><b>→</b></a> }
            @if (isTenantOwner) { <a routerLink="/admin/users/new"><span>Добавление админа</span><b>→</b></a> }
            <a routerLink="/admin/reports"><span>Отчёты</span><b>→</b></a>
          </section>
        </div>
        <section class="panel recent-panel">
          <header class="panel-header"><div><h2>Последние заявки</h2><p>10 последних обновлённых заявок</p></div><a routerLink="/tickets">Все заявки <span aria-hidden="true">→</span></a></header>
          <div class="table-scroll"><table><thead><tr><th>№</th><th>Тема</th><th>Статус</th><th>Приоритет</th><th>Исполнитель</th><th>SLA-остаток</th><th>Обновлено</th></tr></thead>
            <tbody>@for (ticket of overview.recentTickets; track ticket.id) {
              <tr>
                <td><strong>{{ ticket.ticketNumber || ticket.id }}</strong></td>
                <td>{{ ticket.title }}</td>
                <td>{{ ticket.status }}</td>
                <td><span class="tag" [class.critical]="ticket.priority === 'Критический'" [class.high]="ticket.priority === 'Высокий'">{{ ticket.priority || '—' }}</span></td>
                <td>{{ ticket.assignee || 'Не назначен' }}</td>
                <td>{{ slaRemaining(ticket.slaDeadline) }}</td>
                <td>{{ ticket.updatedAt | date:'short' }}</td>
              </tr>
            }</tbody>
          </table></div>
        </section>
        @if (canViewAudit) {
          <section class="panel audit-panel">
            <header class="panel-header"><div><h2>Журнал аудита: последние действия</h2></div></header>
            @if (overview.auditEntries.length) {
              <ul>
                @for (entry of overview.auditEntries; track entry.entityType + entry.id) {
                  <li><span><strong>{{ entry.userName || 'Система' }}</strong> · {{ entry.action }} · {{ entry.entityType }} #{{ entry.entityId }}</span><time>{{ entry.createdAt | date:'short' }}</time></li>
                }
              </ul>
            } @else { <p class="empty-audit">Записей пока нет.</p> }
          </section>
        }
      } @else if (!error) { <p class="notice">Загрузка данных...</p> }
    </section>
  `,
    styles: [`
      :host { display:block; color:#202734; }
      .page { max-width:1440px; margin:auto; padding:28px 32px 40px; }
      .page-heading,.panel-header { display:flex; align-items:center; justify-content:space-between; gap:16px; }
      .page-heading { margin-bottom:22px; }
      .eyebrow,.panel-header p { margin:0 0 5px; color:#8b95a3; font-size:12px; }
      h1 { margin:0; font-size:24px; } h2 { margin:0; font-size:14px; }
      .primary-button { display:inline-flex; align-items:center; gap:8px; min-height:40px; padding:0 14px; border-radius:7px; background:#2563eb; color:white; text-decoration:none; font-size:12px; font-weight:650; }
      .primary-button span { font-size:20px; font-weight:400; }
      .metric-grid { display:grid; grid-template-columns:repeat(4,minmax(0,1fr)); gap:13px; margin-bottom:20px; }
      .metric,.panel { border:1px solid #e3e7ed; border-radius:8px; background:#fff; }
      .metric { display:flex; flex-direction:column; gap:8px; padding:16px; }
      .metric span,.metric small { color:#788392; font-size:11px; }
      .metric strong { color:#222b38; font-size:25px; }
      .content-grid { display:grid; grid-template-columns:minmax(0,1fr) 290px; gap:16px; margin-bottom:18px; }
      .performance,.quick-panel,.recent-panel { padding:18px; }
      .panel-header { margin-bottom:18px; }
      .panel-header p { margin:4px 0 0; font-size:11px; }
      .period-switch { display:flex; gap:4px; padding:3px; border-radius:6px; background:#f2f4f7; }
      .period-switch button { border:0; border-radius:4px; padding:6px 8px; background:transparent; color:#657182; font-size:10px; cursor:pointer; }
      .period-switch button.selected { background:#fff; color:#2563eb; box-shadow:0 1px 3px #1c273312; }
      .chart { height:210px; display:flex; align-items:stretch; gap:14px; padding:8px 10px 0; border-bottom:1px solid #edf0f4; overflow-x:auto; }
      .chart-day { min-width:32px; flex:1; display:flex; flex-direction:column; align-items:center; justify-content:flex-end; gap:8px; }
      .chart-day small { color:#919baa; font-size:10px; }
      .bar-pair { width:100%; height:180px; display:flex; align-items:flex-end; justify-content:center; gap:4px; }
      .bar { width:min(32%,24px); min-height:0; border-radius:4px 4px 0 0; }
      .incoming { background:#cbdcf7; } .resolved { background:#3475d1; }
      .legend { display:flex; gap:18px; padding-top:14px; color:#778291; font-size:10px; }
      .legend span { display:flex; align-items:center; gap:6px; }
      .legend i { width:8px; height:8px; border-radius:50%; } .incoming-dot { background:#cbdcf7; } .resolved-dot { background:#3475d1; }
      .quick-panel > a { min-height:42px; display:flex; align-items:center; justify-content:space-between; border-top:1px solid #eff1f4; color:#505b69; text-decoration:none; font-size:12px; }
      .quick-panel > a b { color:#3475d1; font-weight:600; }
      .panel-header > a { color:#3475d1; font-size:11px; text-decoration:none; white-space:nowrap; }
      .table-scroll { overflow-x:auto; }
      table { width:100%; border-collapse:collapse; text-align:left; }
      th { padding:9px 10px; border-bottom:1px solid #edf0f4; color:#9099a6; font-size:9px; text-transform:uppercase; }
      td { padding:11px 10px; border-bottom:1px solid #f0f2f5; color:#5d6877; font-size:11px; white-space:nowrap; }
      td:nth-child(2) { min-width:220px; white-space:normal; color:#394352; font-weight:600; }
      td:first-child strong { color:#3475d1; font-size:10px; }
      .tag { display:inline-flex; padding:4px 7px; border-radius:4px; background:#f1f3f6; color:#687385; font-size:10px; }
      .tag.critical { background:#fff0f0; color:#c84c4c; } .tag.high { background:#fff2e8; color:#c66c30; }
      .audit-panel { margin-top:18px; padding:18px; }
      .audit-panel ul { margin:0; padding:0; list-style:none; }
      .audit-panel li { display:flex; justify-content:space-between; gap:16px; padding:10px 0; border-top:1px solid #eff1f4; color:#5d6877; font-size:11px; }
      .audit-panel li strong { color:#394352; }
      .audit-panel time,.empty-audit { color:#9099a6; white-space:nowrap; }
      .empty-audit { font-size:12px; }
      .notice { padding:14px; color:#697586; font-size:12px; } .error { color:#a93232; }
      .quota-warning { margin:0 0 18px; padding:14px 16px; border:1px solid #f0c77a; border-radius:7px; background:#fff8e8; color:#684b16; font-size:12px; }
      .quota-warning strong { display:block; font-size:13px; } .quota-warning p { margin:7px 0 0; line-height:1.5; }
      @media(max-width:900px) { .content-grid { grid-template-columns:minmax(0,1fr); } .quick-panel { display:grid; grid-template-columns:repeat(2,minmax(0,1fr)); column-gap:16px; } .quick-panel .panel-header { grid-column:1/-1; } }
      @media(max-width:620px) { .page { padding:22px 16px 30px; } .page-heading { align-items:flex-start; flex-direction:column; } .metric-grid { grid-template-columns:repeat(2,minmax(0,1fr)); gap:9px; } .metric { padding:13px; } .metric strong { font-size:22px; } .chart { gap:6px; padding-right:0; padding-left:0; } .quick-panel { grid-template-columns:minmax(0,1fr); } .quick-panel .panel-header { grid-column:auto; } .performance,.quick-panel,.recent-panel { padding:14px; } }
    `],
})
export class OverviewComponent implements OnInit, OnDestroy {
    private readonly workspace = inject(WorkspaceService);
    private readonly auth = inject(AuthService);
    private readonly quotaService = inject(TenantUserQuotaService);
    private readonly changeDetector = inject(ChangeDetectorRef);
    data: OverviewData | null = null;
    userQuota: TenantUserQuota | null = null;
    error = '';
    quotaError = '';
    private overviewRequest?: Subscription;
    readonly periods = [7, 30, 90] as const;
    periodDays: 7 | 30 | 90 = 7;
    readonly isManager = this.auth.getRole() === 'manager';
    readonly isTenantOwner = this.auth.isTenantOwner();
    readonly canManageUsers = this.auth.isAdmin();
    readonly canViewAudit = this.auth.isAdmin();
    readonly today = new Intl.DateTimeFormat('ru-RU', { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' }).format(new Date());

    get quotaDaysRemaining(): number {
        if (!this.userQuota?.graceEndsAt) return 0;
        return Math.max(0, Math.ceil((Date.parse(this.userQuota.graceEndsAt) - Date.now()) / 86_400_000));
    }

    get usersScheduledForDeactivation(): number {
        if (!this.userQuota) return 0;
        return Math.min(this.userQuota.usersOverLimit, this.userQuota.usersEligibleForDeactivation);
    }

    ngOnInit(): void {
        this.loadOverview();
        if (this.auth.isAdmin()) {
            this.quotaService.getCurrentTenantQuota().subscribe({
                next: quota => this.userQuota = quota,
                error: () => this.quotaError = 'Не удалось загрузить состояние лимита пользователей.',
            });
        }
    }

    ngOnDestroy(): void {
        this.overviewRequest?.unsubscribe();
    }

    selectPeriod(period: 7 | 30 | 90): void {
        if (this.periodDays === period) return;
        this.periodDays = period;
        this.loadOverview();
    }

    barHeight(value: number, series: OverviewData['series']): number {
        const max = Math.max(1, ...series.flatMap(point => [point.incoming, point.resolved]));
        return value === 0 ? 0 : Math.max(4, value / max * 100);
    }

    chartDate(value: string): string {
        return new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'short' }).format(new Date(`${value}T00:00:00`));
    }

    slaRemaining(deadline: string | null): string {
        if (!deadline) return '—';
        const remainingMinutes = Math.floor((Date.parse(deadline) - Date.now()) / 60_000);
        if (!Number.isFinite(remainingMinutes)) return '—';
        if (remainingMinutes <= 0) return 'Просрочено';
        const days = Math.floor(remainingMinutes / 1440);
        const hours = Math.floor((remainingMinutes % 1440) / 60);
        const minutes = remainingMinutes % 60;
        if (days) return `${days} д ${hours} ч`;
        return `${String(hours).padStart(2, '0')}:${String(minutes).padStart(2, '0')}`;
    }

    private loadOverview(): void {
        this.overviewRequest?.unsubscribe();
        this.error = '';
        this.data = null;
        this.overviewRequest = this.workspace.getOverview(this.periodDays).subscribe({
            next: data => {
                this.data = data;
                this.changeDetector.detectChanges();
            },
            error: () => {
                this.error = 'Не удалось загрузить обзор.';
                this.changeDetector.detectChanges();
            },
        });
    }
}