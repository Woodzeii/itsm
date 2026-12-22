import { CommonModule } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectorRef, Component, ElementRef, HostListener, OnDestroy, OnInit, ViewChild, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { Subscription, interval } from 'rxjs';
import { AuthService } from '../../core/auth/auth.service';
import { WorkspaceService } from '../../core/workspace/workspace.service';
import { HttpWorkspaceApiService } from '../../core/workspace/http-workspace-api.service';
import { DictionaryApiService } from '../../core/dictionaries/dictionary.service';
import { DictionaryValueDto } from '../../core/dictionaries/dictionary.models';
import { downloadTicketAttachment as saveTicketAttachment } from '../../core/workspace/download-ticket-attachment';
import { escalationLabels, AdminSettings, PortalTicketRequest, PortalTicketType, RequesterOption, TicketAttachment, Ticket, TicketFormDefinition, TicketStatusTransitionOption, UserRecord } from '../../core/workspace/workspace.models';
import { DynamicTicketFormComponent } from '../../shared/dynamic-ticket-form/dynamic-ticket-form';
import { MultiSelectDropdownComponent, MultiSelectOption } from '../../shared/multi-select-dropdown/multi-select-dropdown';

type SlaTimerKind = 'reaction' | 'resolution';
type SlaTimerState = 'pending' | 'running' | 'paused' | 'completed' | 'breached';


