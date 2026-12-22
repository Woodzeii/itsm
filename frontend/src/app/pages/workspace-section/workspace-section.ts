import { CommonModule } from '@angular/common';
import { ChangeDetectorRef, Component, OnDestroy, OnInit, inject } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { WorkspaceService } from '../../core/workspace/workspace.service';
import { Escalation } from '../../core/workspace/workspace.models';

const ESCALATION_REFRESH_INTERVAL_MS = 10_000;

@Component({
    selector: 'app-workspace-section',
    standalone: true,
    imports: [CommonModule, FormsModule, RouterLink],
    template: `
    <section class="page">
      <header class="page-heading">
        <div><p class="eyebrow">Service Desk / SLA</p><h1>Эскалации</h1></div>
      </header>

      @if (error) { <p class="toast error" role="alert">{{ error }}</p> }
      @if (success) { <p class="toast success" role="status">{{ success }}</p> }
      <section class="panel"><header class="panel-header"><div><h2>Активные эскалации</h2><p>Заявки, требующие внимания руководителя</p></div><span class="count">{{ escalations.length }}</span></header>
          <div class="tools"><label class="search">⌕<input type="search" [(ngModel)]="query" placeholder="Номер, тема или тип заявки" /></label><select aria-label="Фильтр по критичности" [(ngModel)]="selectedPriority"><option value="">Все уровни критичности</option>@for (priority of escalationPriorities; track priority) { <option [value]="priority">{{ priority }}</option> }</select></div>
          <div class="escalation-list">@for (item of filteredEscalations; track item.escalationId) {
            <article class="escalation">
              <span class="alert-icon" aria-hidden="true">!</span>
              <div class="escalation-copy">
                <strong>{{ item.ticketNumber }} <span>{{ item.title }}</span></strong>
                <small>{{ item.ticketTypeName }} · {{ item.statusName }} · {{ item.assigneeName || 'Исполнитель не назначен' }}</small>
                <small>{{ item.reason === 'OnManual' ? item.initiatorName : 'Нарушение SLA' }} · {{ item.escalatedAt | date:'dd.MM.yyyy, HH:mm' }}</small>
              </div>
              <span class="tag" [class.critical]="item.isMaximumCriticality">{{ item.criticalityName || 'Не указана' }}</span>
              @if (canDecide(item)) {
                @if (canReassign) {
                <select aria-label="Исполнитель при принятии под контроль" [(ngModel)]="assignments[item.escalationId]" [disabled]="acceptingEscalationId !== null">
                  <option [ngValue]="undefined">Сохранить исполнителя</option>
                  <option [ngValue]="userId">Взять на себя</option>
                  @for (agent of agents; track agent.id) {
                    @if (agent.id !== userId) { <option [ngValue]="agent.id">{{ agent.name }}</option> }
                  }
                </select>
                }
                <button class="accept-button" type="button" [disabled]="acceptingEscalationId !== null" (click)="acceptEscalation(item,$event)">
                  {{ acceptingEscalationId === item.escalationId ? 'Обработка...' : 'Принять под контроль' }}
                </button>
              }
            @if (canReject(item)) {
              <button type="button" class="reject-button" [disabled]="acceptingEscalationId !== null"
                (click)="rejectingId = item.escalationId; rejectionReason = ''">Отклонить</button>
            }
            <a routerLink="/tickets" [queryParams]="{ q: item.ticketNumber }">Заявка <span aria-hidden="true">→</span></a></article>
            @if (rejectingId === item.escalationId && canReject(item)) {
              <form class="rejection" (ngSubmit)="rejectEscalation(item)">
                <label>Причина отклонения эскалации по заявке {{ item.ticketNumber }}
                  <textarea name="reason" [(ngModel)]="rejectionReason" [ngModelOptions]="{ standalone: true }" required maxlength="1000" rows="3"></textarea>
                </label>
                <button type="submit" class="reject-button" [disabled]="!rejectionReason.trim() || acceptingEscalationId !== null">Подтвердить отклонение</button>
                <button type="button" (click)="rejectingId = null" [disabled]="acceptingEscalationId !== null">Отмена</button>
              </form>
            }
          } @if (!filteredEscalations.length) { <p class="empty">Эскалации не найдены</p> }</div>
        </section>

      @if (loading) { <p class="notice">Загрузка данных...</p> }
    </section>
  `,
    styles: [`
      :host { display:block; color:#202734; }
      .page { max-width:1440px; margin:auto; padding:28px 32px 40px; }
      .page-heading,.panel-header { display:flex; align-items:center; justify-content:space-between; gap:16px; }
      .page-heading { margin-bottom:22px; } .eyebrow { margin:0 0 5px; color:#8b95a3; font-size:11px; }
      h1 { margin:0; font-size:24px; } h2 { margin:0; font-size:14px; }
      .panel { overflow:hidden; border:1px solid #e3e7ed; border-radius:8px; background:#fff; }
      .panel-header { min-height:70px; padding:15px 18px; border-bottom:1px solid #edf0f4; }
      .panel-header p { margin:4px 0 0; color:#929baa; font-size:11px; }
      .tools input,.tools select { height:36px; min-width:0; padding:0 10px; border:1px solid #dfe4eb; border-radius:5px; background:#fff; color:#394252; font:inherit; font-size:11px; }
      .tools { display:flex; gap:10px; padding:12px 16px; border-bottom:1px solid #edf0f4; }
      .search { min-width:0; height:36px; flex:1; display:flex; align-items:center; gap:8px; padding:0 10px; border:1px solid #dfe4eb; border-radius:5px; background:#f8f9fb; color:#8390a0; font-size:19px; }
      .search input { width:100%; padding:0; border:0; outline:0; background:transparent; }
      .tools select { min-width:145px; }
      .table-scroll { overflow-x:auto; }
      .tag { display:inline-flex; padding:4px 7px; border-radius:4px; background:#f1f3f6; color:#687385; font-size:10px; white-space:nowrap; }
      .tag.critical { background:#fff0f0; color:#c84c4c; } .tag.high { background:#fff2e8; color:#c66c30; } .tag.attention { background:#fff7e8; color:#a97a18; }
      .empty,.notice { padding:16px; color:#778291; font-size:12px; } .error { color:#a93232; background:#fff2f1; } .success { color:#176f52; background:#edf8f2; }
      .toast { position:fixed; z-index:1000; top:20px; right:24px; max-width:min(420px,calc(100vw - 48px)); margin:0; padding:12px 16px; border:1px solid #e3e7ed; border-radius:7px; box-shadow:0 6px 24px #20273424; font-size:12px; }
      .escalation > a { color:#3475d1; font-size:10px; font-weight:600; text-decoration:none; white-space:nowrap; }
      .count { display:grid; min-width:27px; height:27px; place-items:center; border-radius:5px; background:#fff0f0; color:#be4545; font-size:11px; font-weight:700; }
      .escalation-list { padding:4px 16px; }
      .escalation select { max-width:180px; padding:6px; border:1px solid #dfe4eb; border-radius:4px; font-size:11px; }
      .escalation { display:flex; flex-wrap:wrap; padding:10px 0; align-items:center; gap:13px; min-height:70px; border-bottom:1px solid #f0f2f5; }
      .escalation:last-child { border-bottom:0; }
      .alert-icon { width:30px; height:30px; flex:0 0 30px; display:grid; place-items:center; border-radius:6px; background:#fff0f0; color:#c84c4c; font-weight:700; }
      .escalation-copy { min-width:0; flex:1 1 240px; overflow-wrap:anywhere; } .escalation-copy strong { color:#3270cb; font-size:10px; }
      .escalation-copy strong span { margin-left:7px; color:#394252; font-weight:600; }
      .escalation-copy small { display:block; margin-top:5px; color:#939dab; font-size:10px; }
      .accept-button { padding:6px 9px; border:1px solid var(--app-success-border); border-radius:4px; background:var(--app-success-bg); color:var(--app-success-text); font-size:10px; cursor:pointer; white-space:nowrap; }
      .rejection { padding:14px 0; font-size:12px; }
      .rejection textarea { display:block; box-sizing:border-box; width:100%; margin:8px 0; padding:8px; border:1px solid #c8d3e2; border-radius:5px; font:inherit; }
      .rejection button,.reject-button { padding:6px 9px; border:1px solid var(--app-border); background:var(--app-surface-2); color:var(--app-text); border-radius:4px; cursor:pointer; font-size:11px; }
      .reject-button,.rejection .reject-button { margin-right:6px; color:var(--app-error-text); border-color:var(--app-error-border); background:var(--app-error-bg); }
      .reject-button:disabled,.accept-button:disabled { opacity:.6; cursor:wait; }
      @media(max-width:560px) { .page-heading { align-items:flex-start; flex-direction:column; } .tools { flex-direction:column; } .tools select { width:100%; } .escalation { align-items:flex-start; flex-wrap:wrap; padding:12px 0; } .escalation-copy { flex-basis:calc(100% - 50px); } .escalation > a { margin-left:auto; } }
    `],
})
export class WorkspaceSectionComponent implements OnInit, OnDestroy {
    private readonly workspace = inject(WorkspaceService);
    private readonly auth = inject(AuthService);
    private readonly changeDetector = inject(ChangeDetectorRef);
    private toastTimer: ReturnType<typeof setTimeout> | null = null;
    private refreshTimer: ReturnType<typeof setInterval> | null = null;
    private loadingEscalations = false;
    private readonly acceptedEscalationIds = new Set<number>();

