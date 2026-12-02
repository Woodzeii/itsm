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
              <div><h2>Производительность Service Desk</h2><p>Соблюдение SLA по решённым заявкам</p></div>
              <div class="chart-toolbar">
                <div class="legend" aria-label="Легенда диаграммы">
                  <span><i class="on-time-dot"></i>В срок</span>
                  <span><i class="overdue-dot"></i>Просрочено SLA</span>
                </div>
                <div class="period-switch" aria-label="Период графика">
                  @for (period of periods; track period.days) {
                    <button type="button" [class.selected]="periodDays === period.days" [attr.aria-pressed]="periodDays === period.days"
                      (click)="selectPeriod(period.days)">{{ period.label }}</button>
                  }
                </div>
              </div>
            </header>
            @let ticks = chartTicks(overview.series);
            <div class="chart-surface">
              <div class="y-axis" aria-hidden="true">
                @for (tick of ticks; let index = $index; let last = $last; track tick) {
                  <span class="axis-label" [class.axis-top]="index === 0" [class.axis-bottom]="last"
                    [style.top.%]="axisPosition(index, ticks.length)">{{ tick }}</span>
                }
              </div>
              <div class="chart-scroll">
                <div class="chart-plot" [style.min-width.px]="overview.series.length * 32">
                  @for (tick of ticks; let index = $index; let last = $last; track tick) {
                    @if (!last) { <span class="grid-line" [style.top.%]="axisPosition(index, ticks.length)"></span> }
                  }
                  <div class="chart-days" [style.grid-template-columns]="chartColumns(overview.series.length)">
                    @for (point of overview.series; track point.date) {
                      <div class="chart-day" [attr.title]="chartTooltip(point)" [attr.aria-label]="chartTooltip(point)">
                        @if (point.resolvedOnTime + point.resolvedOverdue > 0) {
                          <div class="bar-stack">
                            <span class="bar overdue" [class.separator]="point.resolvedOnTime > 0"
                              [style.height.px]="barHeight(point.resolvedOverdue, overview.series)"></span>
                            <span class="bar on-time"
                              [style.height.px]="barHeight(point.resolvedOnTime, overview.series)"></span>
                          </div>
                        } @else {
                          <span class="zero-bar"></span>
                        }
                      </div>
                    }
                  </div>
                </div>
                <div class="chart-dates" [style.grid-template-columns]="chartColumns(overview.series.length)">
                  @for (point of overview.series; track point.date) {
                    <small>{{ chartDate(point) }}</small>
                  }
                </div>
              </div>
            </div>
          </section>
          <section class="panel quick-panel">
            <header class="panel-header"><div><h2>Быстрый переход</h2><p>Рабочие разделы</p></div></header>
            <a routerLink="/tickets" [queryParams]="{ create: true }"><span>Новая заявка</span><b>→</b></a>
            <a routerLink="/tickets"><span>Моя очередь</span><b>→</b></a>
            <a routerLink="/escalations"><span>Эскалация</span><b>→</b></a>
            @if (canManageUsers) { <a routerLink="/admin/users"><span>Управление пользователями</span><b>→</b></a> }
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
                <td [class.sla-overdue]="ticket.slaOverdue">{{ slaRemaining(ticket.slaDeadline, ticket.slaOverdue) }}</td>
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
      .chart-toolbar { display:flex; align-items:center; justify-content:flex-end; flex-wrap:wrap; gap:12px; }
      .period-switch { display:flex; gap:4px; padding:3px; border-radius:6px; background:#f2f4f7; }
      .period-switch button { border:0; border-radius:4px; padding:6px 8px; background:transparent; color:#657182; font-size:10px; cursor:pointer; }
      .period-switch button.selected { background:#fff; color:#2563eb; box-shadow:0 1px 3px #1c273312; }
      .legend { display:flex; align-items:center; gap:12px; color:#778291; font-size:10px; }
      .legend span { display:flex; align-items:center; gap:6px; white-space:nowrap; }
      .legend i { width:8px; height:8px; border-radius:2px; }
      .on-time-dot { background:#2563eb; } .overdue-dot { background:#ef4444; }
      .chart-surface { display:grid; grid-template-columns:34px minmax(0,1fr); align-items:start; }
      .y-axis { height:180px; position:relative; color:#8993a1; font-size:10px; }
      .axis-label { position:absolute; right:7px; transform:translateY(-50%); line-height:1; }
      .axis-label.axis-top { transform:none; } .axis-label.axis-bottom { transform:translateY(-100%); }
      .chart-scroll { min-width:0; overflow-x:auto; }
      .chart-plot { position:relative; width:100%; height:180px; }
      .chart-plot::after { position:absolute; right:0; bottom:0; left:0; border-top:1px solid #edf0f4; content:""; }
      .grid-line { position:absolute; z-index:0; right:0; left:0; border-top:1px dashed #e5e7eb; }
      .chart-days { position:relative; z-index:1; display:grid; height:100%; }
      .chart-day { display:flex; align-items:flex-end; justify-content:center; min-width:32px; padding:0 4px; }
      .bar-stack { width:24px; height:100%; display:flex; flex-direction:column; justify-content:flex-end; overflow:hidden; border-radius:4px 4px 0 0; }
      .bar { display:block; flex:0 0 auto; width:24px; }
      .bar.on-time { background:#2563eb; } .bar.overdue { background:#ef4444; }
      .bar.overdue.separator { box-sizing:border-box; border-bottom:2px solid #fff; }
      .zero-bar { width:24px; height:2px; background:#d1d5db; }
      .chart-dates { display:grid; min-width:100%; height:20px; }
      .chart-dates small { padding-top:5px; color:#919baa; font-size:10px; text-align:center; white-space:nowrap; }
      .quick-panel > a { min-height:42px; display:flex; align-items:center; justify-content:space-between; border-top:1px solid #eff1f4; color:#505b69; text-decoration:none; font-size:12px; }
      .quick-panel > a b { color:#3475d1; font-weight:600; }
      .panel-header > a { color:#3475d1; font-size:11px; text-decoration:none; white-space:nowrap; }
      .table-scroll { overflow-x:auto; }
      table { width:100%; border-collapse:collapse; text-align:left; }
      th { padding:9px 10px; border-bottom:1px solid #edf0f4; color:#9099a6; font-size:9px; text-transform:uppercase; }
      td { padding:11px 10px; border-bottom:1px solid #f0f2f5; color:#5d6877; font-size:11px; white-space:nowrap; }
      td.sla-overdue { color:#dc2626; font-weight:650; }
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
      @media(max-width:620px) { .page { padding:22px 16px 30px; } .page-heading { align-items:flex-start; flex-direction:column; } .metric-grid { grid-template-columns:repeat(2,minmax(0,1fr)); gap:9px; } .metric { padding:13px; } .metric strong { font-size:22px; } .chart-surface { grid-template-columns:28px minmax(0,1fr); } .chart-toolbar { justify-content:flex-start; } .quick-panel { grid-template-columns:minmax(0,1fr); } .quick-panel .panel-header { grid-column:auto; } .performance,.quick-panel,.recent-panel { padding:14px; } }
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
    readonly periods = [
        { days: 7, label: 'Неделя' },
        { days: 30, label: 'Месяц' },
        { days: 90, label: '3 месяца' },
    ] as const;
    periodDays: 7 | 30 | 90 = 7;
    readonly isManager = this.auth.getRole() === 'manager';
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

    chartScaleMax(series: OverviewData['series']): number {
        const max = Math.max(0, ...series.map(point => point.resolvedOnTime + point.resolvedOverdue));
        const step = this.chartScaleStep(series);
        return Math.max(step, Math.ceil(max / step) * step);
    }

    chartTicks(series: OverviewData['series']): number[] {
        const max = this.chartScaleMax(series);
        const step = this.chartScaleStep(series);
        return Array.from({ length: max / step + 1 }, (_, index) => max - index * step);
    }

    private chartScaleStep(series: OverviewData['series']): number {
        const max = Math.max(0, ...series.map(point => point.resolvedOnTime + point.resolvedOverdue));
        return Math.max(5, Math.ceil(max / 25) * 5);
    }

    axisPosition(index: number, count: number): number {
        return count <= 1 ? 0 : index / (count - 1) * 100;
    }

    chartColumns(count: number): string {
        return `repeat(${count}, minmax(32px, 1fr))`;
    }

    barHeight(value: number, series: OverviewData['series']): number {
        return value / this.chartScaleMax(series) * 180;
    }

    chartTooltip(point: OverviewData['series'][number]): string {
        const total = point.resolvedOnTime + point.resolvedOverdue;
        const percent = total === 0 ? 0 : Math.round(point.resolvedOverdue / total * 100);
        const dateRange = point.date === point.endDate
            ? this.fullChartDate(point.date)
            : `${this.fullChartDate(point.date)} — ${this.fullChartDate(point.endDate)}`;
        return `${dateRange}\nРешено: ${total}\nВ срок: ${point.resolvedOnTime} (${100 - percent}%)\nПросрочено SLA: ${point.resolvedOverdue} (${percent}%)`;
    }

    chartDate(point: OverviewData['series'][number]): string {
        const date = new Date(`${point.date}T12:00:00`);
        if (this.periodDays === 90)
            return new Intl.DateTimeFormat('ru-RU', { month: 'short' }).format(date);
        if (this.periodDays === 30)
            return `${date.getDate()}–${new Date(`${point.endDate}T12:00:00`).getDate()}`;
        return new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'short' }).format(date);
    }

    private fullChartDate(value: string): string {
        return new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'long', year: 'numeric' })
            .format(new Date(`${value}T12:00:00`));
    }

    slaRemaining(deadline: string | null, overdue: boolean): string {
        if (overdue) return 'Просрочено';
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
        const timeZoneId = Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC';
        this.overviewRequest = this.workspace.getOverview(this.periodDays, timeZoneId).subscribe({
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