@Component({
    selector: 'app-ticket-queue',
    standalone: true,
    imports: [CommonModule, FormsModule, RouterLink, DynamicTicketFormComponent, MultiSelectDropdownComponent],
    template: `
    <section class="page">
      <header class="heading"><div><p class="eyebrow">Service Desk / единая очередь</p><h1>Заявки</h1></div><div class="heading-actions"><button class="primary" type="button" (click)="openCreate()">+ Новая заявка</button><a class="secondary" routerLink="/admin/settings">Типы заявок и SLA</a></div></header>
      @if (error) { <p class="notice error">{{ error }}</p> }
      @if (notice) { <p class="notice success">{{ notice }}</p> }
      @if (showCreateForm) {
        <form class="panel create-form" (ngSubmit)="createTicket()">
          <div class="create-heading"><div><p class="eyebrow">Новая заявка</p><h2>Заполните основные данные</h2></div><button class="icon-button" type="button" aria-label="Закрыть форму" (click)="showCreateForm = false">×</button></div>
          @if (loadingTypes) { <p class="empty">Загружаем доступные типы заявок...</p> }
          @else {
            <label>Тип заявки<select name="newTicketType" required [(ngModel)]="newTicketTypeId" (ngModelChange)="loadCreateForm($event)"><option value="">Выберите тип заявки</option>@for (type of ticketTypes; track type.id) { <option [value]="type.id">{{ type.name }}</option> }</select></label>
            @if (canSelectRequester) {
              <fieldset class="requester-field">
                <legend>Заявитель</legend>
                <div class="requester-modes">
                  <label><input type="radio" name="requesterMode" value="self" [ngModel]="requesterMode" (ngModelChange)="setRequesterMode($event)" /> От своего имени</label>
                  <label><input type="radio" name="requesterMode" value="other" [ngModel]="requesterMode" (ngModelChange)="setRequesterMode($event)" /> От имени сотрудника</label>
                </div>
                @if (requesterMode === 'other') {
                  <label class="requester-search">Поиск сотрудника
                    <input type="search" name="requesterSearch" aria-label="Поиск заявителя по имени"
                      [(ngModel)]="requesterQuery" (ngModelChange)="onRequesterQueryChange($event)"
                      placeholder="Имя или подразделение" autocomplete="off" />
                  </label>
                  @if (loadingRequesters) { <small role="status">Загружаем сотрудников…</small> }
                  @else if (!filteredRequesters.length) { <small role="status">Сотрудники не найдены.</small> }
                  @else {
                    <div class="requester-results" aria-label="Сотрудники">
                      @for (requester of filteredRequesters; track requester.id) {
                        <button type="button" class="requester-option" [class.selected]="newTicketRequesterId === '' + requester.id"
                          [attr.aria-pressed]="newTicketRequesterId === '' + requester.id" (click)="selectRequester(requester.id)">
                          <strong>{{ requester.fullName }}</strong>
                          @if (requester.department) { <small>{{ requester.department }}</small> }
                        </button>
                      }
                    </div>
                  }
                  @if (!newTicketRequesterId) { <small>Выберите сотрудника из списка.</small> }
                }
              </fieldset>
            }
            @if (loadingCreateForm) { <p class="empty wide">Загружаем схему формы...</p> }
            @else if (selectedCreateForm) { <app-dynamic-ticket-form class="wide" [definition]="selectedCreateForm" [criticalities]="settings?.criticalities ?? criticalities" [defaultPriority]="settings?.criticalities?.[1] ?? 'Средний'" [includeEngineerFields]="true" [repairAssetSelection]="selectedTicketTypeIsRepair" (validityChange)="createFormValid = $event" /> }
            <footer class="create-actions"><button class="primary" type="submit" [disabled]="isSubmitting || loadingCreateForm || !selectedCreateForm || !createFormValid || (canSelectRequester && requesterMode === 'other' && !newTicketRequesterId)">Создать заявку</button><button class="secondary" type="button" (click)="showCreateForm = false">Отмена</button></footer>
          }
          @if (!loadingTypes && !ticketTypes.length) { <p class="notice error">Нет доступных типов заявок.</p> }
        </form>
      }
      <div class="queue-layout">
        <section class="panel queue">
          <div class="filters">
            <label class="search">⌕<input aria-label="Поиск по общей очереди" type="search" [(ngModel)]="query" (ngModelChange)="onQueueFiltersChange()" placeholder="Номер, тема или автор" /></label>
            <select aria-label="Фильтр по типу" [(ngModel)]="typeFilter"><option value="">Все типы</option>@for (type of types; track type) { <option>{{ type }}</option> }</select>
            <select aria-label="Фильтр по исполнителю" [(ngModel)]="assigneeFilter"><option value="">Все исполнители</option>@for (assignee of assignees; track assignee) { <option>{{ assignee }}</option> }</select>
            <app-multi-select-dropdown
              [options]="statusOptions"
              [selectedValues]="selectedStatusCodes"
              [defaultValues]="defaultStatusCodes"
              allLabel="Все статусы"
              activeLabel="Активные статусы"
              (selectedValuesChange)="onStatusSelectionChange($event)" />
            <select aria-label="Фильтр по критичности" [(ngModel)]="priorityFilter"><option value="">Вся критичность</option>@for (priority of priorities; track priority) { <option>{{ priority }}</option> }</select>
          </div>
          <div class="table-scroll"><table><thead><tr><th>Заявка</th><th>Тип</th><th>Критичность</th><th>Статус</th><th>Исполнитель</th><th>SLA реакции</th><th>SLA решения</th></tr></thead><tbody>
            @for (ticket of filteredTickets; track ticket.id) {
              <tr [class.active]="selected?.id === ticket.id" (click)="select(ticket)"><td><strong>{{ ticket.ticketNumber || ticket.id }}</strong><span>{{ ticket.title }}</span><small>{{ ticket.requester }} · {{ ticket.createdOn || ticket.createdAt }}</small></td><td>{{ ticket.type }}</td><td><span class="tag" [class.high]="ticket.priority === 'Высокий'">{{ ticket.priority }}</span></td><td>{{ ticket.status }}@if (ticket.escalationState) { <small>Эскалация · {{ escalationLabels[ticket.escalationState] }}</small> }</td><td>{{ ticket.assignee || 'Не назначен' }}</td><td><span class="sla-value" [ngClass]="'sla-' + slaState(ticket, 'reaction')">{{ slaDisplayValue(ticket, 'reaction') }}</span><small class="sla-state" [ngClass]="'sla-' + slaState(ticket, 'reaction')">{{ slaStateLabel(ticket, 'reaction') }}</small>@if (ticket.reactionSlaDeadline) { <small class="sla-deadline">Срок: <time [attr.datetime]="ticket.reactionSlaDeadline">{{ ticket.reactionSlaDeadline | date:'dd.MM.yyyy HH:mm' }}</time></small> }@if (ticket.actualReactionTime) { <small class="sla-deadline">Остановлен: <time [attr.datetime]="ticket.actualReactionTime">{{ ticket.actualReactionTime | date:'dd.MM.yyyy HH:mm' }}</time></small> }</td><td><span class="sla-value" [ngClass]="'sla-' + slaState(ticket, 'resolution')">{{ slaDisplayValue(ticket, 'resolution') }}</span><small class="sla-state" [ngClass]="'sla-' + slaState(ticket, 'resolution')">{{ slaStateLabel(ticket, 'resolution') }}</small>@if (ticket.resolutionSlaDeadline) { <small class="sla-deadline">Срок: <time [attr.datetime]="ticket.resolutionSlaDeadline">{{ ticket.resolutionSlaDeadline | date:'dd.MM.yyyy HH:mm' }}</time></small> }@if (ticket.actualResolutionTime) { <small class="sla-deadline">Остановлен: <time [attr.datetime]="ticket.actualResolutionTime">{{ ticket.actualResolutionTime | date:'dd.MM.yyyy HH:mm' }}</time></small> }</td></tr>
            }
            @if (!filteredTickets.length) { <tr><td colspan="7" class="empty">Заявок по заданным фильтрам нет</td></tr> }
          </tbody></table></div>
          <footer>{{ filteredTickets.length }} из {{ tickets.length }} заявок · общая очередь</footer>
        </section>

        <aside class="panel ticket-detail">
          @if (selected) {
            <header class="detail-heading"><div><p class="eyebrow">{{ selected.ticketNumber || selected.id }} · {{ selected.type }}</p><h2>{{ selected.title }}</h2></div><button class="icon-button" type="button" aria-label="Закрыть карточку" (click)="selected = null">×</button></header>
            <div class="ticket-facts"><div><small>Автор</small><strong>{{ selected.creatorName || selected.requester }}</strong></div>@if (selected.creatorName) { <div><small>Заявитель</small><strong>{{ selected.requester }}</strong></div> }<div><small>Исполнитель</small><strong>{{ selected.assignee || 'Не назначен' }}</strong></div><div><small>Критичность</small><strong>{{ selected.priority }}</strong></div><div><small>Статус</small><strong>{{ selected.status }}</strong></div>@if (selected.escalationState) { <div><small>Эскалация</small><strong>{{ escalationLabels[selected.escalationState] }}</strong></div> }<div><small>Реакция</small><strong class="sla-value" [ngClass]="'sla-' + slaState(selected, 'reaction')">{{ slaDisplayValue(selected, 'reaction') }}</strong><small class="sla-state" [ngClass]="'sla-' + slaState(selected, 'reaction')">{{ slaStateLabel(selected, 'reaction') }}</small>@if (selected.reactionSlaDeadline) { <small class="sla-deadline">Срок: <time [attr.datetime]="selected.reactionSlaDeadline">{{ selected.reactionSlaDeadline | date:'dd.MM.yyyy HH:mm' }}</time></small> }@if (selected.actualReactionTime) { <small class="sla-deadline">Остановлен: <time [attr.datetime]="selected.actualReactionTime">{{ selected.actualReactionTime | date:'dd.MM.yyyy HH:mm' }}</time></small> }</div><div><small>Решение</small><strong class="sla-value" [ngClass]="'sla-' + slaState(selected, 'resolution')">{{ slaDisplayValue(selected, 'resolution') }}</strong><small class="sla-state" [ngClass]="'sla-' + slaState(selected, 'resolution')">{{ slaStateLabel(selected, 'resolution') }}</small>@if (selected.resolutionSlaDeadline) { <small class="sla-deadline">Срок: <time [attr.datetime]="selected.resolutionSlaDeadline">{{ selected.resolutionSlaDeadline | date:'dd.MM.yyyy HH:mm' }}</time></small> }@if (selected.actualResolutionTime) { <small class="sla-deadline">Остановлен: <time [attr.datetime]="selected.actualResolutionTime">{{ selected.actualResolutionTime | date:'dd.MM.yyyy HH:mm' }}</time></small> }</div></div>
            @if (selectedFormDefinition && fieldsForTicket(selected).length) { <section class="ticket-form-values"><h3>Поля формы</h3>@for (field of fieldsForTicket(selected); track field.id) { <div><small>{{ field.name }}</small><strong>{{ field.value }}</strong></div> }</section> }
            @if (canManageAssignment && selected.status !== 'Закрыта') { <div class="assignment"><label>Исполнитель<select name="assignee" [(ngModel)]="assigneeDraft"><option value="">Выбрать исполнителя</option>@for (assignee of assigneeOptions; track assignee.id) { <option [value]="assignee.id">{{ assignee.name }}</option> }</select></label><button class="secondary" type="button" [disabled]="!assigneeDraft || isAssigning" (click)="assign()">Назначить</button><button class="secondary" type="button" [disabled]="isAssigning" (click)="autoAssign()">Распределить автоматически</button></div> }
            @if (assignmentSettingLoaded && isEngineer && selected.status !== 'Закрыта' && selected.escalationState !== 'Pending' && !canManageAssignment) { <p class="field-note">Исполнителя может менять только ответственный администратор или руководитель.</p> }
            @if (canEditPriority && selected.status !== 'Закрыта') { <div class="priority-edit"><label>Критичность<select name="priority" [(ngModel)]="priorityDraft">@for (priority of settings?.criticalities ?? []; track priority) { <option [value]="priority">{{ priority }}</option> }</select></label><button class="secondary" type="button" [disabled]="priorityDraft === selected.priority" (click)="changePriority()">Изменить</button></div> }
            @for (next of availableStatuses; track next.statusId) { <button class="primary transition" type="button" (click)="changeStatus(next.statusId)">Перевести в «{{ next.name }}»</button> }

            @if (isEngineer && selected.status !== 'Закрыта') { <button class="outline escalation-action" type="button" [disabled]="isEscalating" (click)="escalate()">{{ isEscalating ? 'Эскалация...' : 'Повысить критичность и эскалировать' }}</button> }
            @if (selected.type === 'Тикет на ремонт' && selected.status !== 'Закрыта') {
              <form class="repair-close" (ngSubmit)="closeRepair()">
                <label>Результат ремонта<select name="result" [(ngModel)]="repairResult" (ngModelChange)="onRepairResultChange()"><option value="В эксплуатацию">Вернуть в эксплуатацию</option><option value="На склад">Перевести на склад</option><option value="Списать">Списать</option></select></label>
                @if (repairResult === 'В эксплуатацию') { <label>Сотрудник *<input name="repairUserSearch" list="ticketRepairUsers" [(ngModel)]="repairUserQuery" (ngModelChange)="selectRepairUser($event)" placeholder="Имя, логин или email" required /><datalist id="ticketRepairUsers">@for (user of users; track user.id) { <option [value]="repairUserLabel(user)"></option> }</datalist></label> }
                @if (repairResult === 'На склад') { <label>Склад *<select name="repairToWarehouseCode" [(ngModel)]="repairToWarehouseCode" required><option [ngValue]="null">Выберите склад</option>@for (value of warehouses; track value.code) { <option [ngValue]="value.code">{{ value.name }} · {{ value.code }}</option> }</select></label> }
                <label>Что ремонтировалось и что менялось *<textarea name="work" [(ngModel)]="repairDescription" required></textarea></label>
                @if (closeRepairError) { <p class="message error">{{ closeRepairError }}</p> }
                <button class="primary" type="submit">Закрыть ремонт</button>
              </form>
            }
            <section class="history"><button type="button" class="activity-open" (click)="openActivityPanel('history')"><span>История заявки</span><span class="activity-open-action">Открыть полностью <span aria-hidden="true">↗</span></span></button><div class="history-scroll" #historyScroll (scroll)="onHistoryScroll($event)">
              @if (loadingHistory) { <p class="empty" aria-live="polite">Загрузка истории...</p> }
              @else if (selected.history?.length) { @for (item of selected.history; track item.id) { <article><span class="history-event-icon" [ngClass]="historyEventKind(item.event)" aria-hidden="true">{{ historyEventIcon(item.event) }}</span><div><strong class="history-event">{{ item.event }}</strong><small class="timeline-meta"><time [attr.datetime]="item.createdAt">{{ item.createdAt | date:'dd.MM.yyyy, HH:mm' }}</time><span aria-hidden="true">·</span><span>{{ item.actor }}</span></small></div></article> } }
              @else { <p class="empty">История изменений пока пуста.</p> }
              @if (loadingOlderHistory) { <p class="timeline-loading" aria-live="polite">Загружаем более ранние события...</p> }
            </div></section>
            <section class="comments"><header class="activity-heading"><button type="button" class="activity-open" (click)="openActivityPanel('comments')"><span>Переписка</span><span class="activity-open-action">Открыть чат <span aria-hidden="true">↗</span></span></button><span>{{ visibleComments.length }} сообщений</span></header>
              <div class="comments-scroll" #commentsScroll (scroll)="onCommentsScroll($event)">
                @if (loadingComments) { <p class="empty" aria-live="polite">Загрузка сообщений...</p> }
                @if (loadingOlderComments) { <p class="timeline-loading" aria-live="polite">Загружаем более ранние сообщения...</p> }
                @for (comment of visibleComments; track comment.id) { <article class="timeline-entry" [class.internal]="comment.internal"><strong class="timeline-author">{{ comment.author }} @if (comment.internal) { <span>Внутренний комментарий</span> }</strong><p class="timeline-message">{{ comment.message }}</p><time class="timeline-meta" [attr.datetime]="comment.createdAt">{{ comment.createdAt | date:'dd.MM.yyyy, HH:mm' }}</time>@if (comment.attachmentRecords?.length) { @for (attachment of comment.attachmentRecords; track attachment.id) { <button class="attachment" type="button" (click)="downloadAttachment(attachment)">📎 {{ attachment.fileName }}</button> } } @else { @for (file of comment.attachments; track file) { <small class="attachment">📎 {{ file }}</small> } }</article> }
                @if (!loadingComments && !visibleComments.length) { <p class="empty">Сообщений пока нет.</p> }
              </div>
              @if (showJumpToLatest) { <button class="jump-latest" type="button" (click)="scrollCommentsToLatest()">↓ К последним сообщениям</button> }
              <form class="comment-composer" (ngSubmit)="addComment()"><textarea name="message" [(ngModel)]="commentText" placeholder="Сообщение по заявке" required></textarea><div class="composer-options"><label class="file-picker">Выбрать файлы<input type="file" multiple (change)="pickAttachments($event)" /></label>@if (canUseInternalComments) { <label class="internal-toggle"><input type="checkbox" name="internal" [(ngModel)]="internalComment" /> Внутренний комментарий</label> }<button class="primary" type="submit" [disabled]="isSendingComment || !commentText.trim()">Отправить</button></div></form>
            </section>
          } @else { <div class="empty-detail"><h2>Откройте заявку</h2><p>Выберите строку в общей очереди, чтобы увидеть SLA, историю и переписку.</p></div> }
        </aside>
      </div>
      @if (activityPanel) {
        <div class="activity-modal-backdrop" (click)="closeActivityPanel()">
          <section class="activity-modal" role="dialog" aria-modal="true"
            [attr.aria-labelledby]="activityPanel === 'history' ? 'ticket-history-dialog-title' : 'ticket-comments-dialog-title'"
            (click)="$event.stopPropagation()">
            <header class="activity-modal-header">
              <div>
                <p class="eyebrow">{{ selected?.id }} · {{ selected?.type }}</p>
                <h2 [id]="activityPanel === 'history' ? 'ticket-history-dialog-title' : 'ticket-comments-dialog-title'">
                  {{ activityPanel === 'history' ? 'История заявки' : 'Переписка' }}
                </h2>
                <p class="activity-modal-subtitle">{{ selected?.title }}</p>
              </div>
              <button #activityModalClose class="icon-button activity-modal-close" type="button"
                aria-label="Закрыть панель" (click)="closeActivityPanel()">×</button>
            </header>
            @if (activityPanel === 'history') {
              <div class="activity-modal-content history-modal-content" #modalHistoryScroll (scroll)="onHistoryScroll($event)">
                @if (loadingHistory) { <p class="empty" aria-live="polite">Загрузка истории...</p> }
                @else if (selected?.history?.length) {
                  @for (item of selected?.history; track item.id) {
                    <article class="history-entry"><span class="history-event-icon history-entry-marker" [ngClass]="historyEventKind(item.event)" aria-hidden="true">{{ historyEventIcon(item.event) }}</span><div><strong class="history-event">{{ item.event }}</strong><small class="timeline-meta"><time [attr.datetime]="item.createdAt">{{ item.createdAt | date:'dd.MM.yyyy, HH:mm' }}</time><span aria-hidden="true">·</span><span>{{ item.actor }}</span></small></div></article>
                  }
                } @else { <p class="empty">История изменений пока пуста.</p> }
                @if (loadingOlderHistory) { <p class="timeline-loading" aria-live="polite">Загружаем более ранние события...</p> }
                @if (!historyHasOlder && selected?.history?.length) { <p class="timeline-end">Начало истории заявки</p> }
              </div>
            } @else {
              <div class="activity-modal-content comments-modal-content" #modalCommentsScroll (scroll)="onCommentsScroll($event)">
                @if (loadingComments) { <p class="empty" aria-live="polite">Загрузка сообщений...</p> }
                @if (loadingOlderComments) { <p class="timeline-loading" aria-live="polite">Загружаем более ранние сообщения...</p> }
                @for (comment of visibleComments; track comment.id) {
                  <article class="timeline-entry" [class.internal]="comment.internal">
                    <strong class="timeline-author">{{ comment.author }} @if (comment.internal) { <span>Внутренний комментарий</span> }</strong>
                    <p class="timeline-message">{{ comment.message }}</p><time class="timeline-meta" [attr.datetime]="comment.createdAt">{{ comment.createdAt | date:'dd.MM.yyyy, HH:mm' }}</time>
                    @if (comment.attachmentRecords?.length) {
                      @for (attachment of comment.attachmentRecords; track attachment.id) {
                        <button class="attachment" type="button" (click)="downloadAttachment(attachment)">📎 {{ attachment.fileName }}</button>
                      }
                    } @else {
                      @for (file of comment.attachments; track file) { <small class="attachment">📎 {{ file }}</small> }
                    }
                  </article>
                }
                @if (!loadingComments && !visibleComments.length) { <p class="empty">Сообщений пока нет.</p> }
                @if (!commentsHaveOlder && visibleComments.length) { <p class="timeline-end">Начало переписки</p> }
              </div>
              @if (showJumpToLatest) { <button class="jump-latest modal-jump-latest" type="button" (click)="scrollCommentsToLatest()">↓ К последним сообщениям</button> }
              <form class="comment-composer modal-comment-composer" (ngSubmit)="addComment()">
                <textarea name="dialogMessage" [(ngModel)]="commentText" placeholder="Сообщение по заявке" required></textarea>
                <div class="composer-options">
                  <label class="file-picker">Выбрать файлы<input type="file" multiple (change)="pickAttachments($event)" /></label>
                  @if (canUseInternalComments) { <label class="internal-toggle"><input type="checkbox" name="dialogInternal" [(ngModel)]="internalComment" /> Внутренний комментарий</label> }
                  <button class="primary" type="submit" [disabled]="isSendingComment || !commentText.trim()">Отправить</button>
                </div>
              </form>
            }
          </section>
        </div>
      }
    </section>
  `,
    styles: [`
      :host { display:block; color:#202734; } .page { max-width:1600px; margin:auto; padding:25px 26px 36px; }
      .heading,.detail-heading { display:flex; align-items:center; justify-content:space-between; gap:14px; }
      .heading { margin-bottom:17px; } h1 { margin:0; font-size:24px; } h2 { margin:0; font-size:15px; } h3 { margin:0 0 10px; font-size:12px; }
      .heading-actions { display:flex; align-items:center; gap:8px; }
      .create-form { display:grid; grid-template-columns:repeat(2,minmax(0,1fr)); gap:12px; margin-bottom:14px; padding:16px; }
      .create-heading,.wide,.create-actions { grid-column:1/-1; }
      .create-heading { display:flex; align-items:center; justify-content:space-between; }
      .create-form label { display:grid; align-content:start; gap:5px; color:#697586; font-size:10px; }
      .create-form input,.create-form select,.create-form textarea { min-width:0; box-sizing:border-box; width:100%; height:36px; min-height:36px; padding:7px 9px; border:1px solid #dfe4ea; border-radius:5px; background:#fff; font-size:10px; }
      .create-form textarea { min-height:72px; resize:vertical; }
      .requester-field { min-width:0; margin:0; padding:10px 12px; border:1px solid var(--app-border); border-radius:6px; display:grid; gap:9px; }
      .requester-field legend { padding:0 4px; color:var(--app-muted-strong); font-size:11px; font-weight:600; }
      .requester-modes { display:flex; flex-wrap:wrap; gap:8px 16px; }
      .requester-modes label { display:flex; align-items:center; gap:6px; color:var(--app-text); font-size:12px; cursor:pointer; }
      .requester-modes input { width:16px; height:16px; min-height:0; margin:0; padding:0; accent-color:var(--app-primary); }
      .requester-search { color:var(--app-muted-strong); }
      .requester-results { max-height:180px; overflow:auto; border:1px solid var(--app-border); border-radius:5px; }
      .requester-option { display:flex; align-items:center; justify-content:space-between; gap:8px; width:100%; padding:8px 10px; border:0; border-bottom:1px solid var(--app-divider); background:var(--app-surface); color:var(--app-text); text-align:left; cursor:pointer; }
      .requester-option:last-child { border-bottom:0; }
      .requester-option:hover { background:var(--app-hover); }
      .requester-option.selected { background:var(--app-selected); box-shadow:inset 3px 0 var(--app-primary); }
      .requester-option strong { font-size:12px; }
      .requester-field small { color:var(--app-muted-strong); font-size:10px; }
      .create-actions { display:flex; gap:8px; padding-top:10px; border-top:1px solid #edf0f4; }
      .eyebrow { margin:0 0 5px; color:#8a94a2; font-size:10px; } .panel { min-width:0; border:1px solid #e1e6ec; border-radius:8px; background:#fff; }
      .queue-layout { display:grid; grid-template-columns:minmax(0,1fr) 360px; gap:14px; align-items:start; }
      .queue { overflow:hidden; container-type:inline-size; }
      .filters { display:grid; grid-template-columns:minmax(160px,1.5fr) repeat(2,minmax(120px,1fr)) minmax(170px,1fr) minmax(120px,1fr); gap:8px; padding:12px; border-bottom:1px solid #edf0f4; }
      input,select,textarea,button { font:inherit; } .filters select,.search { min-width:0; height:34px; padding:0 8px; border:1px solid #e0e5eb; border-radius:5px; background:#fff; color:#596474; font-size:10px; }
      .search { display:flex; align-items:center; gap:6px; background:#f8f9fb; color:#8792a0; font-size:18px; } .search input { width:100%; min-width:0; border:0; outline:0; background:transparent; font-size:10px; }
      .table-scroll { overflow:auto; } table { width:100%; table-layout:fixed; border-collapse:collapse; text-align:left; }
      th { padding:9px 5px; border-bottom:1px solid #edf0f4; color:#9099a6; font-size:9px; text-transform:uppercase; }
      th:nth-child(1) { width:24%; } th:nth-child(2) { width:10%; } th:nth-child(3) { width:11%; }
      th:nth-child(4) { width:17%; } th:nth-child(5) { width:12%; } th:nth-child(6),th:nth-child(7) { width:13%; }
      td { padding:10px 5px; border-bottom:1px solid #f0f2f5; color:#606b79; font-size:9px; white-space:normal; overflow-wrap:anywhere; }
      td small { display:block; margin-top:3px; }
      tbody tr { cursor:pointer; } tbody tr:hover,tbody tr.active { background:#f3f7fd; }
      .table-scroll .sla-deadline { white-space:normal; }
      td:first-child strong { margin-right:6px; color:#3475d1; } td:first-child span { color:#394352; font-weight:600; } td:first-child small { display:block; margin-top:4px; color:#9aa3b1; }
      .tag { padding:3px 6px; border-radius:4px; background:#eff2f5; font-size:9px; } .tag.high { background:#fff2e8; color:#c66c30; }
      footer { padding:10px 13px; color:#8e98a5; font-size:9px; }
      .ticket-detail { position:sticky; top:12px; max-height:calc(100vh - 102px); overflow:auto; padding:15px; }
      .detail-heading { align-items:flex-start; } .detail-heading h2 { line-height:1.4; }
      .icon-button { width:27px; height:27px; border:0; border-radius:5px; background:#f2f4f7; color:#637080; cursor:pointer; }
      .ticket-facts { display:grid; grid-template-columns:1fr 1fr; gap:10px; margin:15px 0; padding:11px; border-radius:6px; background:#f8f9fb; }
      .assignment,.priority-edit { display:grid; grid-template-columns:minmax(0,1fr) auto; align-items:end; gap:8px; margin:8px 0; }
      .assignment button:last-child { grid-column:1 / -1; justify-content:center; }
      .assignment select,.priority-edit select { width:100%; min-width:0; }
      .assignment label,.priority-edit label { min-width:0; grid-template-columns:minmax(0,1fr); display:grid; gap:5px; color:#697586; font-size:9px; }
      .ticket-facts small,.ticket-facts strong { display:block; } .ticket-facts small { margin-bottom:4px; color:#9099a6; font-size:9px; } .ticket-facts strong { color:#45505e; font-size:10px; }
      .sla-deadline { display:block; margin-top:3px; color:#8e98a5; font-size:8px; white-space:nowrap; } .ticket-facts .sla-deadline { margin:3px 0 0; } .sla-value { display:block; font-size:11px; font-weight:700; } .sla-state { display:block; margin-top:2px; font-size:9px; } .sla-running { color:#526179; } .sla-paused { color:#a66a1f; } .sla-completed { color:#198754; } .sla-breached { color:#c0392b; } .sla-pending { color:#7c8797; }
      .primary,.outline,.secondary { min-height:34px; padding:0 10px; border:0; border-radius:5px; cursor:pointer; font-size:10px; font-weight:650; }
      .primary { background:#2563eb; color:white; } .outline { border:1px solid #e5dada; background:#fff; color:#b04e4e; }
      .transition,.escalation-action { width:100%; margin-bottom:8px; } .secondary { border:1px solid #dfe4ea; background:#fff; color:#566171; }
      .repair-close { display:grid; gap:9px; margin:8px 0 14px; padding:10px; border:1px solid #e6eaf0; border-radius:6px; }
      label { display:grid; gap:4px; color:#6c7785; font-size:9px; } textarea,select { min-height:34px; padding:7px; border:1px solid #dfe4ea; border-radius:5px; font-size:10px; }
      textarea { resize:vertical; } .repair-close textarea { min-height:58px; }
      .history,.comments { margin-top:14px; padding-top:13px; border-top:1px solid #edf0f4; }
      .history article { display:grid; grid-template-columns:20px minmax(0,1fr); align-items:start; gap:8px; padding:7px 0; } .history article strong,.comments article strong { color:#4b5664; font-size:10px; }
      .history article small { color:#98a1ae; font-size:9px; }
      .history article .history-event { color:#202b3a; font-size:13px; font-weight:650; line-height:1.5; }
      .history-event-icon { width:20px; height:20px; display:grid; place-items:center; box-sizing:border-box; border-radius:50%; background:#f0f3f7; color:#718096; font-size:12px; font-weight:700; }
      .history-event-icon.manual { background:#edf4ff; color:#2868c7; }
      .history-event-icon.automatic { background:#fff5e8; color:#a66a14; }
      .history-event-icon.accepted { background:#eaf7f1; color:#21815e; }
      .history-entry { display:grid; grid-template-columns:24px minmax(0,1fr); gap:10px; align-items:start; padding:10px 0; border-bottom:1px solid #edf0f4; }
      .history-entry-marker { width:22px; height:22px; }
      .comments article { margin:8px 0; padding:9px; border-radius:6px; background:#f5f8fc; }
      .comments article.internal { background:#fff8eb; } .comments article strong span { margin-left:5px; color:#a77a27; font-weight:500; }
      .comments article p { margin:5px 0 0; color:#596474; font-size:10px; line-height:1.5; white-space:pre-wrap; }
      .comments article .timeline-author { display:block; margin-bottom:5px; color:#344256; font-size:12px; font-weight:650; }
      .comments article .timeline-message { margin:0 0 9px; color:#202b3a; font-size:15px; line-height:1.65; overflow-wrap:anywhere; }
      .attachment { display:block; margin-top:5px; padding:0; border:0; background:none; color:#5579af; font-size:9px; text-align:left; cursor:pointer; }
      .comments form { display:grid; gap:8px; } .comments form textarea { min-height:64px; }
      .file-picker input { font-size:9px; } .internal-toggle { display:flex; align-items:center; gap:5px; }
      .empty,.empty-detail { padding:25px 12px; color:#8a94a2; font-size:11px; } .empty-detail { padding:75px 18px; text-align:center; } .empty-detail p { color:#8a94a2; font-size:10px; line-height:1.5; }
      .notice { padding:9px 12px; border-radius:5px; font-size:10px; } .error { background:#fff1ef; color:#a93232; } .success { background:#edf8f2; color:#176f52; }
      .secondary { color:#536173; text-decoration:none; display:inline-flex; align-items:center; }
      .history-scroll { max-height:190px; overflow-y:auto; overscroll-behavior:contain; scrollbar-gutter:stable; }
      .history article { animation:timeline-entry-in .2s ease both; }
      .history .timeline-loading,.timeline-loading { margin:5px 0; padding:7px; color:#8492a6; text-align:center; font-size:10px; }
      .comments { position:relative; display:flex; flex-direction:column; max-height:min(56vh,520px); min-height:300px; overflow:hidden; padding-top:11px; }
      .activity-heading { display:flex; align-items:center; justify-content:space-between; flex:0 0 auto; gap:8px; margin-bottom:7px; }
      .activity-heading h3 { margin:0; }
      .activity-heading span { color:#8492a6; font-size:9px; }
      .comments-scroll { flex:1 1 auto; min-height:0; overflow-y:auto; overscroll-behavior:contain; scrollbar-gutter:stable; padding:0 3px 4px 0; }
      .comments article { animation:timeline-entry-in .2s ease both; }
      .comment-composer { position:sticky; bottom:0; z-index:1; flex:0 0 auto; display:grid; gap:7px; margin:0 -4px -4px; padding:10px 4px 4px; border-top:1px solid #dfe5ee; background:#fff; }
      .comments > .comment-composer { position:relative; bottom:auto; margin:0; }
      .comment-composer textarea { min-height:54px; max-height:120px; resize:vertical; }
      .composer-options { display:flex; align-items:center; flex-wrap:wrap; gap:8px; }
      .composer-options .internal-toggle { flex:1 1 auto; }
      .jump-latest { position:absolute; right:22px; bottom:132px; z-index:2; padding:6px 10px; border:1px solid #8bb2ef; border-radius:16px; background:#eaf2ff; color:#245db0; box-shadow:0 2px 8px rgba(15,23,42,.16); font-size:10px; font-weight:650; cursor:pointer; }
      @keyframes timeline-entry-in { from { opacity:0; transform:translateY(5px); } to { opacity:1; transform:translateY(0); } }
      @media (prefers-reduced-motion: reduce) { .history article,.comments article { animation:none; } }
      @media(min-width:1151px) and (max-width:1500px) { .queue-layout { grid-template-columns:minmax(0,1fr) 300px; } }
      @media(max-width:1150px) { .queue-layout { grid-template-columns:1fr; } .ticket-detail { position:static; height:auto; max-height:calc(100vh - 120px); } }
      @container (max-width:760px) {
        .filters { grid-template-columns:repeat(2,minmax(0,1fr)); }
        .search { grid-column:1 / -1; }
      }
      @container (max-width:560px) {
        .table-scroll table { min-width:760px; }
      }
      @container (max-width:380px) {
        .filters { grid-template-columns:minmax(0,1fr); }
        .filters app-multi-select-dropdown { min-width:0; }
      }
      @media(max-width:600px) { .page { padding:20px 12px 28px; } .heading { align-items:flex-start; flex-direction:column; } .heading-actions { flex-wrap:wrap; } .create-form { grid-template-columns:1fr; } .create-heading,.wide,.create-actions { grid-column:auto; } .ticket-detail { max-height:calc(100vh - 100px); padding:11px; } .comments { max-height:52vh; min-height:260px; } .history-scroll { max-height:22vh; } .composer-options { align-items:flex-start; } .jump-latest { bottom:140px; } }
    `],
})
export class TicketQueueComponent implements OnInit, OnDestroy {
    readonly escalationLabels = escalationLabels;
    @ViewChild(DynamicTicketFormComponent) createTicketForm?: DynamicTicketFormComponent;
    @ViewChild('commentsScroll') private commentsScroller?: ElementRef<HTMLDivElement>;
    @ViewChild('historyScroll') private historyScroller?: ElementRef<HTMLDivElement>;
    @ViewChild('modalCommentsScroll') private modalCommentsScroller?: ElementRef<HTMLDivElement>;
    @ViewChild('modalHistoryScroll') private modalHistoryScroller?: ElementRef<HTMLDivElement>;
    @ViewChild('activityModalClose') private activityModalCloseButton?: ElementRef<HTMLButtonElement>;

