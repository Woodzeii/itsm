import { CommonModule } from '@angular/common';
import { ChangeDetectorRef, Component, OnInit, ViewChild, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AuthService } from '../../core/auth/auth.service';
import { WorkspaceService } from '../../core/workspace/workspace.service';
import { escalationLabels, PortalSlaVisibility, PortalTicketRequest, Ticket, TicketAttachment, TicketFormDefinition, PortalTicketType } from '../../core/workspace/workspace.models';
import { HttpWorkspaceApiService } from '../../core/workspace/http-workspace-api.service';
import { downloadTicketAttachment as saveTicketAttachment } from '../../core/workspace/download-ticket-attachment';
import { DynamicTicketFormComponent } from '../../shared/dynamic-ticket-form/dynamic-ticket-form';

@Component({
    selector: 'app-self-service-portal',
    standalone: true,
    imports: [CommonModule, FormsModule, DynamicTicketFormComponent],
    template: `
    <section class="portal">
      <header class="portal-head"><div><p>ITSM NC · Портал самообслуживания</p><h1>{{ view === 'detail' && active ? 'Заявка ' + ticketLabel(active) : view === 'create' ? 'Новая заявка' : 'Мои заявки' }}</h1></div><div class="account"><span>{{ loginInitial }}</span>{{ login }}</div></header>
      @if (error) { <p class="feedback error">{{ error }}</p> }
      @if (notice) { <p class="feedback success">{{ notice }}</p> }

      @if (view === 'list') {
        <div class="portal-toolbar"><div><h2>Мои заявки</h2><p>Здесь отображаются только ваши обращения</p></div><button class="primary" type="button" (click)="openCreate()">＋ Создать заявку</button></div>
        <section class="ticket-list">
          @for (ticket of tickets; track ticket.id) {
            <button class="ticket-row" type="button" (click)="openTicket(ticket)"><span class="ticket-id">{{ ticketLabel(ticket) }}</span><span class="ticket-summary"><strong>{{ ticket.title }}</strong><small>{{ ticket.type }} · {{ formatPortalDate(ticket.createdAt || ticket.createdOn) }}</small></span><span class="status">{{ ticket.status }}</span><span class="priority">{{ ticket.priority }}</span><span class="open" aria-hidden="true">→</span></button>
          }
          @if (!tickets.length) { <p class="empty">У вас пока нет заявок.</p> }
        </section>
      }

      @if (view === 'create') {
        <section class="form-page">
          <button class="back" type="button" (click)="backToList()">← Мои заявки</button>
          <form class="request-form" (ngSubmit)="submitTicket()">
            <div class="form-title"><p>Новая заявка</p><h2>Опишите, что случилось</h2></div>
            @if (isLoadingTypes) { <p class="empty wide">Загружаем доступные типы заявок...</p> }
            @else if (!portalTypes.length) { <p class="feedback error wide">Нет доступных типов заявок.</p> }
            <label>Тип заявки<select name="ticketType" required [(ngModel)]="typeId" (ngModelChange)="loadForm($event)"><option value="">Выберите тип заявки</option>@for (type of portalTypes; track type.id) { <option [value]="type.id">{{ type.name }}</option> }</select></label>
            @if (formLoading) { <p class="empty wide">Загружаем схему формы...</p> }
            @else if (selectedForm) { <app-dynamic-ticket-form class="wide" [definition]="selectedForm" [criticalities]="criticalities" [defaultPriority]="priority" [requesterAssetSelection]="true" (validityChange)="dynamicFormValid = $event" /> }
            <footer class="form-footer"><button class="primary" type="submit" [disabled]="isSubmitting || formLoading || !selectedForm || !dynamicFormValid">Отправить заявку</button><button class="quiet" type="button" (click)="view = 'list'">Отмена</button></footer>
          </form>
        </section>
      }

      @if (view === 'detail' && active) {
        <section class="detail-page">
          <button class="back" type="button" (click)="backToList()">← Мои заявки</button>
          <div class="detail-grid"><article class="detail-main">
            <div class="ticket-header"><div><p>{{ active.type }} · {{ formatPortalDate(active.createdAt || active.createdOn) }}</p><h2>{{ active.title }}</h2></div><span class="status">{{ active.status }}</span></div>
            @if (active.escalationState) { <p>Эскалация · {{ escalationLabels[active.escalationState] }}</p> }
            <div class="ticket-meta"><span>Критичность <strong>{{ active.priority }}</strong></span><span>Исполнитель <strong>{{ active.assignee || 'Назначается' }}</strong></span></div>
            @if (activeFormDefinition && fieldsForTicket(active).length) { <section class="ticket-form-values"><h3>Поля формы</h3>@for (field of fieldsForTicket(active); track field.id) { <div><small>{{ field.name }}</small><strong>{{ field.value }}</strong></div> }</section> }
            @if (portalSlaVisibility?.showReactionTime) { <p class="sla-line">Время реакции: <strong>{{ active.reactionSla || 'ожидается' }}</strong></p> }
            @if (portalSlaVisibility?.showResolutionTime) { <p class="sla-line">Время решения: <strong>{{ active.resolutionSla || active.slaRemaining }}</strong></p> }
            <section class="conversation"><h3>Переписка</h3>@if (loadingComments) { <p class="empty">Загрузка сообщений...</p> }@for (comment of publicComments; track comment.id) { <article><strong>{{ comment.author }}</strong><p>{{ comment.message }}</p><small>{{ formatPortalDate(comment.createdAt) }}</small>@if (comment.attachmentRecords?.length) { @for (attachment of comment.attachmentRecords; track attachment.id) { <button class="attachment" type="button" (click)="downloadAttachment(attachment)">📎 {{ attachment.fileName }}</button> } }@else { @for (file of comment.attachments; track file) { <span class="attachment">📎 {{ file }}</span> } }</article> }
              <form (ngSubmit)="sendComment()"><textarea name="reply" [(ngModel)]="reply" placeholder="Напишите сообщение" required></textarea><label class="file-label">Прикрепить файлы<input type="file" multiple (change)="pickCommentFiles($event)" /></label><button class="primary" type="submit" [disabled]="isSendingComment || !reply.trim()">Отправить сообщение</button></form>
            </section>
          </article>
          <aside class="actions-panel"><h3>Действия</h3>
            @if (active.status === 'Проверка') { <p>Исполнитель завершил работу. Проверьте результат.</p><button class="primary full" type="button" [disabled]="isReviewing" (click)="review(true)">{{ isReviewing ? 'Сохранение…' : 'Закрыть заявку' }}</button><button class="outline full" type="button" [disabled]="isReviewing" (click)="review(false)">Вернуть на доработку</button> }
            @if (active.status !== 'Закрыта' && active.escalationState !== 'Pending') { <button class="outline full" type="button" [disabled]="isEscalating" (click)="escalate()">{{ isEscalating ? 'Отправка…' : 'Повысить критичность и эскалировать' }}</button> }
            @if (active.status === 'Закрыта') { <p>Заявка закрыта. Повторное открытие не предусмотрено.</p> }
          </aside></div>
        </section>
      }
    </section>
  `,
    styles: [`
      :host { display:block; min-height:100%; color:var(--app-text); background:var(--app-bg); }
      .portal { max-width:1160px; margin:auto; padding:26px 28px 40px; }
      .portal-head { display:flex; align-items:center; justify-content:space-between; min-height:60px; margin-bottom:28px; padding-bottom:15px; border-bottom:1px solid var(--app-border); }
      .portal-head p,.ticket-header p { margin:0 0 5px; color:#778392; font-size:10px; } h1 { margin:0; font-size:20px; } h2 { margin:0; font-size:17px; } h3 { margin:0 0 13px; font-size:13px; }
      .account { display:flex; align-items:center; gap:8px; color:var(--app-muted-strong); font-size:11px; } .account span { width:29px; height:29px; display:grid; place-items:center; border-radius:50%; background:var(--app-selected); color:var(--app-primary); font-weight:700; }
      .portal-toolbar { display:flex; align-items:end; justify-content:space-between; gap:15px; margin-bottom:14px; background:transparent; } .portal-toolbar h2 { font-size:15px; } .portal-toolbar p { margin:5px 0 0; color:var(--app-muted-strong); font-size:10px; }
      button,input,select,textarea { font:inherit; } .primary,.quiet,.outline { min-height:36px; padding:0 13px; border:0; border-radius:5px; cursor:pointer; font-size:10px; font-weight:650; }
      .primary { background:#2563eb; color:#fff; } .quiet { background:#edf0f4; color:#5d6875; } .outline { border:1px solid #dfe5ed; background:#fff; color:#4f5d6e; }
      .ticket-list { overflow:hidden; border:1px solid var(--app-border); border-radius:8px; background:var(--app-surface); }
      .ticket-row { width:100%; min-height:68px; display:flex; align-items:center; gap:17px; padding:12px 16px; border:0; border-bottom:1px solid var(--app-divider); background:var(--app-surface); text-align:left; cursor:pointer; }
      .ticket-row:hover,.ticket-row:focus-visible { background:var(--app-hover); } .ticket-id { color:var(--app-primary); font-size:10px; font-weight:700; }
      .ticket-summary { min-width:0; flex:1; } .ticket-summary strong,.ticket-summary small { display:block; overflow:hidden; text-overflow:ellipsis; white-space:nowrap; }
      .ticket-summary strong { color:var(--app-text); font-size:11px; } .ticket-summary small { margin-top:5px; color:var(--app-muted-strong); font-size:9px; }
      .status,.priority { padding:5px 7px; border-radius:4px; background:#eff4fc; color:#3a69a5; font-size:9px; white-space:nowrap; }
      .priority { background:#f2f3f5; color:#697586; } .open { color:#3475d1; } .empty { padding:28px; color:#8993a1; font-size:11px; }
      .form-page,.detail-page { max-width:900px; margin:auto; } .back { margin-bottom:14px; padding:5px 0; border:0; background:none; color:#3475d1; font-size:10px; cursor:pointer; }
      .request-form,.detail-main,.actions-panel { padding:23px; border:1px solid #e2e7ed; border-radius:8px; background:#fff; }
      .request-form { display:grid; grid-template-columns:1fr 1fr; gap:16px; } .form-title,.wide,.form-footer { grid-column:1/-1; }
      .form-title { padding-bottom:13px; border-bottom:1px solid #edf0f4; } .form-title p { margin:0 0 5px; color:#7c8794; font-size:10px; }
      label { display:grid; gap:7px; color:#566171; font-size:10px; font-weight:600; } label small { color:#8792a0; font-weight:400; line-height:1.4; }
      input:not([type=checkbox]):not([type=file]),select,textarea { width:100%; min-height:38px; box-sizing:border-box; padding:8px 10px; border:1px solid #dce2e9; border-radius:5px; background:#fff; color:#394352; font-size:11px; font-weight:400; }
      textarea { min-height:100px; resize:vertical; } .required { color:#c84c4c; } .check { display:flex; gap:7px; align-items:center; font-size:10px; }
      .form-footer { display:flex; gap:8px; padding-top:15px; border-top:1px solid #edf0f4; }
      .detail-grid { display:grid; grid-template-columns:minmax(0,1fr) 230px; align-items:start; gap:14px; }
      .ticket-header { display:flex; justify-content:space-between; gap:12px; align-items:flex-start; } .ticket-header h2 { line-height:1.45; }
      .ticket-meta { display:flex; gap:20px; margin:17px 0; padding:12px 0; border-top:1px solid #edf0f4; border-bottom:1px solid #edf0f4; color:#7e8997; font-size:10px; }
      .ticket-meta strong { display:block; margin-top:4px; color:#414c5a; } .sla-line { color:#667281; font-size:10px; }
      .conversation { margin-top:20px; } .conversation article { margin:9px 0; padding:11px; border-radius:6px; background:#f4f7fb; }
      .conversation article strong { font-size:10px; } .conversation article p { margin:5px 0; color:#586575; font-size:11px; white-space:pre-wrap; }
      .conversation article small { color:#929baa; font-size:9px; } .attachment { display:block; margin-top:4px; padding:0; border:0; background:none; color:#3475d1; font-size:9px; text-align:left; cursor:pointer; }
      .conversation form { display:grid; gap:9px; margin-top:15px; } .conversation textarea { min-height:75px; }
      .file-label { font-weight:400; } .file-label input { font-size:9px; }
      .actions-panel p { color:#7b8694; font-size:10px; line-height:1.5; } .actions-panel button { margin-top:8px; }
      .full { width:100%; } .feedback { padding:10px 12px; border-radius:5px; font-size:10px; } .error { color:#a93232; background:#fff0ef; } .success { color:#176f52; background:#eaf7f1; }
      @media(max-width:720px) { .portal { padding:18px 13px 30px; } .ticket-row { align-items:flex-start; flex-wrap:wrap; gap:8px 12px; } .ticket-summary { flex-basis:calc(100% - 100px); } .ticket-row .status { margin-left:auto; } .request-form { grid-template-columns:1fr; padding:16px; } .form-title,.wide,.form-footer { grid-column:auto; } .detail-grid { grid-template-columns:1fr; } .ticket-meta { flex-wrap:wrap; } .portal-toolbar { align-items:flex-start; flex-direction:column; } }
    `],
})
export class SelfServicePortalComponent implements OnInit {
    readonly escalationLabels = escalationLabels;
    @ViewChild(DynamicTicketFormComponent) dynamicForm?: DynamicTicketFormComponent;
    private readonly workspace = inject(WorkspaceService);
    private readonly portalApi = inject(HttpWorkspaceApiService);
    private readonly chatApi = inject(HttpWorkspaceApiService);
    private readonly auth = inject(AuthService);
    private readonly changeDetector = inject(ChangeDetectorRef);