    escalations: Escalation[] = [];
    query = '';
    selectedPriority = '';
    loading = true;
    error = '';
    success = '';
    userId: number | null = null;
    agents: { id: number; name: string }[] = [];
    assignments: Record<number, number | undefined> = {};

    private restrictions: string[] = [];

    get canReassign(): boolean {
      return !this.restrictions.includes('assign.' + this.auth.getRole());
    }

    canDecide(item: Escalation, action = 'accept'): boolean {
      if (this.restrictions.includes(action + '.' + this.auth.getRole())) return false;
      if (!this.userId) return false;
      if (this.auth.isAdmin()) return item.isMaximumCriticality === true;
      return this.auth.getRole() === 'manager' && item.managerUserId === this.userId;
    }

    canReject(item: Escalation): boolean {
      return this.canDecide(item, 'reject') && item.reason === 'OnManual';
    }
    rejectingId: number | null = null;
    rejectionReason = '';
    acceptingEscalationId: number | null = null;

    get escalationPriorities(): string[] {
      return [...new Set(this.escalations
        .map(item => item.criticalityName)
        .filter((priority): priority is string => !!priority))];
    }
    get filteredEscalations(): Escalation[] {
        const query = this.query.trim().toLocaleLowerCase();
        return this.escalations.filter(item => {
          const matchesPriority = !this.selectedPriority || item.criticalityName === this.selectedPriority;
          const searchable = `${item.ticketNumber} ${item.ticketId} ${item.title} ${item.ticketTypeName} ${item.assigneeName ?? ''} ${item.initiatorName ?? ''}`.toLocaleLowerCase();
          return matchesPriority && (!query || searchable.includes(query));
        });
    }