    private readonly workspace = inject(WorkspaceService);
    private readonly ticketsApi = inject(HttpWorkspaceApiService);
    private readonly auth = inject(AuthService);
    private readonly dictionaryApi = inject(DictionaryApiService);
    private readonly changeDetector = inject(ChangeDetectorRef);
    private readonly route = inject(ActivatedRoute);
    private slaClock = Date.now();
    private slaClockSubscription?: Subscription;

    tickets: Ticket[] = [];
    statusTransitions: TicketStatusTransitionOption[] = [];
    settings: AdminSettings | null = null;
    manualAssignerUserId: number | null = null;
    assignmentSettingLoaded = false;
    selected: Ticket | null = null;
    selectedFormDefinition: TicketFormDefinition | null = null;
    activityPanel: 'history' | 'comments' | null = null;
    isEngineer = false;
    isAssigning = false;
    isEscalating = false;
    canUseInternalComments = false;
    loadingComments = false;
    loadingHistory = false;
    loadingOlderComments = false;
    loadingOlderHistory = false;
    commentsHaveOlder = false;
    historyHasOlder = false;
    showJumpToLatest = false;
    private readonly timelinePageSize = 30;
    private commentsOffset = 0;
    private historyOffset = 0;
    query = '';
    typeFilter = '';
    assigneeFilter = '';
    statusFilter = '';
    selectedStatusCodes: string[] = [];
    statusOptions: MultiSelectOption[] = [];
    defaultStatusCodes: string[] = [];
    priorityFilter = '';
    commentText = '';
    internalComment = false;
    attachments: File[] = [];
    isSendingComment = false;
    private attachmentInput?: HTMLInputElement;
    private pendingTicketId: number | null = null;
    repairDescription = '';
    repairResult: 'В эксплуатацию' | 'На склад' | 'Списать' = 'В эксплуатацию';
    repairToUserId: number | null = null;
    repairToWarehouseCode: string | null = null;
    repairUserQuery = '';
    users: UserRecord[] = [];
    warehouses: DictionaryValueDto[] = [];
    closeRepairError = '';
    assigneeDraft = '';
    priorityDraft = '';
    ticketTypes: PortalTicketType[] = [];
    requesters: RequesterOption[] = [];
    requesterQuery = '';
    requesterMode: 'self' | 'other' = 'self';
    newTicketRequesterId = '';
    loadingRequesters = false;
    criticalities = ['Низкий', 'Средний', 'Высокий'];
    newTicketTypeId = '';
    selectedCreateForm: TicketFormDefinition | null = null;
    loadingCreateForm = false;
    createFormValid = false;
    showCreateForm = false;
    loadingTypes = false;
    isSubmitting = false;
    notice = '';
    error = '';
    private createFormRequestVersion = 0;