    readonly criticalities = ['Низкий', 'Средний', 'Высокий'];
    view: 'list' | 'create' | 'detail' = 'list';
    tickets: Ticket[] = [];
    active: Ticket | null = null;
    activeFormDefinition: TicketFormDefinition | null = null;
    ticketTypes: PortalTicketType[] = [];
    portalSlaVisibility: PortalSlaVisibility | null = null;
    typeId = '';
    priority = '';
    selectedForm: TicketFormDefinition | null = null;
    formLoading = false;
    dynamicFormValid = false;
    commentFiles: File[] = [];
    reply = '';
    error = '';
    notice = '';
    isSubmitting = false;
    isLoadingTypes = true;
    loadingComments = false;
    isSendingComment = false;
    isEscalating = false;
    isReviewing = false;
    private commentFileInput?: HTMLInputElement;
    private formRequestVersion = 0;

    get login(): string { return this.auth.getLogin() || 'Пользователь портала'; }
    get loginInitial(): string { return this.login.charAt(0).toLocaleUpperCase(); }
    get portalTypes(): PortalTicketType[] { return this.ticketTypes; }
    get selectedRepairType(): boolean {
        return this.ticketTypes.some(type => type.id === Number(this.typeId) && type.repair);
    }
    get publicComments() { return (this.active?.comments ?? []).filter(comment => !comment.internal); }
    private readonly dateFormatter = new Intl.DateTimeFormat('ru-RU', {
        day: '2-digit', month: '2-digit', year: 'numeric',
        hour: '2-digit', minute: '2-digit', hourCycle: 'h23',
    });