    ngOnInit(): void {
      this.userId = this.auth.getUserId();
      if (this.auth.isAdmin() || this.auth.getRole() === 'manager') {
        this.workspace.getAdminSettings().subscribe({
          next: settings => {
            this.restrictions = settings.disabledDeskPermissions ?? [];
            this.changeDetector.markForCheck();
          },
          error: () => this.showFeedback('error', 'Не удалось получить права на эскалации.'),
        });
        this.workspace.getEscalationAssignees().subscribe({
          next: agents => { this.agents = agents; this.changeDetector.markForCheck(); },
          error: () => this.showFeedback('error', 'Не удалось загрузить список исполнителей.'),
        });
      }
      this.loadEscalations();
      this.refreshTimer = setInterval(
        () => this.loadEscalations(false),
        ESCALATION_REFRESH_INTERVAL_MS,
      );
    }

    ngOnDestroy(): void {
      if (this.toastTimer !== null) clearTimeout(this.toastTimer);
      if (this.refreshTimer !== null) clearInterval(this.refreshTimer);
    }

    acceptEscalation(item: Escalation, event: Event): void {
      event.stopPropagation();
      if (this.canDecide(item)) this.decide(item);
    }

    rejectEscalation(item: Escalation): void {
      const reason = this.rejectionReason.trim();
      if (this.canReject(item) && reason && this.rejectingId === item.escalationId) this.decide(item, reason);
    }