    get types(): string[] { return [...new Set(this.tickets.map(ticket => ticket.type).filter((type): type is string => !!type))]; }
    get assignees(): string[] { return [...new Set(this.tickets.map(ticket => ticket.assignee).filter((value): value is string => !!value))]; }
    get statuses(): string[] { return [...new Set(this.tickets.map(ticket => ticket.status))]; }
    get priorities(): string[] { return [...new Set(this.tickets.map(ticket => ticket.priority))]; }
    get assigneeOptions(): { id: number; name: string }[] {
        return this.ticketsApi.knownAssignableAssignees();
    }
    get filteredRequesters(): RequesterOption[] {
        const query = this.requesterQuery.trim().toLocaleLowerCase();
        return this.requesters.filter(requester =>
            [requester.fullName, requester.department, requester.username]
                .some(value => value?.toLocaleLowerCase().includes(query)));
    }
    get canEditPriority(): boolean {
        return this.isEngineer && !this.settings?.disabledDeskPermissions?.includes('priority.' + this.auth.getRole());
    }
    get canManageAssignment(): boolean {
        const role = this.auth.getActiveRole() ?? this.auth.getRole();
        if (this.settings?.disabledDeskPermissions?.includes('assign.' + role)) return false;
        if (role !== 'admin' && role !== 'tenant_owner' && role !== 'manager') return false;
        if (!this.assignmentSettingLoaded && this.settings?.manualAssignerUserId == null) return false;
        const requiredAssignerId = this.manualAssignerUserId ?? this.settings?.manualAssignerUserId;
        return requiredAssignerId == null || this.auth.getUserId() === requiredAssignerId;
    }
    get filteredTickets(): Ticket[] {
        const query = this.query.toLocaleLowerCase();
        return this.tickets.filter(ticket =>
            (!this.typeFilter || ticket.type === this.typeFilter)
            && (!this.assigneeFilter || ticket.assignee === this.assigneeFilter)
            && (!this.priorityFilter || ticket.priority === this.priorityFilter)
            && `${ticket.ticketNumber ?? ''} ${ticket.id} ${ticket.title} ${ticket.requester}`.toLocaleLowerCase().includes(query));
    }
    get selectedTicketTypeIsRepair(): boolean {
        const selectedId = Number(this.newTicketTypeId);
        return this.ticketTypes.some(type => type.id === selectedId && !!type.repair);
    }
    get availableStatuses(): { name: string; statusId: number }[] {
        return this.statusTransitions
            .filter(edge => edge.fromStatusId === this.selected?.statusId)
            .map(edge => ({ name: edge.toStatusName, statusId: edge.toStatusId }));
    }
    get visibleComments() { return (this.selected?.comments ?? []).filter(comment => !comment.internal || this.canUseInternalComments); }
    historyEventKind(event: string): 'manual' | 'automatic' | 'accepted' | 'ordinary' {
        const normalized = event.toLocaleLowerCase();
        if (normalized.includes('эскалац') && normalized.includes('принят')) return 'accepted';
        if (normalized.includes('автоматическая эскалация по sla')) return 'automatic';
        if (normalized.includes('эскалац')) return 'manual';
        return 'ordinary';
    }
    historyEventIcon(event: string): string {
        switch (this.historyEventKind(event)) {
            case 'manual': return '↗';
            case 'automatic': return '⚙';
            case 'accepted': return '✓';
            case 'ordinary': return '•';
        }
    }
    get canSelectRequester(): boolean {
        if (!this.isEngineer) return false;
        const activeRole = this.auth.getActiveRole?.();
        return !activeRole || activeRole === 'admin' || activeRole === 'tenant_owner' || activeRole === 'agent' || activeRole === 'manager';
    }
    slaState(ticket: Ticket, kind: SlaTimerKind): SlaTimerState {
        const actualAt = kind === 'reaction' ? ticket.actualReactionTime : ticket.actualResolutionTime;
        const deadline = kind === 'reaction' ? ticket.reactionSlaDeadline : ticket.resolutionSlaDeadline;
        const breachedAt = kind === 'reaction' ? ticket.reactionSlaBreachedAt : ticket.resolutionSlaBreachedAt;
        if (actualAt) {
            return breachedAt || (deadline && Date.parse(actualAt) > Date.parse(deadline))
                ? 'breached'
                : 'completed';
        }
        if (breachedAt) return 'breached';
        if (!deadline) return 'pending';
        if (ticket.isSlaPaused) return 'paused';
        const deadlineTime = Date.parse(deadline);
        if (!Number.isFinite(deadlineTime)) return 'pending';
        return deadlineTime <= this.slaClock ? 'breached' : 'running';
    }
    slaStateLabel(ticket: Ticket, kind: SlaTimerKind): string {
        switch (this.slaState(ticket, kind)) {
            case 'running': return 'Активен';
            case 'paused': return 'Приостановлен';
            case 'completed': return 'Завершён вовремя';
            case 'breached':
                return (kind === 'reaction' ? ticket.actualReactionTime : ticket.actualResolutionTime)
                    ? 'SLA нарушен · остановлен'
                    : 'SLA нарушен';
            case 'pending': return kind === 'resolution' ? 'Ожидает запуска' : 'SLA не задан';
        }
    }
    slaDisplayValue(ticket: Ticket, kind: SlaTimerKind): string {
        const state = this.slaState(ticket, kind);
        const actualAt = kind === 'reaction' ? ticket.actualReactionTime : ticket.actualResolutionTime;
        const elapsedMinutes = kind === 'reaction'
            ? ticket.reactionSlaElapsedMinutes
            : ticket.resolutionSlaElapsedMinutes;
        if (actualAt) {
            return elapsedMinutes == null
                ? 'Остановлен'
                : `${elapsedMinutes.toLocaleString('ru-RU', { maximumFractionDigits: 2 })} мин. (факт)`;
        }
        if (state === 'paused') return 'Приостановлен';
        if (state === 'breached') return 'Просрочено';
        if (state === 'pending') return kind === 'resolution' ? 'Ожидает запуска' : '—';
        const deadline = kind === 'reaction' ? ticket.reactionSlaDeadline : ticket.resolutionSlaDeadline;
        return this.formatSlaCountdown(deadline);
    }