    ticketLabel(ticket: Ticket): string {
        return ticket.ticketNumber?.trim() || 'Без номера';
    }

    formatPortalDate(value?: string): string {
        if (!value) return 'Дата не указана';
        const date = new Date(value);
        return Number.isNaN(date.getTime()) ? 'Дата не указана' : this.dateFormatter.format(date);
    }

    backToList(): void {
        this.view = 'list';
        this.active = null;
        this.activeFormDefinition = null;
        this.loadingComments = false;
        this.error = '';
        this.notice = '';
        this.changeDetector.markForCheck();
    }
    ngOnInit(): void {
        this.portalApi.getPortalTickets().subscribe({
            next: tickets => { this.tickets = tickets; this.changeDetector.markForCheck(); },
            error: err => { this.error = err.message; this.changeDetector.markForCheck(); },
        });
        this.portalApi.getPortalTicketTypes().subscribe({
            next: types => {
                this.ticketTypes = types;
                this.typeId = String(types[0]?.id ?? '');
                this.isLoadingTypes = false;
                if (this.view === 'create' && this.typeId) this.loadForm(this.typeId);
                this.changeDetector.markForCheck();
            },
            error: err => {
                this.error = err.message;
                this.isLoadingTypes = false;
                this.changeDetector.markForCheck();
            },
        });
        this.priority = 'Средний';
        this.portalApi.getPortalSlaVisibility().subscribe({
            next: visibility => { this.portalSlaVisibility = visibility; this.changeDetector.markForCheck(); },
            error: err => { this.error = this.apiError(err, 'Не удалось загрузить видимость SLA.'); this.changeDetector.markForCheck(); },
        });
    }