    private decide(item: Escalation, reason?: string): void {
      if (this.acceptingEscalationId !== null) return;

      this.clearFeedback();
      this.acceptingEscalationId = item.escalationId;
      const decision = reason
        ? this.workspace.rejectEscalation(item.ticketNumber, item.escalationId, reason)
        : this.workspace.acceptEscalation(item.ticketNumber, item.escalationId, this.canReassign ? this.assignments[item.escalationId] : undefined);
      decision.subscribe({
        next: () => {
          this.acceptedEscalationIds.add(item.escalationId);
          this.escalations = this.escalations.filter(escalation => escalation.escalationId !== item.escalationId);
          this.rejectingId = null;
          this.showFeedback('success', reason
            ? `Эскалация по заявке ${item.ticketNumber} отклонена.`
            : `Заявка ${item.ticketNumber} принята под контроль.`);
          this.acceptingEscalationId = null;
          this.changeDetector.markForCheck();
          this.loadEscalations(false);
        },
        error: error => {
          this.showFeedback('error', escalationErrorMessage(error));
          this.acceptingEscalationId = null;
          this.changeDetector.markForCheck();
        },
      });
    }

    private loadEscalations(showLoading = true): void {
      if (this.loadingEscalations) return;
      this.loadingEscalations = true;
      if (showLoading) this.loading = true;
      this.workspace.getEscalations().subscribe({
        next: value => {
          this.loadingEscalations = false;
          const currentIds = new Set(value.map(item => item.escalationId));
          for (const id of this.acceptedEscalationIds) {
            if (!currentIds.has(id)) this.acceptedEscalationIds.delete(id);
          }
          this.escalations = value.filter(item => !this.acceptedEscalationIds.has(item.escalationId));
          this.loading = false;
          this.changeDetector.markForCheck();
        },
        error: error => {
          this.loadingEscalations = false;
          this.showFeedback('error', escalationErrorMessage(error));
          this.loading = false;
          this.changeDetector.markForCheck();
        },
      });
    }

    private showFeedback(type: 'error' | 'success', message: string): void {
      this.clearFeedback();
      if (type === 'error') this.error = message;
      else this.success = message;
      this.toastTimer = setTimeout(() => {
        this.clearFeedback();
        this.changeDetector.markForCheck();
      }, 5000);
    }

    private clearFeedback(): void {
      if (this.toastTimer !== null) {
        clearTimeout(this.toastTimer);
        this.toastTimer = null;
      }
      this.error = '';
      this.success = '';
    }
}

function escalationErrorMessage(error: unknown): string {
  if (error instanceof HttpErrorResponse) {
    const body: unknown = error.error;
    if (typeof body === 'object' && body !== null) {
      if ('detail' in body && typeof body.detail === 'string') return body.detail;
      if ('title' in body && typeof body.title === 'string') return body.title;
    }
    return error.message || 'Не удалось выполнить действие с эскалацией.';
  }
  if (error instanceof Error) return error.message;
  return 'Не удалось выполнить действие с эскалацией.';
}