    ngOnInit(): void {
        this.slaClockSubscription = interval(60_000).subscribe(() => {
            this.slaClock = Date.now();
            this.changeDetector.markForCheck();
        });
        this.isEngineer = this.auth.canRead();
        this.canUseInternalComments = this.auth.getRole() === 'admin' || this.auth.getRole() === 'agent';
        this.ticketsApi.getUsers().subscribe({
            next: users => { this.users = users.filter(user => user.isActive); this.changeDetector.markForCheck(); },
        });
        this.dictionaryApi.getValues('warehouses', true).subscribe({
            next: values => { this.warehouses = values.filter(value => !value.isArchived); this.changeDetector.markForCheck(); },
        });
        this.ticketsApi.getTicketLookups().subscribe({
            next: lookups => {
                this.statusOptions = lookups.statuses.map(status => ({ value: status.code, label: status.name }));
                this.defaultStatusCodes = lookups.statuses
                    .filter(status => status.code.toLocaleLowerCase() !== 'closed')
                    .map(status => status.code);
                this.selectedStatusCodes = [...this.defaultStatusCodes];
                this.load();
            },
            error: err => {
                this.error = err.message;
                this.load();
            },
        });
        this.ticketsApi.getTicketStatusTransitions().subscribe({
            next: transitions => {
                this.statusTransitions = transitions;
                this.changeDetector.markForCheck();
            },
            error: err => {
                this.error = err.message;
                this.changeDetector.markForCheck();
            },
        });
      this.workspace.getAdminSettings().subscribe({
          next: settings => { this.settings = settings; this.changeDetector.markForCheck(); },
          error: err => { this.error = err.message; this.changeDetector.markForCheck(); },
      });
        this.workspace.getAssignmentSetting().subscribe({
            next: assignment => {
                this.manualAssignerUserId = assignment.manualAssignerUserId ?? null;
                this.assignmentSettingLoaded = true;
                this.changeDetector.markForCheck();
            },
            error: err => {
                this.error = err?.error?.detail ?? err.message;
                this.changeDetector.markForCheck();
            },
        });
        this.route.queryParamMap.subscribe(params => {
            this.query = params.get('q') ?? '';
            if (params.get('create') === 'true') this.openCreate();
            const ticketId = Number(params.get('ticketId'));
            if (Number.isFinite(ticketId) && ticketId > 0) {
                this.pendingTicketId = ticketId;
                const ticket = this.tickets.find(item => item.id === String(ticketId));
                if (ticket) this.select(ticket);
            }
            this.changeDetector.markForCheck();
        });
    }