    openCreate(): void {
        this.resetForm();
        this.view = 'create';
        this.loadForm(this.typeId);
    }
    resetForm(): void {
        this.priority = 'Средний';
        this.error = '';
        this.dynamicFormValid = false;
    }
    loadForm(ticketTypeId: string): void {
        this.selectedForm = null;
        this.dynamicFormValid = false;
        const requestVersion = ++this.formRequestVersion;
        if (!ticketTypeId) {
            this.formLoading = false;
            return;
        }

        this.formLoading = true;
        this.portalApi.getFormTemplate(ticketTypeId).subscribe({
            next: form => {
                if (requestVersion !== this.formRequestVersion) return;
                this.selectedForm = form;
                this.formLoading = false;
                this.changeDetector.markForCheck();
            },
            error: err => {
                if (requestVersion !== this.formRequestVersion) return;
                this.formLoading = false;
                this.error = err?.error?.detail ?? err.message ?? 'Не удалось загрузить схему формы.';
                this.changeDetector.markForCheck();
            },
        });
    }
    openTicket(ticket: Ticket): void {
        this.active = { ...ticket, comments: [] };
        this.activeFormDefinition = null;
        this.view = 'detail';
        this.loadingComments = true;
        if (ticket.typeId) {
            this.portalApi.getFormTemplate(String(ticket.typeId)).subscribe({
                next: form => {
                    if (this.active?.id !== ticket.id) return;
                    this.activeFormDefinition = form;
                    this.changeDetector.markForCheck();
                },
                error: err => {
                    if (this.active?.id !== ticket.id) return;
                    this.error = err?.error?.detail ?? err.message ?? 'Не удалось загрузить схему полей заявки.';
                    this.changeDetector.markForCheck();
                },
            });
        }
        this.chatApi.getTicketComments(ticket.id).subscribe({
            next: comments => {
                if (this.active?.id !== ticket.id) return;
                this.active.comments = comments;
                this.loadingComments = false;
                this.changeDetector.markForCheck();
            },
            error: err => {
                if (this.active?.id !== ticket.id) return;
                this.error = err.message;
                this.loadingComments = false;
                this.changeDetector.markForCheck();
            },
        });
    }