    ngOnDestroy(): void {
          this.slaClockSubscription?.unsubscribe();
    }

    private formatSlaCountdown(deadline: string | null | undefined): string {
          if (!deadline) return '—';
          const deadlineTime = Date.parse(deadline);
          if (!Number.isFinite(deadlineTime)) return '—';
          const diffMinutes = Math.floor((deadlineTime - this.slaClock) / 60_000);
          if (diffMinutes <= 0) return 'Просрочено';
          const days = Math.floor(diffMinutes / 1440);
          const hours = Math.floor((diffMinutes % 1440) / 60);
          const minutes = diffMinutes % 60;
          if (days > 0) return `${days} д ${hours} ч`;
          if (hours > 0) return `${hours} ч ${minutes} мин`;
          return `${minutes} мин`;
    }

    openCreate(): void {
        this.showCreateForm = true;
        this.requesterQuery = '';
        this.requesterMode = 'self';
        this.newTicketRequesterId = '';
        this.selectedCreateForm = null;
        this.createFormValid = false;
        this.error = '';
        if (this.canSelectRequester && !this.requesters.length && !this.loadingRequesters) this.loadRequesters();
        if (this.ticketTypes.length) {
            this.loadCreateForm(this.newTicketTypeId);
            return;
        }
        if (this.loadingTypes) return;

        this.loadingTypes = true;
        this.ticketsApi.getTicketLookups().subscribe({
            next: lookups => {
                this.ticketTypes = lookups.types.map(type => ({
                    id: type.id,
                    name: type.name,
                    repair: type.code.toLocaleLowerCase() === 'repair',
                }));
                this.newTicketTypeId = String(lookups.types[0]?.id ?? '');
                this.loadingTypes = false;
                this.loadCreateForm(this.newTicketTypeId);
                this.changeDetector.markForCheck();
            },
            error: err => {
                this.error = err.message;
                this.loadingTypes = false;
                this.changeDetector.markForCheck();
            },
        });
    }

    setRequesterMode(mode: 'self' | 'other'): void {
        this.requesterMode = mode;
        this.requesterQuery = '';
        this.newTicketRequesterId = '';
        this.changeDetector.markForCheck();
    }

    selectRequester(id: number): void {
        this.newTicketRequesterId = String(id);
        this.changeDetector.markForCheck();
    }

    onRequesterQueryChange(query: string): void {
        this.requesterQuery = query;
        this.newTicketRequesterId = '';
        this.changeDetector.markForCheck();
    }

    loadCreateForm(ticketTypeId: string): void {
        this.selectedCreateForm = null;
        this.createFormValid = false;
        const requestVersion = ++this.createFormRequestVersion;
        if (!ticketTypeId) {
            this.loadingCreateForm = false;
            return;
        }

        this.loadingCreateForm = true;
        this.ticketsApi.getFormTemplate(ticketTypeId).subscribe({
            next: form => {
                if (requestVersion !== this.createFormRequestVersion) return;
                this.selectedCreateForm = form;
                this.loadingCreateForm = false;
                this.changeDetector.markForCheck();
            },
            error: err => {
                if (requestVersion !== this.createFormRequestVersion) return;
                this.loadingCreateForm = false;
                this.error = err?.error?.detail ?? err.message ?? 'Не удалось загрузить схему формы.';
                this.changeDetector.markForCheck();
            },
        });
    }

    private loadRequesters(): void {
        this.loadingRequesters = true;
        this.ticketsApi.getRequesters().subscribe({
            next: requesters => {
                this.requesters = requesters;
                this.loadingRequesters = false;
                this.changeDetector.markForCheck();
            },
            error: err => {
                this.error = err.message;
                this.loadingRequesters = false;
                this.changeDetector.markForCheck();
            },
        });
    }

    createTicket(): void {
        if (this.canSelectRequester && this.requesterMode === 'other' && !this.newTicketRequesterId) {
            this.error = 'Выберите сотрудника из списка.';
            return;
        }
        const typeId = Number(this.newTicketTypeId);
        const selectedType = this.ticketTypes.find(type => type.id === typeId);
        const formData = this.createTicketForm?.getSubmission();
        if (!selectedType || !Number.isInteger(typeId) || !this.selectedCreateForm || !formData) {
            this.error = 'Заполните обязательные поля формы и выберите тип заявки.';
            this.createTicketForm?.validate();
            return;
        }

        const request: PortalTicketRequest = {
            title: formData.title.trim(),
            description: formData.description.trim(),
            requester: this.auth.getLogin(),
            type: selectedType.name,
            typeId,
            priority: formData.priority,
            fields: formData.fields,
            ...(formData.assetId ? { assetId: formData.assetId } : {}),
            ...(this.canSelectRequester && this.requesterMode === 'other' && this.newTicketRequesterId ? { requesterId: Number(this.newTicketRequesterId) } : {}),
        };
        this.isSubmitting = true;
        this.error = '';
        this.ticketsApi.createPortalTicket(request).subscribe({
            next: ticket => {
                const finish = (attachmentError?: { error?: { detail?: string }; message?: string }) => {
                    this.tickets = [ticket, ...this.tickets];
                    this.selected = ticket;
                    this.showCreateForm = false;
                    this.notice = `Заявка ${ticket.ticketNumber || ticket.id} создана.`;
                    this.isSubmitting = false;
                    if (attachmentError) {
                        const detail = attachmentError.error?.detail ?? attachmentError.message ?? 'неизвестная ошибка';
                        this.error = `Заявка создана, но вложения из формы не прикреплены: ${detail}`;
                    }
                    this.changeDetector.markForCheck();
                };
                if (!formData.files.length) {
                    finish();
                    return;
                }
                this.ticketsApi.addTicketComment(ticket.id, {
                    author: this.auth.getLogin(),
                    message: 'Вложения из формы заявки',
                    internal: false,
                }, formData.files).subscribe({
                    next: () => finish(),
                    error: err => finish(err),
                });
            },
            error: err => {
                this.error = err?.error?.detail ?? err.message;
                this.isSubmitting = false;
                this.changeDetector.markForCheck();
            },
        });
    }

    select(ticket: Ticket): void {
        this.closeActivityPanel();
        this.selected = { ...ticket, comments: [], history: [] };
        this.repairResult = 'В эксплуатацию';
        this.repairToUserId = null;
        this.repairToWarehouseCode = null;
        this.repairUserQuery = '';
        if (ticket.type === 'Тикет на ремонт' && ticket.assetId) {
            this.ticketsApi.getAssetDetails(ticket.assetId).subscribe({
                next: asset => {
                    this.repairToUserId = asset.assignedUserId ?? null;
                    this.repairToWarehouseCode = asset.warehouseCode ?? null;
                    if (asset.assignedUserId != null) {
                        const user = this.users.find(candidate => candidate.id === asset.assignedUserId);
                        if (user) this.repairUserQuery = this.repairUserLabel(user);
                    }
                    this.changeDetector.markForCheck();
                },
            });
        }
        this.selectedFormDefinition = null;
        if (ticket.typeId) {
            this.ticketsApi.getFormTemplate(String(ticket.typeId)).subscribe({
                next: form => {
                    if (this.selected?.id !== ticket.id) return;
                    this.selectedFormDefinition = form;
                    this.changeDetector.markForCheck();
                },
                error: err => {
                    if (this.selected?.id !== ticket.id) return;
                    this.error = err?.error?.detail ?? err.message ?? 'Не удалось загрузить схему полей заявки.';
                    this.changeDetector.markForCheck();
                },
            });
        }
        this.repairDescription = '';
        this.assigneeDraft = '';
        this.priorityDraft = ticket.priority;
        this.loadingComments = true;
        this.loadingOlderComments = false;
        this.loadingOlderHistory = false;
        this.commentsOffset = 0;
        this.historyOffset = 0;
        this.commentsHaveOlder = false;
        this.historyHasOlder = false;
        this.showJumpToLatest = false;
        this.loadHistory(ticket.id);
        this.ticketsApi.getTicketCommentsPage(ticket.id, 0, this.timelinePageSize).subscribe({
            next: comments => {
                if (this.selected?.id === ticket.id) {
                    this.selected.comments = comments;
                    this.loadingComments = false;
                    this.commentsOffset = comments.length;
                    this.commentsHaveOlder = comments.length === this.timelinePageSize;
                    this.changeDetector.markForCheck();
                    this.scrollCommentsToBottom(ticket.id);
                }
            },
            error: err => {
                if (this.selected?.id === ticket.id) {
                    this.error = err.message;
                    this.loadingComments = false;
                    this.changeDetector.markForCheck();
                }
            },
        });
    }

    fieldsForTicket(ticket: Ticket): { id: string; name: string; value: string }[] {
        return (this.selectedFormDefinition?.fields ?? [])
            .filter(field => !field.immutable && ticket.fields && Object.hasOwn(ticket.fields, field.id))
            .map(field => ({ id: field.id, name: field.name, value: String(ticket.fields![field.id] ?? '') }));
    }

    openActivityPanel(panel: 'history' | 'comments'): void {
        if (!this.selected) return;
        this.activityPanel = panel;
        this.showJumpToLatest = false;
        requestAnimationFrame(() => {
            this.activityModalCloseButton?.nativeElement.focus();
            if (panel === 'comments' && this.modalCommentsScroller) {
                const element = this.modalCommentsScroller.nativeElement;
                element.scrollTop = element.scrollHeight;
            } else if (panel === 'history' && this.modalHistoryScroller) {
                const element = this.modalHistoryScroller.nativeElement;
                element.scrollTop = element.scrollHeight;
            }
        });
    }

    closeActivityPanel(): void {
        this.activityPanel = null;
        this.showJumpToLatest = false;
    }

    @HostListener('document:keydown.escape')
    onEscape(): void {
        if (this.activityPanel) this.closeActivityPanel();
    }

    onCommentsScroll(event?: Event): void {
        const element = (event?.currentTarget as HTMLDivElement | null) ?? this.commentsScroller?.nativeElement;
        if (!element) return;
        this.showJumpToLatest = element.scrollHeight - element.clientHeight - element.scrollTop > 120;
        if (element.scrollTop <= 24) this.loadOlderComments(element);
    }

    onHistoryScroll(event?: Event): void {
        const element = (event?.currentTarget as HTMLDivElement | null) ?? this.historyScroller?.nativeElement;
        if ((element?.scrollTop ?? 1) <= 24) this.loadOlderHistory(element);
    }

    scrollCommentsToLatest(): void {
        const element = (this.activityPanel === 'comments'
            ? this.modalCommentsScroller?.nativeElement
            : this.commentsScroller?.nativeElement);
        if (!element) return;
        element.scrollTo({ top: element.scrollHeight, behavior: 'smooth' });
        this.showJumpToLatest = false;
    }

    private scrollCommentsToBottom(ticketId: string): void {
        requestAnimationFrame(() => {
            if (this.selected?.id !== ticketId) return;
            const element = this.activityPanel === 'comments'
                ? this.modalCommentsScroller?.nativeElement
                : this.commentsScroller?.nativeElement;
            if (!element) return;
            element.scrollTop = element.scrollHeight;
            this.showJumpToLatest = false;
        });
    }

    private loadOlderComments(element?: HTMLDivElement): void {
        if (!this.selected || !this.commentsHaveOlder || this.loadingOlderComments) return;
        const ticketId = this.selected.id;
        const previousHeight = element?.scrollHeight ?? 0;
        const previousTop = element?.scrollTop ?? 0;
        this.loadingOlderComments = true;
        this.ticketsApi.getTicketCommentsPage(ticketId, this.commentsOffset, this.timelinePageSize).subscribe({
            next: olderComments => {
                if (this.selected?.id !== ticketId) return;
                this.selected.comments = [...olderComments, ...(this.selected.comments ?? [])];
                this.commentsOffset += olderComments.length;
                this.commentsHaveOlder = olderComments.length === this.timelinePageSize;
                this.loadingOlderComments = false;
                this.changeDetector.markForCheck();
                requestAnimationFrame(() => {
                    if (this.selected?.id !== ticketId || !element) return;
                    const scroller = element;
                    scroller.scrollTop = previousTop + scroller.scrollHeight - previousHeight;
                });
            },
            error: err => {
                if (this.selected?.id !== ticketId) return;
                this.loadingOlderComments = false;
                this.error = err.message;
                this.changeDetector.markForCheck();
            },
        });
    }