    fieldsForTicket(ticket: Ticket): { id: string; name: string; value: string }[] {
        return (this.activeFormDefinition?.fields ?? [])
            .filter(field => field.visibleToRequester && !field.immutable && ticket.fields && Object.hasOwn(ticket.fields, field.id))
            .map(field => ({ id: field.id, name: field.name, value: String(ticket.fields![field.id] ?? '') }));
    }
    pickCommentFiles(event: Event): void {
        this.commentFileInput = event.target as HTMLInputElement;
        this.commentFiles = Array.from(this.commentFileInput.files ?? []);
    }
    downloadAttachment(attachment: TicketAttachment): void {
        if (!this.active) return;
        this.chatApi.downloadTicketAttachment(this.active.id, attachment).subscribe({
            next: blob => saveTicketAttachment(blob, attachment.fileName),
            error: err => { this.error = err.message; this.changeDetector.markForCheck(); },
        });
    }

    submitTicket(): void {
        const typeId = Number(this.typeId);
        if (!Number.isInteger(typeId) || typeId < 1) {
            this.error = 'Выберите тип заявки.';
            return;
        }
        const formData = this.dynamicForm?.getSubmission();
        if (!formData || !this.selectedForm) {
            this.error = 'Заполните обязательные поля формы.';
            this.dynamicForm?.validate();
            return;
        }
        const request: PortalTicketRequest = {
            title: formData.title.trim(),
            description: formData.description.trim(),
            requester: this.login,
            type: this.portalTypes.find(type => type.id === typeId)?.name ?? '',
            typeId,
            priority: formData.priority,
            fields: formData.fields,
            ...(formData.assetId ? { assetId: formData.assetId } : {}),
        };
        this.isSubmitting = true;
        this.portalApi.createPortalTicket(request).subscribe({
            next: ticket => {
                if (!formData.files.length) {
                    this.finishCreatedTicket(ticket);
                    return;
                }
                this.portalApi.addPortalComment(ticket.id, 'Вложения из формы заявки', formData.files).subscribe({
                    next: () => this.finishCreatedTicket(ticket),
                    error: err => this.finishCreatedTicket(ticket, err),
                });
            },
            error: err => {
                this.error = err?.error?.detail ?? err.message;
                this.isSubmitting = false;
                this.changeDetector.markForCheck();
            },
        });
    }