    private loadOlderHistory(element?: HTMLDivElement): void {
        if (!this.selected || !this.historyHasOlder || this.loadingOlderHistory) return;
        const ticketId = this.selected.id;
        const previousHeight = element?.scrollHeight ?? 0;
        const previousTop = element?.scrollTop ?? 0;
        this.loadingOlderHistory = true;
        this.ticketsApi.getTicketHistoryPage(ticketId, this.historyOffset, this.timelinePageSize).subscribe({
            next: olderHistory => {
                if (this.selected?.id !== ticketId) return;
                this.selected.history = [...olderHistory.reverse(), ...(this.selected.history ?? [])];
                this.historyOffset += olderHistory.length;
                this.historyHasOlder = olderHistory.length === this.timelinePageSize;
                this.loadingOlderHistory = false;
                this.changeDetector.markForCheck();
                requestAnimationFrame(() => {
                    if (this.selected?.id !== ticketId || !element) return;
                    const scroller = element;
                    scroller.scrollTop = previousTop + scroller.scrollHeight - previousHeight;
                });
            },
            error: err => {
                if (this.selected?.id !== ticketId) return;
                this.loadingOlderHistory = false;
                this.error = err.message;
                this.changeDetector.markForCheck();
            },
        });
    }
    assign(): void {
      if (!this.selected || !this.assigneeDraft) return;
      const assigneeId = this.ticketsApi.resolveAssigneeId(this.assigneeDraft);
      if (assigneeId == null) {
        this.error = 'Не удалось определить ID исполнителя из очереди.';
        return;
      }
      this.error = '';
      this.ticketsApi.assignTicket(this.selected.id, assigneeId).subscribe({ next: ticket => { this.updateTicket(ticket); this.notice = `Назначен исполнитель: ${ticket.assignee}.`; this.changeDetector.markForCheck(); }, error: err => { this.error = err?.error?.detail ?? err.message; this.changeDetector.markForCheck(); } });
    }
    changePriority(): void {
      if (!this.selected || !this.priorityDraft) return;
      this.ticketsApi.changeTicketPriority(this.selected.id, this.priorityDraft).subscribe({ next: ticket => { this.updateTicket(ticket); this.notice = `Критичность изменена на «${ticket.priority}».`; this.changeDetector.markForCheck(); }, error: err => { this.error = err.message; this.changeDetector.markForCheck(); } });
    }
    changeStatus(statusId: number): void {
      if (!this.selected || !this.availableStatuses.some(status => status.statusId === statusId)) return;
      this.ticketsApi.changeTicketStatus(this.selected.id, statusId).subscribe({ next: ticket => { this.updateTicket(ticket); this.notice = `Статус изменен на «${ticket.status}».`; this.changeDetector.markForCheck(); }, error: err => { this.error = err.message; this.changeDetector.markForCheck(); } });
    }
    addComment(): void {
        if (!this.selected || !this.commentText.trim() || this.isSendingComment) return;
        const ticketId = this.selected.id;
        this.isSendingComment = true;
        this.ticketsApi.addTicketComment(ticketId, { author: this.auth.getLogin() || 'Инженер ТП', message: this.commentText.trim(), internal: this.internalComment }, [...this.attachments]).subscribe({
            next: comment => {
                if (this.selected?.id === ticketId) {
                    this.selected.comments = [...(this.selected.comments ?? []), comment];
                    this.commentsOffset++;
                    this.commentText = '';
                    this.attachments = [];
                    this.internalComment = false;
                    if (this.attachmentInput) this.attachmentInput.value = '';
                    this.changeDetector.markForCheck();
                    this.scrollCommentsToBottom(ticketId);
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
    pickAttachments(event: Event): void {
        this.attachmentInput = event.target as HTMLInputElement;
        this.attachments = Array.from(this.attachmentInput.files ?? []);
    }
    downloadAttachment(attachment: TicketAttachment): void {
        if (!this.selected) return;
        this.ticketsApi.downloadTicketAttachment(this.selected.id, attachment).subscribe({
            next: blob => saveTicketAttachment(blob, attachment.fileName),
            error: err => { this.error = err.message; this.changeDetector.markForCheck(); },
        });
    }
    escalate(): void {
        if (!this.selected || this.isEscalating || this.selected.escalationState === 'Pending') return;

        const ticketRef = this.selected.ticketNumber || this.selected.id;
        this.isEscalating = true;
        this.error = '';
        this.notice = '';
        this.ticketsApi.escalateTicket(ticketRef, 'Инженер ТП').subscribe({
            next: () => {
                this.isEscalating = false;
                this.notice = 'Заявка успешно эскалирована.';
                this.load(false);
                this.changeDetector.markForCheck();
            },
            error: error => {
                this.isEscalating = false;
                this.error = escalationErrorMessage(error);
                this.changeDetector.markForCheck();
            },
        });
    }
    autoAssign(): void {
        if (!this.selected || this.isAssigning) return;
        this.isAssigning = true;
        this.error = '';
        this.ticketsApi.autoAssignTicket(this.selected.id).subscribe({
            next: result => {
                this.isAssigning = false;
                this.notice = `Заявка ${result.ticketId} распределена: ${result.assigneeName} (открытых заявок: ${result.openTicketsCount}).`;
                this.changeDetector.markForCheck();
                this.load(false);
            },
            error: err => {
                this.isAssigning = false;
                this.error = err?.error?.detail ?? err.message;
                this.changeDetector.markForCheck();
            },
        });
    }
    closeRepair(): void {
        if (!this.selected) return;
        this.closeRepairError = '';
        if (!this.repairDescription.trim()) {
            this.closeRepairError = 'Опишите, что ремонтировалось и что менялось.';
            this.changeDetector.markForCheck();
            return;
        }
        if (this.repairResult === 'В эксплуатацию' && !this.repairToUserId) {
            this.closeRepairError = 'Для возврата в эксплуатацию выберите сотрудника.';
            this.changeDetector.markForCheck();
            return;
        }
        if (this.repairResult === 'На склад' && !this.repairToWarehouseCode) {
            this.closeRepairError = 'Для возврата на склад выберите склад.';
            this.changeDetector.markForCheck();
            return;
        }
        this.ticketsApi.closeRepairTicket(this.selected.id, {
            result: this.repairResult,
            workDescription: this.repairDescription,
            repairToUserId: this.repairToUserId,
            repairToWarehouseCode: this.repairToWarehouseCode,
        }).subscribe({ next: ticket => { this.updateTicket(ticket); this.repairToUserId = null; this.repairToWarehouseCode = null; this.notice = 'Тикет на ремонт закрыт.'; this.changeDetector.markForCheck(); }, error: err => { this.error = err.message; this.changeDetector.markForCheck(); } });
    }

    repairUserLabel(user: UserRecord): string {
        const name = user.fullName || user.username;
        const details = [user.username, user.email, user.department].filter(Boolean);
        return details.length ? `${name} · ${details.join(' · ')}` : name;
    }

    selectRepairUser(value: string): void {
        const user = this.users.find(candidate =>
            this.repairUserLabel(candidate).toLocaleLowerCase() === value.trim().toLocaleLowerCase()
            || candidate.fullName.toLocaleLowerCase() === value.trim().toLocaleLowerCase()
            || candidate.username.toLocaleLowerCase() === value.trim().toLocaleLowerCase()
            || candidate.email.toLocaleLowerCase() === value.trim().toLocaleLowerCase());
        this.repairToUserId = user?.id ?? null;
    }

    onRepairResultChange(): void {
        // Values remain available for switching outcomes; closeRepair sends only fields
        // applicable to the selected outcome.
    }

    private updateTicket(ticket: Ticket): void {
        this.tickets = this.tickets.map(item => item.id === ticket.id ? ticket : item);
        this.selected = {
            ...ticket,
            comments: this.selected?.comments ?? [],
            history: this.selected?.history ?? [],
        };
        this.loadHistory(ticket.id);
    }
    onQueueFiltersChange(): void {
        this.load();
    }
    onStatusSelectionChange(statusCodes: string[]): void {
        this.selectedStatusCodes = statusCodes;
        this.load();
    }
    private load(resetSelection = true): void {
        const includeClosed = this.selectedStatusCodes.includes('closed');
        this.ticketsApi.getTickets(includeClosed, this.selectedStatusCodes, this.query).subscribe({ next: tickets => {
        this.tickets = tickets;
        if (resetSelection) this.selected = null;
        else if (this.selected) {
            const refreshedTicket = tickets.find(ticket => ticket.id === this.selected?.id);
            if (refreshedTicket) this.updateTicket(refreshedTicket);
        }
        if (this.pendingTicketId !== null) {
            const ticket = tickets.find(item => item.id === String(this.pendingTicketId));
            if (ticket) {
                this.pendingTicketId = null;
                this.select(ticket);
            }
        }

        this.changeDetector.markForCheck();
    }, error: err => {
        if (err.status === 403) {
            this.tickets = [];
            this.selected = null;
        }
        this.error = err.error?.detail ?? err.message;
        this.changeDetector.markForCheck();
    } }); }
    private loadHistory(ticketId: string): void {
        this.loadingHistory = true;
        this.loadingOlderHistory = false;
        this.historyOffset = 0;
        this.historyHasOlder = false;
        if (this.selected?.id === ticketId) this.selected.history = [];
        this.ticketsApi.getTicketHistoryPage(ticketId, 0, this.timelinePageSize).subscribe({
            next: history => {
                if (this.selected?.id === ticketId) {
                    this.selected.history = history.reverse();
                    this.historyOffset = history.length;
                    this.historyHasOlder = history.length === this.timelinePageSize;
                    this.loadingHistory = false;
                    this.changeDetector.markForCheck();
                    requestAnimationFrame(() => {
                        if (this.selected?.id === ticketId && this.historyScroller) {
                            const element = this.historyScroller.nativeElement;
                            element.scrollTop = element.scrollHeight;
                        }
                    });
                }
            },
            error: err => {
                if (this.selected?.id === ticketId) {
                    this.error = err.message;
                    this.loadingHistory = false;
                    this.changeDetector.markForCheck();
                }
            },
        });
    }
}

function escalationErrorMessage(error: unknown): string {
    if (error instanceof HttpErrorResponse) {
        const body: unknown = error.error;
        if (typeof body === 'object' && body !== null) {
            if ('detail' in body && typeof body.detail === 'string') return body.detail;
            if ('title' in body && typeof body.title === 'string') return body.title;
        }
        if (typeof body === 'string' && body.trim()) return body;
    }
    if (error instanceof Error && error.message) return error.message;
    return 'Не удалось повысить критичность и эскалировать заявку.';
}