    private finishCreatedTicket(ticket: Ticket, attachmentError?: { error?: { detail?: string }; message?: string }): void {
        this.tickets = [ticket, ...this.tickets];
        this.view = 'detail';
        this.notice = ticket.ticketNumber ? `Заявка ${ticket.ticketNumber} зарегистрирована.` : 'Заявка зарегистрирована.';
        this.openTicket(ticket);
        this.isSubmitting = false;
        if (attachmentError) {
            const detail = attachmentError.error?.detail ?? attachmentError.message ?? 'неизвестная ошибка';
            this.error = `Заявка создана, но вложения из формы не прикреплены: ${detail}`;
        }
        this.changeDetector.markForCheck();
    }

    sendComment(): void {
        if (!this.active || !this.reply.trim() || this.isSendingComment) return;
        const ticketId = this.active.id;
        this.isSendingComment = true;
        this.chatApi.addPortalComment(ticketId, this.reply.trim(), this.commentFiles).subscribe({
            next: comment => {
                if (this.active?.id === ticketId) {
                    this.active.comments = [...(this.active.comments ?? []), comment];
                    this.reply = '';
                    this.commentFiles = [];
                    if (this.commentFileInput) this.commentFileInput.value = '';
                }
                this.isSendingComment = false;
                this.changeDetector.markForCheck();
            },
            error: err => {
                this.error = err.message;
                this.isSendingComment = false;
                this.changeDetector.markForCheck();
            },
        });
    }

    review(accepted: boolean): void {
        if (!this.active || this.active.status !== 'Проверка' || this.isReviewing) return;
        const ticketId = this.active.ticketNumber || this.active.id;
        const comment = !accepted ? this.reply.trim() : '';
        this.isReviewing = true;
        this.error = '';
        this.notice = '';
        this.workspace.reviewPortalTicket(ticketId, accepted, comment || undefined).subscribe({
            next: ticket => {
                this.active = { ...ticket, comments: this.active?.comments ?? [] };
                this.tickets = this.tickets.map(item => item.id === ticket.id ? ticket : item);
                if (!accepted && comment) this.reply = '';
                this.notice = accepted ? 'Заявка закрыта.' : 'Заявка возвращена в работу.';
                this.isReviewing = false;
                this.changeDetector.markForCheck();
            },
            error: err => {
                this.error = this.apiError(err, 'Не удалось проверить заявку.');
                this.isReviewing = false;
                this.changeDetector.markForCheck();
            },
        });
    }

    escalate(): void {
        if (!this.active || this.isEscalating || this.active.status === 'Закрыта' || this.active.escalationState === 'Pending') return;
        const ticketRef = this.active.ticketNumber || this.active.id;
        this.isEscalating = true;
        this.error = '';
        this.notice = '';
        this.workspace.escalateTicket(ticketRef, 'Автор заявки').subscribe({
            next: () => {
                this.notice = 'Эскалация успешно запущена.';
                this.portalApi.getPortalTickets().subscribe({
                    next: tickets => {
                        this.tickets = tickets;
                        const updated = tickets.find(ticket => ticket.id === this.active?.id);
                        if (updated) this.active = { ...updated, comments: this.active?.comments ?? [] };
                        this.isEscalating = false;
                        this.changeDetector.markForCheck();
                    },
                    error: err => {
                        this.error = this.apiError(err, 'Эскалация запущена, но не удалось обновить данные заявки.');
                        this.isEscalating = false;
                        this.changeDetector.markForCheck();
                    },
                });
            },
            error: err => {
                this.error = this.apiError(err, 'Не удалось эскалировать заявку.');
                this.isEscalating = false;
                this.changeDetector.markForCheck();
            },
        });
    }

    private apiError(error: unknown, fallback: string): string {
        const value = error as { error?: { detail?: string; title?: string; message?: string }; message?: string } | null;
        return value?.error?.detail ?? value?.error?.title ?? value?.error?.message ?? value?.message ?? fallback;
    }
}
