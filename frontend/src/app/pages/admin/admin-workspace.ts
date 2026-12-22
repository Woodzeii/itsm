import { CommonModule } from '@angular/common';
import { ChangeDetectorRef, Component, HostListener, OnInit, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { CdkDragDrop, DragDropModule, moveItemInArray } from '@angular/cdk/drag-drop';
import { finalize, map } from 'rxjs';
import { SettingsPage, settingsGroups, settingsPages } from './settings-sections';
import { WorkspaceService } from '../../core/workspace/workspace.service';
import { escalationLabels, AdminSettings, AutoAssignmentRole, CriticalityLevelOption, EscalationHistoryRecord, EscalationManagerOption, EscalationPolicy, FormFieldDefinition, ReportDetail, ReportSummary, TenantUserQuota, TicketFormDefinition, TicketFormType, TicketType, UserRecord } from '../../core/workspace/workspace.models';
import { AdminService } from '../../core/admin/admin.service';
import { AuditLogEntry, RoleSummary, UpdateAdminUserRequest, UserSummary } from '../../core/admin/admin.models';
import { TenantUserQuotaService } from '../../core/workspace/tenant-user-quota.service';
import { AuthService } from '../../core/auth/auth.service';
import { PasswordRequirementsService } from '../../core/auth/password-requirements.service';
import { HttpWorkspaceApiService } from '../../core/workspace/http-workspace-api.service';
import { DictionaryApiService } from '../../core/dictionaries/dictionary.service';
import { DictionaryDto, DictionaryValueDto } from '../../core/dictionaries/dictionary.models';

type AdminSection = 'settings' | 'forms' | 'escalations' | 'reports' | 'users';
interface SettingsSnapshot {
    settings: AdminSettings;
    ticketTypes: TicketType[];
    archivedTicketTypes: TicketType[];
    allowAdminsCreateAdmins: boolean;
    twoFactorMode: 'all' | 'admins' | 'optional';
    twoFactorGraceDays: number;
    manualAssignerUserId: number | null;
    serviceDeskHeadUserId: number | null;
}

@Component({
    selector: 'app-admin-workspace',
    standalone: true,
    imports: [CommonModule, DragDropModule, FormsModule, RouterLink],
    template: `
    <section class="page">
      <header class="heading"><div>@if (section !== 'settings') { <p class="eyebrow">Администрирование</p> }<h1>{{ pageTitle }}</h1></div></header>
      @if (error) { <p class="feedback error">{{ error }}</p> }
      @if (notice) { <p class="feedback success">{{ notice }}</p> }

      @if (section === 'settings' && settings) {
        <div class="settings-layout">
          <nav class="settings-sidebar panel" aria-label="Разделы настроек">
            <input type="search" aria-label="Поиск по настройкам" placeholder="Поиск по настройкам" [(ngModel)]="settingsSearch" />
            @for (group of filteredSettingsGroups; track group.name) {
              <h3>{{ group.name }}</h3>
              @for (key of group.pages; track key) {
                <a [routerLink]="key === 'general' ? '/admin/settings' : '/admin/settings/' + key"
                   [attr.aria-current]="page === key ? 'page' : null">
                  <svg class="settings-icon" viewBox="0 0 24 24" aria-hidden="true"><path [attr.d]="pages[key][2]"/></svg>
                  <span>{{ pages[key][0] }}</span>
                </a>
              }
            } @empty { <p>Разделы не найдены</p> }
          </nav>
          <section class="settings-panel panel">
            <header><h2>{{ pages[page][0] }}</h2><p>{{ pages[page][1] }}</p></header>
            @if (slaReadOnly) { <p class="field-note">Настройка SLA ограничена владельцем тенанта.</p> }
            <fieldset class="settings-fields" [disabled]="!ready || settingsSaving || savingTenantPolicy || slaReadOnly">
              @switch (page) {
                  @case ('audit') {
                    <div class="schedule-line">
                      <input type="search" aria-label="Поиск по журналу" placeholder="Автор, раздел или значение" [(ngModel)]="auditSearch">
                      <button class="quiet" type="button" [disabled]="auditLoading" (click)="loadAudit()">Обновить</button>
                    </div>
                    @if (auditLoading) { <p role="status">Загружаем журнал…</p> }
                    @else {
                      @for (event of filteredAudit; track event.id) {
                        <details class="audit-item">
                          <summary>{{ event.createdAt | date:'dd.MM.yyyy HH:mm:ss' }} · {{event.userFullName || 'Система'}} · {{event.action}}</summary>
                          @for (change of event.changes; track change.label) {
                            <p><strong>{{change.label}}</strong> {{change.before}} → {{change.after}}</p>
                          }
                        </details>
                      } @empty { <p>Записей не найдено</p> }
                    }
                  }
                  @case ('admin-rights') {
                    @if (tenantPolicyLoading) { <p class="field-note" role="status">Загружаем текущее значение настройки…</p> }
                    @else if (tenantPolicyError) { <p class="field-note error" role="alert">{{ tenantPolicyError }}</p> }
                    @else {
                      <label class="policy-toggle"><input type="checkbox" name="allowAdminsCreateAdmins" [checked]="allowAdminsCreateAdmins" (change)="onTenantPolicyToggle($event)" [disabled]="!canManageAdminCreationSetting || savingTenantPolicy" /><span><strong>Разрешить администраторам создавать администраторов</strong><small>Если выключено, создать пользователя с ролью «Администратор» сможет только владелец тенанта.</small></span></label>
                      @if (!canManageAdminCreationSetting) { <p class="field-note">Настройку может изменять только владелец тенанта.</p> }
                    }
                  }
                  @case ('security') {
                    @if (tenantPolicyLoading) { <p class="field-note" role="status">Загружаем политики безопасности…</p> }
                    @else if (tenantPolicyError) { <p class="field-note error" role="alert">{{ tenantPolicyError }}</p> }
                    @else {
                      <div class="field-grid"><label>Режим 2FA<select name="twoFactorMode" [(ngModel)]="twoFactorMode" [disabled]="!canManageAdminCreationSetting || savingTenantPolicy"><option value="all">Обязательно для всех сотрудников (рекомендуется)</option><option value="admins">Обязательно только для администраторов</option><option value="optional">Необязательно, по желанию пользователя</option></select></label><label>Льготный период<select name="twoFactorGraceDays" [(ngModel)]="twoFactorGraceDays" [disabled]="twoFactorMode === 'optional' || !canManageAdminCreationSetting || savingTenantPolicy"><option [ngValue]="0">Без отсрочки — мгновенно</option><option [ngValue]="3">3 дня</option><option [ngValue]="7">7 дней</option></select></label></div>
                      @if (!canManageAdminCreationSetting) { <p class="field-note">Политики безопасности может изменять только владелец тенанта.</p> }
                    }
                  }
                  @case ('general') {
                    <div class="field-grid">
                      <label>Назначение исполнителя<select name="assignment" [(ngModel)]="settings.assignmentMode"><option value="automatic">Автоматическое: минимальная открытая очередь</option><option value="manual">Ручное</option></select></label>
                      @if (settings.assignmentMode === 'manual') { <label>Ответственный за ручное назначение<select name="manualAssigner" [(ngModel)]="manualAssignerUserId"><option [ngValue]="null">Любой администратор или менеджер</option>@for (user of assignerOptions; track user.id) { <option [ngValue]="user.id">{{ user.fullName }}</option> }</select></label> }
                    </div>
                    <fieldset class="assignment-options">
                      <legend>Роли для автораспределения</legend>
                      <div class="assignment-roles">
                        @for (role of autoAssignmentRoleOptions; track role.code) {
                          <label>
                            <input type="checkbox" [checked]="settings.autoAssignmentRoles?.includes(role.code)"
                              (change)="setAutoAssignmentRole(role.code, $any($event.target).checked)" />
                            {{ role.label }}
                          </label>
                        }
                      </div>
                      @if (!settings.autoAssignmentRoles?.length) {
                        <p class="field-note" role="status">Выберите хотя бы одну роль.</p>
                      }
                    </fieldset>
                    <fieldset class="assignment-options">
                      <legend>Исключения из автораспределения</legend>
                      <p class="field-note">Выбранные сотрудники не получают заявки автоматически. Их можно назначить вручную, если это разрешено их ролью.</p>
                      <div class="inline">
                        <select aria-label="Сотрудник для исключения" name="excludedUser" [(ngModel)]="excludedUserDraft">
                          <option [ngValue]="null">Выберите сотрудника</option>
                          @for (user of exclusionOptions; track user.id) {
                            <option [ngValue]="user.id">{{ user.fullName }} ({{ user.username }})</option>
                          }
                        </select>
                        <button class="quiet" type="button" [disabled]="excludedUserDraft === null" (click)="addAutoAssignmentExclusion()">Исключить</button>
                      </div>
                      @if (settings.autoAssignmentExcludedUserIds?.length) {
                        <ul class="assignment-exclusions">
                          @for (userId of settings.autoAssignmentExcludedUserIds; track userId) {
                            <li>
                              <span>{{ exclusionName(userId) }}</span>
                              <button class="quiet" type="button" [attr.aria-label]="'Убрать из исключений: ' + exclusionName(userId)"
                                (click)="removeAutoAssignmentExclusion(userId)">Убрать</button>
                            </li>
                          }
                        </ul>
                      }
                    </fieldset>
                  }
                  @case ('head') {
                    <div class="field-grid">
                      <label>Руководитель эскалаций по умолчанию<select name="serviceDeskHead" [(ngModel)]="serviceDeskHeadUserId"><option [ngValue]="null" disabled>Выберите руководителя</option>@for (manager of serviceDeskHeadOptions; track manager.id) { <option [ngValue]="manager.id">{{ manager.fullName }}</option> }</select></label>
                      <a routerLink="/admin/escalation-policies">Правила по типам заявок →</a>
                    </div>
                  }
                  @case ('schedule') {
                    <div class="field-grid">
                      <label class="check"><input type="checkbox" name="slaEnabled" [(ngModel)]="settings.slaEnabled" /> SLA включён в системе</label>
                      <label>Учёт SLA<select name="slaMode" [(ngModel)]="settings.slaMode"><option value="24/7">Круглосуточно</option><option value="working-hours">По рабочему графику</option></select></label>
                      @if (settings.slaMode === 'working-hours' && settings.calendar; as calendar) {
                        <label>Часовой пояс<input list="time-zones" [(ngModel)]="calendar.timeZone"></label>
                        <datalist id="time-zones">@for (zone of timeZones; track zone) { <option [value]="zone"></option> }</datalist>
                      }
                    </div>
                    @if (settings.slaMode === 'working-hours' && settings.calendar; as calendar) {
                      <ng-template #intervals let-periods>
                        @for (period of periods; track period; let i = $index) {
                          <input type="time" aria-label="Начало" [(ngModel)]="period.start">
                          <input type="time" aria-label="Окончание" [(ngModel)]="period.end">
                          <button class="quiet" type="button" aria-label="Убрать интервал" (click)="periods.splice(i,1)">×</button>
                        } @empty { <span>Выходной</span> }
                        <button class="quiet" type="button" (click)="periods.push({start:'09:00',end:'18:00'})">+ Интервал</button>
                      </ng-template>
                      <p>Для перерыва добавьте второй интервал. День без интервалов считается выходным.</p>
                      @for (day of weekDays; track day) {
                        <div class="schedule-line"><strong>{{ day }}</strong>
                          <ng-container *ngTemplateOutlet="intervals; context: {$implicit: calendar.week[day]}" />
                        </div>
                      }
                      <h3>Исключения по датам</h3>
                      <label>Месяц<input type="month" [(ngModel)]="calendarMonth"></label>
                      <div class="calendar-month">
                        @for (day of weekDays; track day) { <strong>{{ day }}</strong> }
                        @for (day of monthDays; track $index) {
                          @if (day) {
                            <button type="button" class="quiet" [class.exception]="exceptionLabel(day)"
                              [attr.aria-label]="day + ' ' + exceptionLabel(day)" (click)="newHoliday = day">
                              {{day.slice(-2)}} <small>{{ exceptionLabel(day) }}</small>
                            </button>
                          } @else { <span></span> }
                        }
                      </div>
                      <div class="schedule-line">
                        <input type="date" aria-label="Дата исключения" [(ngModel)]="newHoliday">
                        <button class="quiet" type="button" [disabled]="!newHoliday" (click)="addException()">Добавить дату</button>
                      </div>
                      @for (item of calendar.exceptions; track item.date; let i = $index) {
                        <div class="schedule-line"><strong>{{ item.date | date:'dd.MM.yyyy' }}</strong>
                          <ng-container *ngTemplateOutlet="intervals; context: {$implicit: item.periods}" />
                          <button class="quiet" type="button" (click)="calendar.exceptions.splice(i,1)">Убрать дату</button>
                        </div>
                      }
                    }
                  }
                  @case ('reports') {
                    <div class="matrix-scroll">
                      <table class="settings-matrix">
                        <thead><tr><th>Действие</th>@for (role of deskRoles; track role.code) { <th>{{role.name}}</th> }</tr></thead>
                        <tbody>@for (action of deskActions; track action.key) {
                          <tr><th>{{action.name}}</th>@for (role of deskRoles; track role.code) {
                            <td>
                              @if (action.roles.includes(role.code)) {
                                <input type="checkbox" [attr.aria-label]="action.name + ' · ' + role.name"
                                  [disabled]="!canManageAdminCreationSetting"
                                  [checked]="action.key === 'reports' ? settings.reportAccessRoles?.includes(role.code) : !settings.disabledDeskPermissions?.includes(action.key + '.' + role.code)"
                                  (change)="togglePermission(action.key, role.code, $event)">
                              } @else { <span title="Недоступно для этой роли">—</span> }
                            </td>
                          }</tr>
                        }</tbody>
                      </table>
                    </div>
                    <p>Права на отчёты включают сводку, детализацию и CSV. Управление SLA включает типы заявок, календарь, критичность и статусы.</p>
                  }
                  @case ('criticality') {
                    <div class="list-editor">@for (level of settings.criticalities; track $index; let index = $index) { <label>Уровень {{ index + 1 }}<div class="inline"><input [name]="'priority-' + index" [ngModel]="settings.criticalities[index]" (ngModelChange)="renameCriticality(index,$event)" />@if ((settings.criticalityLevels?.[index]?.assignedTicketCount ?? 0) > 0) { <small class="field-note">Используется в заявках</small> }<button class="icon-action" type="button" [attr.aria-label]="'Удалить уровень ' + settings.criticalities[index]" [title]="criticalityDeleteHint(index)" [disabled]="isCriticalityLocked(index)" (click)="removeCriticality(index)">×</button></div></label> }</div>
                    <div class="inline add-row"><input name="newCriticality" [(ngModel)]="newCriticality" placeholder="Новый уровень критичности" [disabled]="settings.criticalities.length >= (settings.maxCriticalityLevels ?? 5)" /><button class="quiet" type="button" [disabled]="settings.criticalities.length >= (settings.maxCriticalityLevels ?? 5) || !newCriticality.trim()" (click)="addCriticality()">Добавить уровень</button>@if (settings.criticalities.length >= (settings.maxCriticalityLevels ?? 5)) { <small class="field-note">Достигнут лимит {{ settings.maxCriticalityLevels ?? 5 }} уровней</small> }</div>
                  }
                  @case ('statuses') {
                    <h3>Схема переходов</h3>
                    <p>Выберите исходный статус слева. Справа нажмите статус, чтобы добавить или убрать переход.</p>
                    <div class="workflow-map">
                      <div>@for (status of settings.statuses; track status; let i = $index) {
                        <button type="button" [attr.aria-pressed]="sourceIndex === i" (click)="sourceIndex = i">
                          {{status.name}} · {{status.ticketCount ?? 0}}
                          @if (status.pausesSla) { <small>Пауза SLA</small> }
                        </button>
                      }</div>
                      @if (settings.statuses[sourceIndex]; as source) {
                        <strong>{{ source.name }} →</strong>
                        <div>@for (target of settings.statuses; track target) {
                          @if (target !== source && target.name !== 'Открыта' && source.name !== 'Закрыта') {
                            <button type="button" [attr.aria-pressed]="settings.statusTransitions[source.name]?.includes(target.name) ?? false"
                              (click)="changeEdge(source.name,target.name)">
                              {{ settings.statusTransitions[source.name]?.includes(target.name) ? '→' : '+' }} {{target.name}}
                            </button>
                          }
                        }</div>
                      }
                    </div>
                    @if (workflowError) { <p class="feedback error" role="alert">{{workflowError}}</p> }
                    <h3>Свойства статусов</h3>
                    <div class="status-list">@for (status of settings.statuses; track $index; let index = $index) { <div class="status-row"><input [name]="'status-' + index" [ngModel]="status.name" (change)="renameStatus(index, $event)" [disabled]="status.immutable" /><label class="check"><input type="checkbox" [name]="'pause-' + index" [(ngModel)]="status.pausesSla" /> Приостанавливает SLA</label>@if (!status.immutable) { <button class="icon-action" type="button" aria-label="Удалить статус" [disabled]="!!status.ticketCount" (click)="removeStatus(index)">×</button> }</div> }</div>
                    <div class="inline add-row"><input name="newStatus" [(ngModel)]="newStatus" placeholder="Дополнительный статус" /><button class="quiet" type="button" [disabled]="!newStatus.trim()" (click)="addStatus()">Добавить статус</button></div>
                    <div class="transition-matrix"><h3>Допустимые переходы</h3>@for (source of settings.statuses; track source.name) { <div class="transition-row"><strong>{{ source.name }}</strong><div>@for (target of settings.statuses; track target.name) { <label class="check"><input type="checkbox" [name]="'transition-' + source.name + '-' + target.name" [checked]="settings.statusTransitions[source.name]?.includes(target.name)" [disabled]="source.name === target.name || source.name === 'Закрыта' || target.name === 'Открыта'" (change)="toggleStatusTransition(source.name,target.name,$event)" /> {{ target.name }}</label> }</div></div> }</div>
                  }
                  @case ('ticket-types') {
                    <p class="field-note sla-guidance">Укажите время в минутах отдельно для каждого типа заявки и уровня критичности. Например: 60 — 1 час на реакцию, 240 — 4 часа на решение.</p>
                    <div class="schedule-line">
                      <label>Создание заявки (местное время)<input type="datetime-local" [(ngModel)]="previewStart" (ngModelChange)="previewResult = ''"></label>
                      <span>Выберите «Рассчитать» в ячейке. Используется сохранённый календарь.</span>
                    </div>
                    @if (previewResult) { <p role="status">{{previewResult}}</p> }
                    <div class="type-toolbar"><button class="quiet" type="button" (click)="openTicketTypeEditor()">+ Добавить тип заявки</button></div>
                    <div class="matrix-scroll">
                      <table class="settings-matrix">
                        <thead><tr><th>Тип заявки</th>@for (level of settings.criticalities; track level) { <th>{{level}}</th> }</tr></thead>
                        <tbody>@for (type of ticketTypes; track type.id) {
                          <tr><th><div class="type-top"><div class="type-name"><strong>{{ type.name }}</strong>@if (type.builtIn || type.repair) { <span class="builtin">Встроенный тип</span> }</div><label class="check"><input type="checkbox" [name]="'portal-' + type.id" [(ngModel)]="type.portalAvailable" [disabled]="type.builtIn || type.repair" (ngModelChange)="ticketTypeChangesDirty = true" /> Доступен на портале</label><label class="check"><input type="checkbox" [name]="'type-sla-' + type.id" [(ngModel)]="type.slaEnabled" (ngModelChange)="ticketTypeChangesDirty = true" /> SLA включён</label><div class="type-actions">@if (!type.builtIn && !type.repair) { <button class="icon-button" type="button" [attr.aria-label]="'Редактировать тип ' + type.name" (click)="openTicketTypeEditor(type)">✎</button><button class="remove-type" type="button" [disabled]="(type.activeTicketCount ?? 0) > 0" [title]="(type.activeTicketCount ?? 0) > 0 ? 'Тип используется в активных заявках и не может быть удалён' : 'Архивировать тип'" (click)="archiveType(type)">Архивировать</button> }</div></div>
                            <select aria-label="Копировать нормативы из типа" #source (change)="copySla(type,source.value); source.value=''">
                              <option value="">Копировать из…</option>
                              @for (other of ticketTypes; track other.id) { @if (type !== other) { <option [value]="other.id">{{other.name}}</option> } }
                            </select>
                          </th>
                          @for (level of settings.criticalities; track level; let first = $first) {
                            <td [class.invalid]="slaError(type,level)">
                              @if (type.slaByCriticality?.[level]; as cell) {
                                <label class="check"><input type="checkbox" [(ngModel)]="cell.disabled" [disabled]="!type.slaEnabled">Без SLA</label>
                                @if (type.slaEnabled && !cell.disabled) {
                                  <label>Реакция, мин<input inputmode="numeric" [(ngModel)]="cell.reaction"></label>
                                  <label>Решение, мин<input inputmode="numeric" [(ngModel)]="cell.resolution"></label>
                                  @if (slaError(type,level); as message) { <small role="alert">{{message}}</small> }
                                  @else if (previewStart && settings.slaEnabled) {
                                    <button type="button" class="quiet" [disabled]="previewLoading" (click)="previewSla(type,level)">Рассчитать</button>
                                  }
                                }
                                @if (first && type.slaEnabled) { <button class="quiet" type="button" (click)="fillSla(type,level)">На все уровни</button> }
                              }
                            </td>
                          }</tr>
                        }</tbody>
                      </table>
                    </div>
                    @if (archivedTicketTypes.length) { <div class="archived-types"><h3>Архив типов заявок ({{ archivedTicketTypes.length }})</h3><p>Восстановление вернёт тип с прежними нормативами после сохранения.</p>@for (type of archivedTicketTypes; track type.id) { <div><span>{{ type.name }}</span><button class="quiet" type="button" (click)="restoreType(type)">Восстановить</button>@if (type.id.startsWith('local-type-')) { <button class="remove-type" type="button" (click)="deleteArchivedType(type)">Убрать черновик</button> }</div> }</div> }
                  }
                  @case ('passwords') {
                    @if (settings.passwordPolicy; as passwordPolicy) {
                      <div class="field-grid">
                        <label>Минимальная длина<input type="number" min="8" name="minLength" [(ngModel)]="passwordPolicy.minLength" /></label>
                        <label>Срок действия, дней (0 — бессрочно)<input type="number" min="0" name="expiryDays" [(ngModel)]="passwordPolicy.expiryDays" /></label>
                        <label>Неудачных попыток до блокировки (0 — отключено)<input type="number" min="0" max="100" name="maxAttempts" [(ngModel)]="passwordPolicy.maxFailedAttempts" /></label>
                        <label>Блокировка, минут<input type="number" min="1" name="lockoutMinutes" [(ngModel)]="passwordPolicy.lockoutMinutes" /></label>
                        <label class="check"><input type="checkbox" name="digit" [(ngModel)]="passwordPolicy.requireDigit" /> Требовать цифру</label>
                        <label class="check"><input type="checkbox" name="lowercase" [(ngModel)]="passwordPolicy.requireLowercase" /> Требовать строчную букву</label>
                        <label class="check"><input type="checkbox" name="uppercase" [(ngModel)]="passwordPolicy.requireUppercase" /> Требовать заглавную букву</label>
                        <label class="check"><input type="checkbox" name="special" [(ngModel)]="passwordPolicy.requireSpecial" /> Требовать спецсимвол</label>
                      </div>
                      @if (passwordPolicyError) { <p class="field-note error" role="alert">{{ passwordPolicyError }}</p> }
                    }
                  }
                  @case ('portal-sla') {
                    <div class="field-grid"><label class="check"><input type="checkbox" [checked]="settings.portalSlaFields.includes('Время реакции')" (change)="togglePortalSla('Время реакции',$event)" /> Время реакции</label><label class="check"><input type="checkbox" [checked]="settings.portalSlaFields.includes('Время решения')" (change)="togglePortalSla('Время решения',$event)" /> Время решения</label></div>
                  }
                }
            </fieldset>
            @if (page !== 'audit') {
            <footer>
              <span role="status">{{ hasUnsavedSettings ? 'Есть несохранённые изменения' : '' }}</span>
              <button class="quiet" type="button" [disabled]="!hasUnsavedSettings || settingsSaving || savingTenantPolicy" (click)="discardSettings()">Отменить</button>
              <button class="primary" type="button" [disabled]="saveDisabled" (click)="saveSettings()">{{ settingsSaving || savingTenantPolicy ? 'Сохранение…' : 'Сохранить' }}</button>
            </footer>
            }
          </section>
        </div>
        @if (ticketTypeEditorOpen && ticketTypeDraft; as draft) {
          <div class="type-modal-backdrop" (click)="closeTicketTypeEditor()">
            <section class="type-modal" role="dialog" aria-modal="true" [attr.aria-label]="editingTicketTypeId ? 'Редактировать тип заявки' : 'Добавить тип заявки'" (click)="$event.stopPropagation()">
              <header><div><p class="eyebrow">Тип заявки</p><h2>{{ editingTicketTypeId ? 'Редактирование типа' : 'Новый тип заявки' }}</h2></div><button class="icon-button" type="button" aria-label="Закрыть" (click)="closeTicketTypeEditor()">×</button></header>
              <div class="type-modal-fields">
                <label>Название<input name="ticketTypeNameDraft" [(ngModel)]="draft.name" (keydown.enter)="$event.preventDefault(); saveTicketTypeDraft()" autofocus /></label>
                <label class="check"><input type="checkbox" name="ticketTypePortalDraft" [(ngModel)]="draft.portalAvailable" /> Доступен на портале</label>
                <label class="check"><input type="checkbox" name="ticketTypeSlaDraft" [(ngModel)]="draft.slaEnabled" /> SLA включён</label>
                <label class="check"><input type="checkbox" [checked]="draft.builtIn || draft.repair" disabled /> Встроенный тип</label>
              </div>
              <footer><button class="quiet" type="button" (click)="closeTicketTypeEditor()">Отмена</button><button class="primary" type="button" [disabled]="!draft.name.trim()" (click)="saveTicketTypeDraft()">Сохранить тип</button></footer>
            </section>
          </div>
        }
      }

      @if (section === 'forms') {
        <section class="panel"><header><h2>Формы по типам заявок</h2><p>Одна форма на тип и общие поля для всех типов; встроенные поля нельзя удалить</p></header><label class="form-select">Тип заявки<select name="formId" [(ngModel)]="formId" (ngModelChange)="loadForm($event)"><option value="">Выберите тип заявки</option><option value="common">Общие поля для всех типов</option>@for (type of formTicketTypes; track type.id) { <option [value]="type.id">{{ type.name }}</option> }</select></label>
          @if (formLoading) { <p class="empty">Загрузка схемы формы…</p> }
          @if (activeForm; as form) { <div class="fields">
            @if (form.fields.length > 1) { <p class="field-list-help">Порядок полей можно изменить перетаскиванием за значок ⠿.</p> }
            <div class="field-list" cdkDropList [cdkDropListData]="form.fields" (cdkDropListDropped)="moveField(form,$event)">
            <article class="field-row" *ngFor="let field of form.fields" cdkDrag cdkDragPreviewClass="field-row-preview">
              <button class="drag-handle" type="button" cdkDragHandle aria-label="Переместить поле" title="Перетащить поле">⠿</button>
              <div class="field-main"><label>Название<input [name]="'field-name-' + field.id" [(ngModel)]="field.name" [disabled]="field.immutable ?? false" /></label><label>Тип поля<select [name]="'field-type-' + field.id" [(ngModel)]="field.type" [disabled]="field.immutable ?? false"><option value="string">Строка</option><option value="textarea">Многострочный текст</option><option value="number">Число</option><option value="date">Дата</option><option value="dictionary">Справочник</option><option value="asset">Выбор актива</option><option value="file">Вложение</option><option value="boolean">Да/нет</option></select></label><label class="check"><input type="checkbox" [name]="'required-' + field.id" [(ngModel)]="field.required" [disabled]="field.immutable ?? false" /> Обязательное</label><label class="check"><input type="checkbox" [name]="'visible-' + field.id" [(ngModel)]="field.visibleToRequester" [disabled]="field.immutable ?? false" /> Видно автору</label></div>
              <div class="field-options"><label>Значение по умолчанию<input [name]="'default-' + field.id" [(ngModel)]="field.defaultValue" /></label><label>Проверка ввода<input [name]="'validation-' + field.id" [(ngModel)]="field.validation" placeholder="Например, регулярное выражение" /></label><label>Подсказка<input [name]="'hint-' + field.id" [(ngModel)]="field.hint" /></label>
                @if (field.type === 'dictionary' && !field.immutable) { <label>Справочник<select [name]="'dictionary-' + field.id" [ngModel]="field.dictionaryCode || ''" (ngModelChange)="setDictionary(field,$event)"><option value="">Выберите справочник</option>@for (dictionary of dictionaries; track dictionary.code) { <option [value]="dictionary.code">{{ dictionary.name }}</option> }</select></label> }
                @if (!field.immutable) { <label>Показывать, если поле<select [name]="'condition-field-' + field.id" [ngModel]="field.conditionFieldId || ''" (ngModelChange)="setConditionField(field,$event)"><option value="">Всегда показывать</option>@for (other of form.fields; track other.id) { @if (other.id !== field.id) { <option [value]="other.id">{{ other.name }}</option> } }</select></label>@if (field.conditionFieldId) { <label>Условие<select [name]="'condition-operator-' + field.id" [(ngModel)]="field.conditionOperator"><option value="equals">Равно</option><option value="notEquals">Не равно</option><option value="greaterThan" [disabled]="!conditionSourceIsNumeric(form,field)">Больше</option></select></label><label>Значение условия<input [name]="'condition-value-' + field.id" [(ngModel)]="field.conditionValue" placeholder="Введите значение" /></label> } }
              </div>
              @if (!field.immutable) { <button class="icon-action field-delete" type="button" [attr.aria-label]="'Удалить поле ' + field.name" title="Удалить поле" (click)="removeField(form,field)">×</button> }
            </article>
            </div>
            <div class="add-field"><label>Новое поле<input name="newFieldName" [(ngModel)]="newFieldName" placeholder="Название поля" /></label><label>Тип<select name="newFieldType" [(ngModel)]="newFieldType"><option value="string">Строка</option><option value="textarea">Многострочный текст</option><option value="number">Число</option><option value="date">Дата</option><option value="dictionary">Справочник</option><option value="asset" [disabled]="form.fields.some(field => field.type === 'asset')">Выбор актива</option><option value="file">Вложение</option><option value="boolean">Да/нет</option></select></label><button class="quiet align-end" type="button" [disabled]="!newFieldName.trim() || (newFieldType === 'asset' && form.fields.some(field => field.type === 'asset'))" (click)="addField(form)">＋ Добавить поле</button></div>
            <button class="primary save-button" type="button" [disabled]="savingFormIds.has(form.ticketTypeId)" (click)="saveForm(form)">{{ savingFormIds.has(form.ticketTypeId) ? 'Сохранение…' : 'Сохранить форму' }}</button>
          </div> }
        </section>
      }

      @if (section === 'escalations') {
        <section class="panel"><header><h2>Правила эскалации по типам</h2><p>Автоматический запуск при нарушении срока решения. Для отдельных типов можно выбрать другого руководителя.</p></header>
          @if (policyLoading) { <p class="empty" role="status">Загрузка правил эскалации…</p> }
          @else if (!policies.length) { <p class="empty">Типы заявок для настройки эскалации не найдены.</p> }
          @else { <div class="policy-list">@for (policy of policies; track policy.ticketTypeId) { <article class="policy-row"><div><h3>{{ policy.ticketTypeName }}</h3></div><label class="check"><input type="checkbox" [name]="'sla-' + policy.ticketTypeId" [(ngModel)]="policy.onSlaBreach" /> Нарушение времени решения</label><label class="check"><input type="checkbox" [name]="'manual-' + policy.ticketTypeId" [(ngModel)]="policy.onManual" /> Разрешить ручную эскалацию</label><label class="check"><input type="checkbox" [name]="'active-' + policy.ticketTypeId" [(ngModel)]="policy.isActive" /> Правило активно</label><label>Руководитель<select [name]="'manager-' + policy.ticketTypeId" [(ngModel)]="policy.managerUserId"><option [ngValue]="null">{{ defaultManagerName ? 'По умолчанию · ' + defaultManagerName : 'Выберите руководителя' }}</option>@for (manager of escalationManagers; track manager.id) { <option [ngValue]="manager.id">{{ manager.fullName }} · {{ manager.roleName }}</option> }</select></label></article> }</div>
          <button class="primary save-button" type="button" [disabled]="savingPolicies" (click)="savePolicies()">{{ savingPolicies ? 'Сохранение…' : 'Сохранить правила' }}</button> }
        </section>
        <section class="panel history-panel"><header><h2>История эскалаций</h2><p>Реальные события по заявкам этого тенанта</p></header>
          @if (historyLoading) { <p class="empty" role="status">Загрузка истории…</p> }
          @else if (!escalationHistory.length) { <p class="empty">Эскалаций пока нет</p> }
          @else { @for (entry of escalationHistory; track entry.id) { <article><strong>{{ entry.ticketNumber }} · {{ entry.ticketTitle }}</strong><small>{{ entry.createdAt | date:'dd.MM.yyyy, HH:mm' }} · {{ entry.initiator }} · {{ entry.previousCriticality || '—' }} → {{ entry.newCriticality || entry.previousCriticality || '—' }}</small><small>{{ entry.reason === 'OnManual' ? 'Ручная эскалация' : 'Нарушение SLA' }} · Уведомлены: {{ entry.recipients.join(', ') || '—' }}</small>@if (entry.state) { <small>{{ escalationLabels[entry.state] }}</small> }@if (entry.acceptedBy) { <small>Принял: {{ entry.acceptedBy }} · {{ entry.acceptedAt | date:'dd.MM.yyyy, HH:mm' }}</small> }</article> } }
        </section>
      }

      @if (section === 'reports') {
        <section class="panel"><header><h2>Отчёты Service Desk</h2><p>Данные загружаются из базы. Период применяется к отчетам по событиям; статусы, нагрузка и этапы активов показывают текущий срез.</p></header><div class="period"><label>С даты<input type="date" name="from" [(ngModel)]="reportFrom" /></label><label>По дату<input type="date" name="to" [(ngModel)]="reportTo" /></label><button class="quiet" type="button" [disabled]="reportLoading" (click)="loadReports()">Обновить</button></div>
          @if (reportError) { <p class="feedback error" role="alert">{{ reportError }}</p> }
          @if (reportLoading && !reports.length) { <p class="empty" role="status">Загрузка отчётов…</p> }
          @else if (!reportLoading && !reports.length) { <p class="empty">Нет данных для отображения</p> }
          @else { <div class="report-list">@for (report of reports; track report.id) { <article><button type="button" class="report-open" (click)="openReport(report)"><span class="report-icon" aria-hidden="true">▤</span><span class="report-copy"><strong>{{ report.title }}</strong><small>{{ report.description }}</small></span><b>{{ report.count ?? report.value }}</b></button><button class="quiet" type="button" [disabled]="downloadingReportId !== null" [attr.aria-label]="'Скачать CSV: ' + report.title" (click)="downloadCsv(report.id)">↓ CSV</button></article> }</div> }
        </section>
        @if (reportDetailOpen) {
          <div class="report-modal-backdrop" (click)="closeReport()">
            <section class="report-modal" role="dialog" aria-modal="true" aria-label="Детализация отчета" (click)="$event.stopPropagation()">
              <header><div><p class="eyebrow">Детализация отчета</p><h2>{{ activeReport?.title }}</h2></div><button class="icon-button" type="button" aria-label="Закрыть" (click)="closeReport()">×</button></header>
              @if (reportDetail) {
                @if (activeReport?.id === 'repairs' && repairOutcomeSlices.length) {
                  <section class="repair-outcomes" aria-label="Распределение результатов ремонта">
                    <div class="repair-pie" role="img" aria-label="Диаграмма результатов ремонта" [style.background]="repairOutcomeGradient"></div>
                    <ul>@for (slice of repairOutcomeSlices; track slice.label) { <li><span [style.background-color]="slice.color"></span>{{ slice.label }} <b>{{ slice.value }}</b></li> }</ul>
                  </section>
                }
                <div class="report-table-wrap"><table><thead><tr>@for (column of reportDetail.columns; track column.key) { <th>{{ column.label }}</th> }</tr></thead><tbody>@for (item of reportDetail.items; track $index) { <tr>@for (column of reportDetail!.columns; track column.key) { <td>{{ item.values[column.key] ?? '—' }}</td> }</tr> } @if (!reportDetail.items.length) { <tr><td [attr.colspan]="reportDetail.columns.length" class="empty">Нет данных за выбранный период</td></tr> }</tbody></table></div>
                <footer><span>Всего: {{ reportDetail.total }}</span><div><button class="quiet" type="button" [disabled]="reportDetail.skip === 0" (click)="changeReportPage(-1)">Назад</button><button class="quiet" type="button" [disabled]="reportDetail.skip + reportDetail.take >= reportDetail.total" (click)="changeReportPage(1)">Далее</button></div></footer>
              } @else if (reportError) { <p class="feedback error" role="alert">{{ reportError }}</p> } @else if (reportDetailLoading) { <p class="empty" role="status">Загрузка данных…</p> } @else { <p class="empty">Нет данных за выбранный период</p> }
            </section>
          </div>
        }
      }

      @if (section === 'users') {
        <section class="panel"><header><h2>Управление пользователями</h2><p>Просмотр, редактирование и управление учётными записями пользователей</p></header>
          @if (quotaError) { <p class="feedback error">{{ quotaError }}</p> }
          @if (userQuota?.usersOverLimit) {
            <aside class="feedback error" role="alert">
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
          @if (usersReadOnly) {
            <p class="field-note">Изменение пользователей ограничено владельцем тенанта.</p>
          } @else {
            <div class="users-toolbar"><button class="primary" type="button" routerLink="/admin/users/new">+ Добавить пользователя</button></div>
          }
          @if (usersLoading) {
            <p class="empty" style="padding:16px;">Загрузка пользователей…</p>
          } @else if (usersList.length) {
            <button
              class="mobile-filters-toggle"
              type="button"
              aria-controls="users-filters"
              [attr.aria-expanded]="usersFiltersExpanded"
              (click)="usersFiltersExpanded = !usersFiltersExpanded">
              Filters
            </button>
            <div id="users-filters" class="users-filters" [class.filters-expanded]="usersFiltersExpanded" aria-label="Фильтры пользователей">
              <label class="users-search">Поиск
                <input type="search" name="usersSearch" [(ngModel)]="usersSearch" placeholder="ФИО, email, username..." />
              </label>
              <label>Департамент
                <select name="usersDepartment" [(ngModel)]="usersDepartmentFilter">
                  <option value="">Все департаменты</option>
                  @for (department of userDepartments; track department) { <option [value]="department">{{ department }}</option> }
                </select>
              </label>
              <label>Роль
                <select name="usersRole" [(ngModel)]="usersRoleFilter">
                  <option value="">Все роли</option>
                  @for (role of availableRoles; track role.id) { <option [value]="role.id">{{ role.name }}</option> }
                </select>
              </label>
              <label>Статус
                <select name="usersStatus" [(ngModel)]="usersStatusFilter">
                  <option value="">Все статусы</option>
                  <option value="active">Активные</option>
                  <option value="inactive">Неактивные</option>
                </select>
              </label>
              @if (hasUserFilters) { <button class="clear-user-filters" type="button" (click)="clearUserFilters()">Сбросить</button> }
              <span class="users-count" aria-live="polite">Показано {{ filteredUsers.length }} из {{ usersList.length }}</span>
            </div>
          }
          @if (!usersLoading && filteredUsers.length) {
            <table class="users-table">
              <thead>
                <tr><th>ФИО</th><th>Email</th><th>Username</th><th>Департамент</th><th>Руководитель</th><th>Статус</th><th>Роли</th><th>2FA</th><th></th></tr>
              </thead>
              <tbody>
                @for (user of filteredUsers; track user.id) {
                  @if (editingUserId === user.id) {
                    <tr class="edit-row mobile-expanded">
                      <td data-label="ФИО"><input name="fullName" [(ngModel)]="editingUser!.fullName" /></td>
                      <td data-label="Email"><input name="email" type="email" [(ngModel)]="editingUser!.email" /></td>
                      <td data-label="Username"><input name="username" [(ngModel)]="editingUser!.username" /></td>
                      <td data-label="Подразделение"><select name="department" [(ngModel)]="editingUser!.department"><option [ngValue]="null">Не указано</option>@for (department of departmentOptions(user.department); track department) { <option [ngValue]="department">{{ department }}</option> }</select></td>
                      <td data-label="Руководитель"><select name="managerId" [(ngModel)]="editingUser!.managerId"><option [ngValue]="null">Не назначен</option>@for (manager of usersList.filter(u => u.id !== user.id && u.isActive); track manager.id) { <option [ngValue]="manager.id">{{ manager.fullName }}</option> }</select></td>
                      <td data-label="Статус"><label class="check"><input type="checkbox" [(ngModel)]="editingUser!.isActive" [disabled]="isSelfTenantOwner(user)" /><span>Активен</span></label></td>
                      <td class="roles-cell" data-label="Роли"><div class="roles-list">@for (role of assignableRoles; track role.id) { <label class="role-check"><input type="radio" [name]="'edit-role-' + user.id" [checked]="(editingUser?.roleIds || []).includes(role.id)" (change)="toggleEditingUserRole(role.id, $event)" [disabled]="role.code === 'admin' && !canCreateAdminRoleForCurrentUser" /><span>{{ role.name }}@if (role.code === 'admin' && !canCreateAdminRoleForCurrentUser) { <small> — Создание админа недоступно. Обратитесь к владельцу тенанта</small> }</span></label> }</div></td>
                      <td data-label="2FA"><span class="mfa-badge" [class.enabled]="user.isTwoFactorEnabled">{{ user.isTwoFactorEnabled ? 'Активна' : 'Не настроена' }}</span></td>
                      <td class="actions" data-label="Действия"><button type="button" aria-label="Сохранить пользователя" (click)="saveUser(user.id)">✓</button><button type="button" aria-label="Отменить редактирование" (click)="cancelEdit()">✕</button></td>
                    </tr>
                  } @else {
                    <tr [class.mobile-expanded]="expandedUserId === user.id">
                      <td data-label="ФИО">
                        <span class="desktop-user-name">{{ user.fullName }}</span>
                        <button
                          class="mobile-user-toggle"
                          type="button"
                          [attr.aria-expanded]="expandedUserId === user.id"
                          [attr.aria-label]="(expandedUserId === user.id ? 'Скрыть данные пользователя ' : 'Показать данные пользователя ') + user.fullName"
                          (click)="toggleUserDetails(user.id)">
                            <span class="mobile-user-name">{{ user.fullName }}</span><span class="mobile-expand-indicator" aria-hidden="true">⌄</span>
                        </button>
                      </td>
                      <td data-label="Email">{{ user.email }}</td>
                      <td data-label="Username">{{ user.username }}</td>
                      <td data-label="Департамент">{{ user.department }}</td>
                      <td data-label="Руководитель">{{ findUserName(user.managerId) || '—' }}</td>
                      <td data-label="Статус"><span class="status" [class.active]="user.isActive" [class.inactive]="!user.isActive">{{ user.isActive ? 'Активен' : 'Неактивен' }}</span></td>
                      <td data-label="Роли"><span class="role-tags">@if (isTenantOwner(user)) { <span class="owner-badge">Владелец</span> }@for (role of getUserRoles(user); track role.id) { @if (role.code !== 'tenant_owner') { <span>{{ role.name }}</span> } }@if (!user.roleIds.length) { — }</span></td>
                      <td data-label="2FA"><span class="mfa-badge" [class.enabled]="user.isTwoFactorEnabled">{{ user.isTwoFactorEnabled ? 'Активна' : 'Не настроена' }}</span></td>
                      <td class="actions" data-label="Действия">
                        <button type="button" [disabled]="!canEditUser(user)" [title]="canEditUser(user) ? 'Редактировать пользователя' : usersReadOnly ? 'Только просмотр' : 'Изменять владельца может только глобальный администратор'" [attr.aria-label]="'Редактировать пользователя ' + user.fullName" (click)="editUser(user)">✎</button>
                        @if (canResetUserPassword(user)) {
                          <button type="button" [title]="'Сбросить пароль для ' + user.fullName" [attr.aria-label]="'Сбросить пароль для ' + user.fullName" (click)="resetUserPassword(user)">🔑</button>
                        }
                        @if (user.isTwoFactorEnabled && canResetUserMfa(user)) {
                          <button type="button" [title]="'Сбросить 2FA для ' + user.fullName" [attr.aria-label]="'Сбросить 2FA для ' + user.fullName" (click)="resetUserMfa(user)">↻</button>
                        }
                      </td>
                    </tr>
                  }
                }
              </tbody>
            </table>
          } @else if (!usersLoading) {
            @if (usersList.length && hasUserFilters) {
              <p class="empty" style="padding:16px;">По заданным условиям пользователи не найдены</p>
            } @else {
            <p class="empty" style="padding:16px;">Пользователей не найдено</p>
            }
          }
        </section>
      }
    </section>
  `,
  styles: [
      `
        :host { display:block; color:#202734; } .page { max-width:1300px; margin:auto; padding:25px 28px 38px; }
      .heading { margin-bottom:16px; } .eyebrow { margin:0 0 4px; color:#8993a1; font-size:10px; } h1 { margin:0; font-size:23px; }
      h2 { margin:0; font-size:13px; } h3 { margin:0; font-size:11px; }
      .admin-nav { display:flex; gap:4px; margin-bottom:17px; overflow-x:auto; border-bottom:1px solid #e2e7ed; }
      .admin-nav a { min-height:36px; display:flex; align-items:center; padding:0 10px; border-bottom:2px solid transparent; color:#687484; font-size:10px; text-decoration:none; white-space:nowrap; }
      .admin-nav a.active { border-color:#3475d1; color:#2864bf; font-weight:650; }
      .panel { margin-bottom:13px; border:1px solid #e2e7ed; border-radius:7px; background:#fff; }
      .panel > header { padding:15px 16px 12px; border-bottom:1px solid #edf0f4; } .panel > header p { margin:5px 0 0; color:#8993a1; font-size:10px; }
      label { display:grid; gap:5px; color:#657181; font-size:9px; } input,select,button { font:inherit; }
      input:not([type=checkbox]),select { min-width:0; min-height:32px; padding:6px 8px; border:1px solid #dfe4ea; border-radius:4px; background:#fff; color:#414c5a; font-size:10px; }
      input:disabled { background:#f5f6f8; color:#818b98; }
      .field-grid { display:grid; grid-template-columns:repeat(3,minmax(0,1fr)); gap:13px; padding:15px 16px; }
      .calendar-settings { grid-column:1/-1; display:grid; gap:8px; padding:12px; border-radius:5px; background:#f7f9fb; }
      .calendar-settings > strong { color:#586475; font-size:9px; }
      .day-list { display:flex; flex-wrap:wrap; gap:10px; }
      .holiday-list { display:flex; flex-wrap:wrap; gap:6px; }
      .holiday-list span { display:flex; align-items:center; gap:5px; padding:4px 7px; border-radius:4px; background:#fff; color:#576273; font-size:9px; }
      .holiday-list button { width:18px; height:18px; border:0; background:transparent; color:#a34a4a; cursor:pointer; }
      .check { display:flex; align-items:center; gap:6px; min-height:30px; color:#5e6978; font-size:9px; }
      .assignment-options { margin:16px 0 0; padding:12px; min-width:0; border:1px solid var(--app-border); border-radius:6px; }
      .assignment-options legend { padding:0 6px; font-size:13px; font-weight:600; }
      .assignment-roles { display:flex; flex-wrap:wrap; gap:8px 18px; }
      .assignment-roles label { display:flex; flex-direction:row; align-items:center; gap:6px; color:inherit; font-size:13px; }
      .assignment-options .inline select { flex:1; min-width:0; }
      .assignment-exclusions { list-style:none; margin:8px 0 0; padding:0; }
      .assignment-exclusions li { display:flex; align-items:center; justify-content:space-between; gap:8px; padding:5px 0; overflow-wrap:anywhere; }
      .list-editor,.status-list,.type-list,.policy-list,.fields,.report-list { padding:4px 16px 12px; }
      .list-editor { display:grid; grid-template-columns:repeat(3,minmax(0,1fr)); gap:11px; padding-top:13px; }
      .inline { display:flex; gap:7px; align-items:center; } .inline input { flex:1; } .align-end { align-self:end; }
      .icon-action { width:28px; height:28px; border:0; border-radius:4px; background:#fff2f1; color:#a94343; cursor:pointer; }
      .icon-action:disabled { opacity:.4; cursor:not-allowed; }
      .add-row { margin:0 16px 15px; } .quiet { min-height:32px; padding:0 10px; border:1px solid #dfe4ea; border-radius:4px; background:#f8f9fb; color:#536173; font-size:9px; cursor:pointer; white-space:nowrap; }
      .quiet:disabled { opacity:.5; cursor:not-allowed; } .status-row { display:grid; grid-template-columns:minmax(140px,1fr) 1fr 28px; align-items:center; gap:12px; padding:8px 0; border-bottom:1px solid #f0f2f5; }
      .transition-matrix { overflow-x:auto; padding:4px 16px 16px; } .transition-matrix h3 { margin:0 0 9px; color:#576273; font-size:10px; }
      .transition-row { display:grid; grid-template-columns:150px minmax(max-content,1fr); gap:12px; align-items:start; padding:8px 0; border-top:1px solid #f0f2f5; }
      .transition-row > strong { padding-top:6px; color:#475363; font-size:9px; } .transition-row > div { display:flex; gap:10px; }
      .transition-row .check { min-height:25px; white-space:nowrap; }
      .type-row { padding:14px 0; border-bottom:1px solid #e9edf1; } .type-top { display:grid; grid-template-columns:1.5fr auto auto auto; align-items:end; gap:14px; }
      .type-top input { width:100%; } .builtin { color:#7d8794; font-size:9px; }
      .sla-grid { display:grid; grid-template-columns:repeat(3,minmax(0,1fr)); gap:8px; margin-top:12px; }
      .sla-level { display:grid; grid-template-columns:1fr 1fr; gap:6px; padding:9px; border-radius:5px; background:#f7f9fb; } .sla-level strong { grid-column:1/-1; color:#546173; font-size:10px; }
      .remove-type { margin-top:8px; padding:4px 0; border:0; background:none; color:#ad4a4a; font-size:9px; cursor:pointer; }
      .save-button { min-height:36px; margin:0; padding:0 13px; border:0; border-radius:5px; background:#2563eb; color:#fff; font-size:10px; font-weight:650; cursor:pointer; }
      .feedback { padding:9px 12px; border-radius:4px; font-size:10px; } .error { color:#a93232; background:#fff0ef; } .success { color:#176f52; background:#edf8f2; }
      .form-select { max-width:380px; margin:14px 16px; } .fields { padding-top:0; } .field-row { position:relative; padding:14px 0; border-bottom:1px solid #edf0f4; }
      .field-main { display:grid; grid-template-columns:1.5fr 1fr auto auto; align-items:end; gap:10px; }
      .field-options { display:grid; grid-template-columns:repeat(2,minmax(0,1fr)); gap:9px; margin-top:10px; }
      .field-row > .icon-action { width:auto; padding:0 8px; margin-top:8px; }
      .add-field { display:grid; grid-template-columns:1.5fr 1fr auto; gap:10px; align-items:end; margin:14px 0; padding:12px; background:#f7f9fb; }
      .policy-row { display:grid; grid-template-columns:1.2fr 1.3fr 1fr 1fr 1.2fr; align-items:center; gap:11px; padding:12px 0; border-bottom:1px solid #edf0f4; }
      .policy-row small { display:block; margin-top:4px; color:#8993a1; font-size:9px; } .policy-row select { width:100%; }
      .history-panel > article { display:grid; gap:5px; padding:10px 16px; border-bottom:1px solid #eef1f4; } .history-panel article strong { font-size:10px; } .history-panel article small { color:#8792a0; font-size:9px; }
      .period { display:flex; align-items:end; gap:9px; padding:13px 16px; } .period label { min-width:140px; }
      .report-list article { display:flex; align-items:center; gap:12px; padding:12px 0; border-bottom:1px solid #eef1f4; }
      .report-open { display:flex; align-items:center; gap:12px; flex:1; min-width:0; padding:0; border:0; background:transparent; color:inherit; text-align:left; cursor:pointer; }
      .report-icon { width:30px; height:30px; display:grid; place-items:center; border-radius:5px; background:#edf4ff; color:#3270cb; }
      .report-copy { display:grid; gap:4px; min-width:0; flex:1; } .report-copy strong { font-size:10px; } .report-copy small { color:#84909d; font-size:9px; } .report-open b { color:#4a5665; font-size:10px; white-space:nowrap; }
      .empty { padding:10px 16px; color:#8993a1; font-size:10px; }
      .users-toolbar { padding:12px 16px; border-bottom:1px solid #edf0f4; } .users-toolbar button { min-height:32px; }
      .mobile-filters-toggle { display:none; }
      .users-filters { display:grid; grid-template-columns:minmax(200px,2fr) repeat(3,minmax(140px,1fr)) auto; align-items:end; gap:10px; padding:12px 16px; border-bottom:1px solid #edf0f4; }
      .users-filters label { min-width:0; }
      .users-filters input, .users-filters select { width:100%; min-height:36px; }
      .users-search { grid-column:span 1; }
      .clear-user-filters { min-height:36px; padding:0 10px; border:1px solid #dfe4ea; border-radius:4px; background:#fff; color:#536173; cursor:pointer; }
      .users-count { grid-column:1/-1; color:#8993a1; font-size:9px; }
      .users-table { width:100%; border-collapse:collapse; font-size:9px; }
      .users-table thead { background:#f7f9fb; }
      .users-table th { padding:10px 8px; text-align:left; color:#546173; font-weight:600; border-bottom:1px solid #dfe4ea; }
      .users-table td { padding:10px 8px; border-bottom:1px solid #eef1f4; color:#414c5a; }
      .users-table .edit-row input, .users-table .edit-row select { width:100%; min-height:28px; padding:4px 6px; border:1px solid #dfe4ea; border-radius:3px; }
      .users-table .edit-row td { padding:8px 4px; }
      .users-table .status { display:inline-block; padding:3px 6px; border-radius:3px; font-size:8px; font-weight:600; }
      .users-table .status.active { background:#e6f7f0; color:#176f52; }
      .users-table .status.inactive { background:#ffe9e9; color:#a93232; }
      .users-table .roles-cell { max-width:180px; }
      .roles-list { display:grid; gap:4px; }
      .role-check { display:flex; align-items:center; gap:4px; min-height:24px; }
      .role-check input { margin:0; }
      .role-check span { font-size:8px; color:#546173; }
      .users-table .actions { text-align:center; }
      .users-table button { width:24px; height:24px; margin:0 2px; padding:0; border:0; border-radius:3px; background:#f0f2f5; color:#546173; cursor:pointer; font-size:9px; }
      .users-table button:hover { background:#e2e7ed; }
      .mobile-user-toggle { display:none; }
      @media(max-width:950px) { .policy-row { grid-template-columns:repeat(2,minmax(0,1fr)); } .type-top { grid-template-columns:1fr 1fr; } .sla-grid { grid-template-columns:1fr; } .users-table { font-size:8px; } .users-table th, .users-table td { padding:6px 4px; } }
      @media(max-width:640px) { .page { padding:18px 14px 28px; } }
    `],
})
export class AdminWorkspaceComponent implements OnInit {
    readonly escalationLabels = escalationLabels;
    private readonly workspace = inject(WorkspaceService);
    private readonly tenantSettingsApi = inject(HttpWorkspaceApiService);
    private readonly admin = inject(AdminService);
    private readonly auth = inject(AuthService);
    private readonly passwordRequirements = inject(PasswordRequirementsService);
    private readonly quotaService = inject(TenantUserQuotaService);
    private readonly route = inject(ActivatedRoute);
    private readonly router = inject(Router);
    private readonly changeDetector = inject(ChangeDetectorRef);
    private readonly dictionaryApi = inject(DictionaryApiService);

    section: AdminSection = 'settings';
    settings: AdminSettings | null = null;
    readonly page: SettingsPage = this.route.snapshot.data['page'] ?? 'general';
    readonly pages = settingsPages;
    settingsSearch = '';

    get filteredSettingsGroups() {
        const query = this.settingsSearch.trim().toLowerCase();
        return settingsGroups.map(group => ({
            ...group,
            pages: group.pages.filter(key => [group.name, ...settingsPages[key]].join(' ').toLowerCase().includes(query)),
        })).filter(group => group.pages.length);
    }

    get ready(): boolean { return !!this.savedSettingsSnapshot; }
    settingsSaving = false;
    private savedSettingsSnapshot = '';
    private settingsLoaded = false;
    private ticketTypesLoaded = false;
    private serviceDeskHeadLoaded = false;
    passwordPolicyError = '';
    manualAssignerUserId: number | null = null;
    assignerOptions: { id: number; fullName: string }[] = [];
    readonly autoAssignmentRoleOptions: { code: AutoAssignmentRole; label: string }[] = [
        { code: 'agent', label: 'Инженеры' },
        { code: 'manager', label: 'Руководители' },
        { code: 'admin', label: 'Администраторы' },
    ];
    private autoAssignmentUsers: UserRecord[] = [];
    private autoAssignmentRoleIds = new Set<number>();
    excludedUserDraft: number | null = null;
    defaultManagerName: string | null = null;
    serviceDeskHeadUserId: number | null = null;
    serviceDeskHeadOptions: UserRecord[] = [];
    ticketTypes: TicketType[] = [];
    forms: TicketFormDefinition[] = [];
    formTicketTypes: TicketFormType[] = [];
    dictionaries: DictionaryDto[] = [];
    departmentValues: DictionaryValueDto[] = [];
    formId = '';
    formLoading = false;
    private readonly formDrafts = new Map<string, TicketFormDefinition>();
    private readonly savedFormDrafts = new Map<string, TicketFormDefinition>();
    private formRequestVersion = 0;
    archivedTicketTypes: TicketType[] = [];
    ticketTypeEditorOpen = false;
    ticketTypeDraft: TicketType | null = null;
    editingTicketTypeId: string | null = null;
    ticketTypeChangesDirty = false;
    private savedTicketTypes: TicketType[] = [];
    private savedArchivedTicketTypes: TicketType[] = [];
    private localIdSequence = 0;
    policies: EscalationPolicy[] = [];
    escalationManagers: EscalationManagerOption[] = [];
    escalationHistory: EscalationHistoryRecord[] = [];
    policyLoading = false;
    historyLoading = false;
    savingPolicies = false;
    reports: ReportSummary[] = [];
    reportDetail: ReportDetail | null = null;
    activeReport: ReportSummary | null = null;
    reportDetailOpen = false;
    reportLoading = false;
    reportDetailLoading = false;
    reportError = '';
    downloadingReportId: string | null = null;
    reportDetailSkip = 0;
    reportDetailTake = 30;
    private reportsRequestId = 0;
    private reportDetailRequestId = 0;
    usersList: UserSummary[] = [];
    usersLoading = false;
    userQuota: TenantUserQuota | null = null;
    quotaError = '';
    usersSearch = '';
    usersDepartmentFilter = '';
    usersRoleFilter = '';
    usersStatusFilter = '';
    usersFiltersExpanded = false;
    expandedUserId: number | null = null;
    availableRoles: RoleSummary[] = [];
    editingUserId: number | null = null;
    editingUser: Partial<UpdateAdminUserRequest> | null = null;
    savingTenantPolicy = false;
    tenantPolicyLoading = false;
    tenantPolicyLoaded = false;
    tenantPolicyError = '';
    allowAdminsCreateAdmins = false;
    twoFactorMode: 'all' | 'admins' | 'optional' = 'all';
    twoFactorGraceDays = 0;
    error = '';
    notice = '';
    readonly savingFormIds = new Set<string>();
    newCriticality = '';
    newStatus = '';
    newFieldName = '';
    newFieldType: FormFieldDefinition['type'] = 'string';
    reportFrom = '';
    reportTo = '';
    newHoliday = '';
    calendarMonth = new Date().toISOString().slice(0, 7);
    get monthDays(): string[] {
        if (!this.calendarMonth) return [];
        const [year, month] = this.calendarMonth.split('-').map(Number);
        const offset = (new Date(year, month - 1, 1).getDay() + 6) % 7;
        return [...Array(offset).fill(''), ...Array.from({ length: new Date(year, month, 0).getDate() },
            (_, i) => this.calendarMonth + '-' + String(i + 1).padStart(2, '0'))];
    }

    exceptionLabel(date: string): string {
        const item = this.settings?.calendar?.exceptions.find(value => value.date === date);
        return item ? (item.periods.length ? 'Рабочий' : 'Выходной') : '';
    }

    readonly timeZones = Intl.supportedValuesOf('timeZone');

    addException(): void {
        const dates = this.settings?.calendar?.exceptions;
        if (!dates || !this.newHoliday) return;
        if (dates.some(item => item.date === this.newHoliday)) {
            this.error = 'Эта дата уже добавлена.';
            return;
        }
        dates.push({ date: this.newHoliday, periods: [] });
        dates.sort((a,b) => a.date.localeCompare(b.date));
        this.newHoliday = this.error = '';
    }

    readonly weekDays = ['Пн', 'Вт', 'Ср', 'Чт', 'Пт', 'Сб', 'Вс'];

    get assignableRoles(): RoleSummary[] { return this.availableRoles.filter(role => ['admin', 'manager', 'agent', 'portal_user'].includes(role.code)); }
    get canManageAdminCreationSetting(): boolean { return this.settings?.canManageAdminCreation ?? this.auth.isTenantOwner(); }
    get slaReadOnly(): boolean {
        return ['ticket-types','criticality','statuses','schedule','portal-sla'].includes(this.page)
            && !this.auth.isTenantOwner() && !!this.settings?.disabledDeskPermissions?.includes('sla.admin');
    }

    get saveDisabled(): boolean {
        return this.slaReadOnly || !!this.workflowError || !this.hasUnsavedSettings || this.settingsSaving || this.savingTenantPolicy
            || (['admin-rights', 'security', 'reports'].includes(this.page) && !this.canManageAdminCreationSetting)
            || (this.page === 'head' && this.serviceDeskHeadUserId == null)
            || (this.page === 'general' && !this.settings?.autoAssignmentRoles?.length);
    }

    get exclusionOptions(): UserRecord[] {
        const excluded = new Set(this.settings?.autoAssignmentExcludedUserIds);
        return this.autoAssignmentUsers.filter(user =>
            user.isActive && !excluded.has(user.id) && user.roleIds.some(roleId => this.autoAssignmentRoleIds.has(roleId)));
    }

    exclusionName(userId: number): string {
        const user = this.autoAssignmentUsers.find(item => item.id === userId);
        return user ? `${user.fullName} (${user.username})` : `Пользователь №${userId}`;
    }

    setAutoAssignmentRole(role: AutoAssignmentRole, checked: boolean): void {
        if (!this.settings) return;
        const roles = new Set(this.settings.autoAssignmentRoles);
        if (checked) roles.add(role);
        else roles.delete(role);
        this.settings.autoAssignmentRoles = [...roles].sort();
    }

    addAutoAssignmentExclusion(): void {
        const userId = this.excludedUserDraft;
        if (!this.settings || userId == null || !this.exclusionOptions.some(user => user.id === userId)) return;
        this.settings.autoAssignmentExcludedUserIds = [...(this.settings.autoAssignmentExcludedUserIds ?? []), userId]
            .sort((left, right) => left - right);
        this.excludedUserDraft = null;
    }

    removeAutoAssignmentExclusion(userId: number): void {
        if (this.settings) {
            this.settings.autoAssignmentExcludedUserIds =
                this.settings.autoAssignmentExcludedUserIds?.filter(id => id !== userId);
        }
    }

    get hasUnsavedSettings(): boolean {
        if (!this.settings || !this.savedSettingsSnapshot) return false;
        return this.settingsSnapshot() !== this.savedSettingsSnapshot;
    }
    get canCreateAdminRoleForCurrentUser(): boolean {
        if (this.auth.isTenantOwner() || this.auth.isTenantAdmin()) return true;
        return this.auth.isAdmin() && this.allowAdminsCreateAdmins;
    }
    get pageTitle(): string { return { settings: 'Настройки', forms: 'Конструктор форм', escalations: 'Процесс эскалации', reports: 'Отчёты', users: 'Управление пользователями' }[this.section]; }
    get repairOutcomeSlices(): { label: string; value: number; color: string; percentage: number }[] {
        const colors: Record<string, string> = {
            'В эксплуатацию': '#22a06b',
            'На склад': '#3978d4',
            'Списать': '#d95757',
            'Не указан': '#8792a0',
        };
        const aggregates = Object.entries(this.reportDetail?.aggregates ?? {}).filter(([, value]) => value > 0);
        const total = aggregates.reduce((sum, [, value]) => sum + value, 0);
        return aggregates.map(([label, value], index) => ({
            label,
            value,
            color: colors[label] ?? ['#22a06b', '#3978d4', '#d95757', '#8792a0'][index % 4],
            percentage: value * 100 / total,
        }));
    }
    get repairOutcomeGradient(): string {
        let current = 0;
        const stops = this.repairOutcomeSlices.map(slice => {
            const start = current;
            current += slice.percentage;
            return `${slice.color} ${start}% ${current}%`;
        });
        return stops.length ? `conic-gradient(${stops.join(', ')})` : '#e5e9ef';
    }
    get activeForm(): TicketFormDefinition | undefined { return this.forms.find(form => form.ticketTypeId === this.formId); }
    get userDepartments(): string[] {
        return [...new Set(this.usersList.map(user => user.department?.trim()).filter((department): department is string => !!department))]
            .sort((a, b) => a.localeCompare(b, 'ru'));
    }
    departmentOptions(currentDepartment: string | null | undefined): string[] {
        const options = this.departmentValues
            .filter(value => !value.isArchived)
            .map(value => value.name);
        if (currentDepartment && !options.includes(currentDepartment))
            options.unshift(currentDepartment);
        return [...new Set(options)];
    }
    get filteredUsers(): UserSummary[] {
        const search = this.usersSearch.trim().toLocaleLowerCase();
        const roleId = this.usersRoleFilter ? Number(this.usersRoleFilter) : null;

        return this.usersList.filter(user => {
            const manager = this.findUserName(user.managerId) ?? '';
            const roleNames = user.roleIds
                .map(id => this.availableRoles.find(role => role.id === id))
                .filter((role): role is RoleSummary => role !== undefined)
                .flatMap(role => [role.name, role.code]);
            const searchFields = [user.fullName, user.email, user.username, user.department ?? '', manager, ...roleNames];

            return (!search || searchFields.some(value => value.toLocaleLowerCase().includes(search)))
                && (!this.usersDepartmentFilter || user.department === this.usersDepartmentFilter)
                && (roleId === null || user.roleIds.includes(roleId))
                && (!this.usersStatusFilter
                    || (this.usersStatusFilter === 'active' ? user.isActive : !user.isActive));
        });
    }
    get hasUserFilters(): boolean {
        return !!(this.usersSearch.trim() || this.usersDepartmentFilter || this.usersRoleFilter || this.usersStatusFilter);
    }
    get quotaDaysRemaining(): number {
        if (!this.userQuota?.graceEndsAt) return 0;
        return Math.max(0, Math.ceil((Date.parse(this.userQuota.graceEndsAt) - Date.now()) / 86_400_000));
    }
    get usersScheduledForDeactivation(): number {
        if (!this.userQuota) return 0;
        return Math.min(this.userQuota.usersOverLimit, this.userQuota.usersEligibleForDeactivation);
    }
    get showAdminNavigation(): boolean {
        return this.section !== 'reports' || this.auth.isAdmin();
    }

    get canViewReports(): boolean {
        return this.auth.isTenantOwner() || !!this.settings?.reportAccessRoles?.includes(this.auth.getRole());
    }

    auditLoading = false;
    auditSearch = '';
    auditEntries: (AuditLogEntry & { changes: { label: string; before: string; after: string }[] })[] = [];

    get filteredAudit() {
        const query = this.auditSearch.trim().toLowerCase();
        return this.auditEntries.filter(item =>
            [item.action, item.userFullName, ...item.changes.flatMap(c => [c.label, c.before, c.after])]
                .join(' ').toLowerCase().includes(query));
    }

    loadAudit(): void {
        this.auditLoading = true;
        this.error = '';
        this.admin.getAuditLog().pipe(finalize(() => {
            this.auditLoading = false;
            this.changeDetector.markForCheck();
        })).subscribe({
            next: rows => this.auditEntries = rows.map(row => ({ ...row, changes: this.auditChanges(row) })),
            error: err => this.error = this.apiError(err, 'Не удалось загрузить журнал настроек.'),
        });
    }

    private auditChanges(entry: AuditLogEntry) {
        const labels: Record<string, string> = {
            Id: 'Код', Name: 'Название', ReportAccessRoles: 'Доступ к отчётам', DisabledDeskPermissions: 'Ограничения прав',
            MinLength: 'Длина пароля', ExpirationDays: 'Срок действия', MaxFailedAttempts: 'Лимит попыток',
            LockoutMinutes: 'Блокировка, мин', RequireUppercase: 'Заглавные буквы', RequireSpecial: 'Спецсимволы',
            SlaMode: 'Режим SLA', SlaEnabled: 'SLA', IsSlaEnabled: 'SLA', IsArchived: 'В архиве',
            IsPortalAvailable: 'На портале', IsSlaPausing: 'Пауза SLA', TimeZoneId: 'Часовой пояс',
            StartTime: 'Начало', EndTime: 'Окончание', ExceptionDate: 'Дата исключения', IsWorkDay: 'Рабочий день',
            ReactionTimeMinutes: 'Реакция, мин', ResolutionTimeMinutes: 'Решение, мин', IsDisabled: 'Отключено',
            TwoFactorMode: 'Режим 2FA', TwoFactorGraceDays: 'Отсрочка 2FA', AllowAdminsCreateAdmins: 'Создание администраторов',
            TicketTypeId: 'Код типа заявки', CriticalityLevelId: 'Код критичности', UserId: 'Код пользователя',
        };
        const before = JSON.parse(entry.oldValues ?? '{}');
        const after = JSON.parse(entry.newValues ?? '{}');
        const format = (v: unknown): string => {
            if (v == null) return '—';
            if (typeof v === 'boolean') return v ? 'Да' : 'Нет';
            if (Array.isArray(v)) return v.map(format).join(', ') || '—';
            return String(v);
        };
        return [...new Set([...Object.keys(before), ...Object.keys(after)])].map(key => ({
            label: labels[key] ?? key, before: format(before[key]), after: format(after[key]),
        }));
    }

    ngOnInit(): void {
        this.section = this.route.snapshot.data['section'] as AdminSection;
        if (this.section === 'reports') {
            const today = new Date();
            const weekAgo = new Date(today);
            weekAgo.setDate(today.getDate() - 6);
            this.reportFrom = this.toDateInput(weekAgo);
            this.reportTo = this.toDateInput(today);
        }
        if (this.section === 'users') {
            const createdUser = this.router.getCurrentNavigation()?.extras.state?.['userCreated'];
            if (typeof createdUser === 'string') {
                this.notice = `Пользователь ${createdUser} успешно создан.`;
            }
        }
        if (this.page === 'audit') this.loadAudit();
        this.workspace.getAdminSettings().subscribe({
            next: settings => {
                this.settings = this.normalizeSettings(settings);
                if (!this.tenantPolicyLoaded) this.allowAdminsCreateAdmins = settings.allowAdminsCreateAdmins ?? this.allowAdminsCreateAdmins;
                this.manualAssignerUserId = settings.manualAssignerUserId ?? this.manualAssignerUserId;
                if (this.page === 'ticket-types' && settings.ticketTypes) {
                    this.loadTypeLists(settings);
                }
                this.settingsLoaded = true;
                this.remapTicketTypeSla();
                this.refreshDirtyBaselineIfLoaded();
                this.changeDetector.markForCheck();
            },
            error: err => this.error = err.message,
        });
        if (this.section === 'settings' && this.page === 'head') {
            this.workspace.getServiceDeskHead().subscribe({
                next: head => {
                    this.serviceDeskHeadUserId = head.userId;
                    this.serviceDeskHeadLoaded = true;
                    this.refreshDirtyBaselineIfLoaded();
                    this.changeDetector.markForCheck();
                },
                error: err => {
                    this.error = err?.error?.detail ?? err.message;
                    this.serviceDeskHeadLoaded = true;
                    this.refreshDirtyBaselineIfLoaded();
                    this.changeDetector.markForCheck();
                },
            });
        }
        if (this.section === 'settings' && ['general', 'head'].includes(this.page)) {
            this.workspace.getSystemRoles().subscribe({
                next: roles => {
                    const managerRoleId = roles.find(role => role.code === 'manager')?.id;
                    const assignmentRoleIds = new Set(roles
                        .filter(role => ['admin', 'tenant_owner', 'manager'].includes(role.code))
                        .map(role => role.id));
                    this.autoAssignmentRoleIds = new Set(roles
                        .filter(role => this.autoAssignmentRoleOptions.some(option => option.code === role.code))
                        .map(role => role.id));
                    this.workspace.getUsers(this.page === 'general').subscribe({
                        next: users => {
                            this.autoAssignmentUsers = [...users]
                                .sort((left, right) => left.fullName.localeCompare(right.fullName, 'ru'));
                            this.assignerOptions = users
                                .filter(user => user.isActive && user.roleIds.some(roleId => assignmentRoleIds.has(roleId)))
                                .map(user => ({ id: user.id, fullName: user.fullName }));
                            this.serviceDeskHeadOptions = managerRoleId == null
                                ? []
                                : users.filter(user => user.isActive && user.roleIds.includes(managerRoleId));
                            this.changeDetector.markForCheck();
                        },
                        error: err => {
                            this.error = err.message;
                            this.assignerOptions = [];
                            this.serviceDeskHeadOptions = [];
                            this.changeDetector.markForCheck();
                        },
                    });
                },
                error: err => {
                    this.error = err.message;
                    this.assignerOptions = [];
                    this.serviceDeskHeadOptions = [];
                    this.changeDetector.markForCheck();
                },
            });
        }
        if ((this.section === 'settings' && ['admin-rights', 'security'].includes(this.page)) || this.section === 'users') {
            this.tenantPolicyLoading = true;
            this.tenantPolicyError = '';
            this.tenantSettingsApi.getTenantAdminCreationPolicy().subscribe({
                next: policy => {
                    this.allowAdminsCreateAdmins = policy.allowAdminsCreateAdmins;
                    this.twoFactorMode = policy.twoFactorMode ?? 'all';
                    this.twoFactorGraceDays = policy.twoFactorGraceDays ?? 0;
                    this.tenantPolicyLoaded = true;
                    this.tenantPolicyLoading = false;
                    this.refreshDirtyBaselineIfLoaded();
                    this.changeDetector.markForCheck();
                },
                error: err => {
                    this.tenantPolicyError = err.message || 'Не удалось загрузить настройки тенанта.';
                    this.tenantPolicyLoading = false;
                    this.changeDetector.markForCheck();
                },
            });
        }
        if (this.section === 'settings' && this.page === 'ticket-types' && !this.workspace.supportsTicketTypeConfiguration) {
                this.tenantSettingsApi.getFormTicketTypes().subscribe({
                    next: types => {
                        this.ticketTypes = types.map(type => ({
                            id: type.id,
                            name: type.name,
                            portalAvailable: type.isPortalAvailable ?? true,
                            repair: type.code === 'repair',
                            builtIn: type.isBuiltIn ?? type.code === 'repair',
                            slaEnabled: true,
                            reactionSla: '1 ч',
                            resolutionSla: '8 ч',
                        }));
                        this.savedTicketTypes = this.cloneTicketTypes(this.ticketTypes);
                        this.savedArchivedTicketTypes = [];
                        this.ticketTypesLoaded = true;
                        this.remapTicketTypeSla();
                        this.refreshDirtyBaselineIfLoaded();
                        this.changeDetector.markForCheck();
                    },
                    error: err => {
                        this.error = err.message;
                        this.changeDetector.markForCheck();
                    },
                });
        }
        if (this.section === 'forms') {
            this.dictionaryApi.getAll().subscribe({
                next: dictionaries => { this.dictionaries = dictionaries; this.changeDetector.markForCheck(); },
                error: err => { this.error = err.message; this.changeDetector.markForCheck(); },
            });
            this.tenantSettingsApi.getFormTicketTypes().subscribe({
                next: types => {
                    this.formTicketTypes = types;
                    this.formId = types[0]?.id ?? '';
                    if (this.formId) this.loadForm(this.formId);
                    this.changeDetector.markForCheck();
                },
                error: err => {
                    this.error = err.message;
                    this.changeDetector.markForCheck();
                },
            });
        }
        if (this.section === 'escalations') {
            this.workspace.getServiceDeskHead().subscribe({
                next: head => { this.defaultManagerName = head.fullName; this.changeDetector.markForCheck(); },
                error: err => this.error = this.apiError(err, 'Не удалось загрузить руководителя по умолчанию.'),
            });
            this.policyLoading = true;
            this.historyLoading = true;
            this.error = '';
            this.workspace.getEscalationPolicies().subscribe({
                next: policies => { this.policies = policies; this.policyLoading = false; this.changeDetector.markForCheck(); },
                error: err => { this.error = this.apiError(err, 'Не удалось загрузить правила эскалации.'); this.policyLoading = false; this.changeDetector.markForCheck(); },
            });
            this.workspace.getEscalationManagerOptions().subscribe({
                next: managers => { this.escalationManagers = managers; this.changeDetector.markForCheck(); },
                error: err => { this.error = this.apiError(err, 'Не удалось загрузить руководителей для правил эскалации.'); this.changeDetector.markForCheck(); },
            });
            this.workspace.getEscalationHistory().subscribe({
                next: history => { this.escalationHistory = history; this.historyLoading = false; this.changeDetector.markForCheck(); },
                error: err => { this.error = this.apiError(err, 'Не удалось загрузить историю эскалаций.'); this.historyLoading = false; this.changeDetector.markForCheck(); },
            });
        }
        if (this.section === 'reports') this.loadReports();
        if (this.section === 'users') {
            this.usersLoading = true;
            this.error = '';
            this.loadUserQuota();
            this.dictionaryApi.getValues('departments').subscribe({
                next: values => {
                    this.departmentValues = values.filter(value => !value.isArchived);
                    this.changeDetector.markForCheck();
                },
                error: err => {
                    this.error = err.message || 'Не удалось загрузить подразделения.';
                    this.changeDetector.markForCheck();
                },
            });
            this.admin.getUsers().pipe(finalize(() => {
                this.usersLoading = false;
                this.changeDetector.markForCheck();
            })).subscribe({
                next: users => {
                    this.usersList = users;
                    this.changeDetector.markForCheck();
                },
                error: err => {
                    this.error = err.message;
                    this.changeDetector.markForCheck();
                },
            });
            this.admin.getRoles().subscribe({ next: roles => this.availableRoles = roles, error: err => this.error = err.message });
        }
    }

    discardSettings(): void {
        if (!this.ready || this.settingsSaving || this.savingTenantPolicy) return;
        const snapshot = JSON.parse(this.savedSettingsSnapshot) as SettingsSnapshot;
        Object.assign(this, snapshot);
        this.sourceIndex = 0;
        this.ticketTypeChangesDirty = false;
        this.newCriticality = this.newStatus = this.newHoliday = '';
        this.excludedUserDraft = null;
        this.error = this.notice = this.passwordPolicyError = '';
        this.closeTicketTypeEditor();
    }

    saveSettings(): void {
        const current = this.settings;
        if (this.page === 'audit' || !current || this.saveDisabled || !this.validateSettings()) return;
        if (this.page === 'admin-rights') return this.saveTenantAdminCreationPolicy();
        if (this.page === 'security') return this.saveTenantSecurityPolicy();

        this.settingsSaving = true;
        this.error = this.notice = '';
        const request = this.page === 'head'
            ? this.workspace.saveServiceDeskHead(this.serviceDeskHeadUserId!).pipe(map(() => current))
            : this.workspace.saveAdminSettings(
                { ...current, manualAssignerUserId: this.manualAssignerUserId },
                this.page === 'ticket-types' ? this.ticketTypes : undefined,
                this.page,
            );
        request.pipe(
            finalize(() => {
                this.settingsSaving = false;
                this.changeDetector.markForCheck();
            }),
        ).subscribe({
            next: settings => {
                this.settings = this.normalizeSettings(settings);
                this.manualAssignerUserId = settings.manualAssignerUserId ?? null;
                if (this.page === 'ticket-types' && settings.ticketTypes) this.loadTypeLists(settings);
                this.markSettingsClean();
                this.notice = 'Настройки сохранены.';
            },
            error: err => this.error = this.apiError(err, 'Не удалось сохранить настройки Service Desk.'),
        });
    }

    private validateSettings(): boolean {
        if (!this.settings) return false;
        this.passwordPolicyError = '';
        if (this.page === 'ticket-types' && this.ticketTypes.some(type =>
            this.settings!.criticalities.some(level => this.slaError(type, level)))) {
            this.error = 'Исправьте выделенные сроки SLA.';
            return false;
        }
        const policy = this.settings.passwordPolicy;
        if (this.page === 'passwords' && policy) {
            if (!Number.isFinite(policy.minLength) || policy.minLength < 8) {
                this.passwordPolicyError = 'Минимальная длина пароля не может быть меньше 8.';
                return false;
            }
            if (!Number.isInteger(policy.maxFailedAttempts) || policy.maxFailedAttempts < 0 || policy.maxFailedAttempts > 100) {
                this.passwordPolicyError = 'Лимит неудачных попыток должен быть от 0 до 100.';
                return false;
            }
            if (!Number.isFinite(policy.lockoutMinutes) || policy.lockoutMinutes < 1) {
                this.passwordPolicyError = 'Время блокировки должно быть положительным.';
                return false;
            }
            if (!Number.isFinite(policy.expiryDays) || policy.expiryDays < 0) {
                this.passwordPolicyError = 'Срок действия пароля не может быть отрицательным.';
                return false;
            }
        }

        const max = this.settings.maxCriticalityLevels ?? 5;
        if (this.page === 'criticality' && this.settings.criticalities.length > max) {
            this.error = `Максимальное количество уровней критичности — ${max}.`;
            return false;
        }
        return true;
    }

    private apiError(error: unknown, fallback: string): string {
        const value = error as { error?: { detail?: string; message?: string }; message?: string } | null;
        return value?.error?.detail ?? value?.error?.message ?? value?.message ?? fallback;
    }

    saveTenantAdminCreationPolicy(onSuccess?: () => void): void {
        if (!this.tenantPolicyLoaded || !this.canManageAdminCreationSetting || this.savingTenantPolicy) return;
        this.savingTenantPolicy = true;
        this.tenantPolicyError = '';
        this.tenantSettingsApi.saveTenantAdminCreationPolicy(this.allowAdminsCreateAdmins).subscribe({
            next: policy => {
                this.allowAdminsCreateAdmins = policy.allowAdminsCreateAdmins;
                if (this.settings) this.settings.allowAdminsCreateAdmins = policy.allowAdminsCreateAdmins;
                this.notice = 'Настройка прав администраторов сохранена.';
                this.savingTenantPolicy = false;
                this.markSettingsClean();
                this.changeDetector.markForCheck();
                onSuccess?.();
            },
            error: err => {
                this.tenantPolicyError = err.message || 'Не удалось сохранить настройку прав администраторов.';
                this.savingTenantPolicy = false;
                this.changeDetector.markForCheck();
            },
        });
    }

    onTenantPolicyToggle(event: Event): void {
        this.allowAdminsCreateAdmins = (event.target as HTMLInputElement).checked;
    }

    saveTenantSecurityPolicy(onSuccess?: () => void): void {
        if (!this.tenantPolicyLoaded || !this.canManageAdminCreationSetting || this.savingTenantPolicy) return;
        this.savingTenantPolicy = true;
        this.tenantPolicyError = '';
        this.tenantSettingsApi.saveTenantSecurityPolicy(
            this.twoFactorMode,
            this.twoFactorMode === 'optional' ? 0 : this.twoFactorGraceDays,
        ).subscribe({
            next: policy => {
                this.twoFactorMode = policy.twoFactorMode ?? 'all';
                this.twoFactorGraceDays = policy.twoFactorGraceDays ?? 0;
                this.notice = 'Политики безопасности сохранены.';
                this.savingTenantPolicy = false;
                this.markSettingsClean();
                this.changeDetector.markForCheck();
                onSuccess?.();
            },
            error: err => {
                this.tenantPolicyError = err.message || 'Не удалось сохранить политики безопасности.';
                this.savingTenantPolicy = false;
                this.changeDetector.markForCheck();
            },
        });
    }

    addCriticality(): void {
      if (!this.settings) return;
      const name = this.newCriticality.trim();
      const max = this.settings.maxCriticalityLevels ?? 5;
      if (!name) return;
      if (this.settings.criticalities.length >= max) {
        this.error = `Максимальное количество уровней критичности — ${max}.`;
        return;
      }
      if (this.settings.criticalities.some(level => level.trim().toLocaleLowerCase() === name.toLocaleLowerCase())) {
        this.error = 'Уровень критичности с таким названием уже существует.';
        return;
      }
      this.settings.criticalities.push(name);
      this.settings.criticalityLevels ??= [];
      this.settings.criticalityLevels.push({
        id: 0,
        code: '',
        name,
        sortOrder: this.settings.criticalities.length,
        isActive: true,
        assignedTicketCount: 0,
        canDelete: true,
      });
      this.newCriticality = '';
      this.error = '';
    }
    removeCriticality(index: number): void {
      if (!this.settings) return;
      const level = this.settings.criticalityLevels?.[index];
      const name = this.settings.criticalities[index];
      if (level && level.assignedTicketCount > 0) {
        this.error = `Уровень «${level.name}» назначен хотя бы одной заявке и не может быть удалён.`;
        return;
      }
      if ((this.activeCriticalityCount() - 1) < (this.settings.minCriticalityLevels ?? 3)) {
        this.error = `Должно оставаться не менее ${this.settings.minCriticalityLevels ?? 3} уровней критичности.`;
        return;
      }
      this.settings.criticalities.splice(index, 1);
      this.settings.criticalityLevels?.splice(index, 1);
      for (const type of this.ticketTypes) {
        if (type.slaByCriticality) delete type.slaByCriticality[name];
      }
      this.error = '';
    }
    renameCriticality(index: number, value: string): void {
      if (!this.settings) return;
      const previous = this.settings.criticalities[index];
      const next = value;
      this.settings.criticalities[index] = next;
      if (this.settings.criticalityLevels?.[index]) this.settings.criticalityLevels[index].name = next;
      if (previous === next) return;
      for (const type of this.ticketTypes) {
        const cells = type.slaByCriticality;
        if (!cells || !(previous in cells)) continue;
        cells[next] = cells[previous];
        delete cells[previous];
      }
    }
    isCriticalityLocked(index: number): boolean {
      const level = this.settings?.criticalityLevels?.[index];
      if (level && level.assignedTicketCount > 0) return true;
      return this.activeCriticalityCount() <= (this.settings?.minCriticalityLevels ?? 3);
    }
    criticalityDeleteHint(index: number): string {
      const level = this.settings?.criticalityLevels?.[index];
      if (level && level.assignedTicketCount > 0) return 'Уровень назначен хотя бы одной заявке и не может быть удалён';
      if (this.activeCriticalityCount() <= (this.settings?.minCriticalityLevels ?? 3)) {
        return `Должно оставаться не менее ${this.settings?.minCriticalityLevels ?? 3} уровней критичности`;
      }
      return 'Удалить уровень';
    }
    private activeCriticalityCount(): number {
      const levels = this.settings?.criticalityLevels;
      return levels?.length ? levels.filter(level => level.isActive).length : (this.settings?.criticalities.length ?? 0);
    }
    addStatus(): void {
        const name = this.newStatus.trim();
        if (!this.settings || !this.validStatusName(name)) return;
        this.settings.statuses.push({ name, pausesSla: false, immutable: false });
        this.settings.statusTransitions = { ...this.settings.statusTransitions, [name]: [] };
        this.newStatus = '';
    }

    private validStatusName(name: string, index?: number): boolean {
        const duplicate = this.settings?.statuses.some((status, i) =>
            i !== index && status.name.toLocaleLowerCase() === name.toLocaleLowerCase());
        this.error = !name || duplicate || name === 'Эскалирована'
            ? 'Укажите уникальное название статуса. Эскалация учитывается отдельно.' : '';
        return !this.error;
    }

    renameStatus(index: number, event: Event): void {
        if (!this.settings) return;
        const input = event.target as HTMLInputElement;
        const status = this.settings.statuses[index];
        const name = input.value.trim();
        if (status.immutable || !this.validStatusName(name, index)) {
            input.value = status.name;
            return;
        }
        const rename = (value: string) => value === status.name ? name : value;
        this.settings.statusTransitions = Object.fromEntries(Object.entries(this.settings.statusTransitions)
            .map(([source, targets]) => [rename(source), targets.map(rename)]));
        status.name = name;
    }
    removeStatus(index: number): void {
      if (!this.settings || this.settings.statuses[index].immutable) return;
      this.sourceIndex = 0;
      const [removed] = this.settings.statuses.splice(index, 1);
      delete this.settings.statusTransitions[removed.name];
      for (const transitions of Object.values(this.settings.statusTransitions)) {
        const transitionIndex = transitions.indexOf(removed.name);
        if (transitionIndex >= 0) transitions.splice(transitionIndex, 1);
      }
    }
    sourceIndex = 0;

    get workflowError(): string {
        if (!this.settings || this.page !== 'statuses') return '';
        const { statuses, statusTransitions } = this.settings;
        const reachable = new Set(['Открыта']);
        const closable = new Set(['Закрыта']);
        for (let pass = 0; pass < statuses.length; pass++) {
            for (const [source, targets] of Object.entries(statusTransitions)) {
                if (reachable.has(source)) targets.forEach(name => reachable.add(name));
                if (targets.some(name => closable.has(name))) closable.add(source);
            }
        }
        for (const { name } of statuses) {
            if (!reachable.has(name)) return 'Нет пути из начального статуса в «' + name + '».';
            if (!closable.has(name)) return 'Из статуса «' + name + '» нельзя закрыть заявку.';
        }
        return '';
    }

    changeEdge(source: string, target: string, enabled?: boolean): void {
        if (!this.settings) return;
        const targets = new Set(this.settings.statusTransitions[source]);
        if (enabled ?? !targets.has(target)) targets.add(target);
        else targets.delete(target);
        this.settings.statusTransitions[source] = [...targets];
    }

    toggleStatusTransition(source: string, target: string, event: Event): void {
        this.changeEdge(source, target, (event.target as HTMLInputElement).checked);
    }
    openTicketTypeEditor(type?: TicketType): void {
        if (type?.builtIn || type?.repair) return;
        this.editingTicketTypeId = type?.id ?? null;
        this.ticketTypeDraft = type
            ? this.cloneTicketType(type)
            : {
                id: '',
                name: '',
                portalAvailable: true,
                repair: false,
                builtIn: false,
                slaEnabled: true,
                reactionSla: '1 ч',
                resolutionSla: '4 ч',
                slaByCriticality: Object.fromEntries(
                    (this.settings?.criticalities ?? []).map(level => [level, { reaction: '60', resolution: '240' }]),
                ),
            };
        this.ticketTypeEditorOpen = true;
    }

    closeTicketTypeEditor(): void {
        this.ticketTypeEditorOpen = false;
        this.ticketTypeDraft = null;
        this.editingTicketTypeId = null;
    }

    saveTicketTypeDraft(): void {
        const draft = this.ticketTypeDraft;
        const name = draft?.name.trim();
        if (!draft || !name) return;
        if (this.ticketTypes.some(type => type.id !== this.editingTicketTypeId && type.name.trim().toLocaleLowerCase() === name.toLocaleLowerCase())) {
            this.error = 'Тип заявки с таким названием уже существует.';
            return;
        }

        const isNewType = this.editingTicketTypeId === null;
        const type = {
            ...draft,
            id: this.editingTicketTypeId ?? `local-type-${Date.now()}-${++this.localIdSequence}`,
            name,
        };
        if (isNewType) {
            this.ticketTypes = [...this.ticketTypes, type];
            this.formDrafts.set(type.id, {
                ticketTypeId: type.id,
                ticketTypeName: type.name,
                fields: this.defaultFields(type.id),
            });
        } else {
            this.ticketTypes = this.ticketTypes.map(item => item.id === type.id ? type : item);
            const formDraft = this.formDrafts.get(type.id);
            if (formDraft) formDraft.ticketTypeName = type.name;
        }

        this.ticketTypeChangesDirty = true;
        this.syncFormTicketTypes();
        this.closeTicketTypeEditor();
        this.error = '';
    }

    archiveType(type: TicketType): void {
        if (type.builtIn || type.repair || !this.ticketTypes.some(item => item.id === type.id)) return;
        if ((type.activeTicketCount ?? 0) > 0) {
            this.error = `Тип «${type.name}» используется в активных заявках и не может быть удалён.`;
            return;
        }
        this.ticketTypes = this.ticketTypes.filter(item => item.id !== type.id);
        this.archivedTicketTypes = [...this.archivedTicketTypes, type];
        this.ticketTypeChangesDirty = true;
        this.syncFormTicketTypes();
        this.error = '';
    }

    restoreType(type: TicketType): void {
        if (this.ticketTypes.some(item => item.name.trim().toLocaleLowerCase() === type.name.trim().toLocaleLowerCase())) {
            this.error = 'Тип заявки с таким названием уже существует.';
            return;
        }
        this.archivedTicketTypes = this.archivedTicketTypes.filter(item => item.id !== type.id);
        this.ticketTypes = [...this.ticketTypes, type];
        this.ticketTypeChangesDirty = true;
        this.syncFormTicketTypes();
        this.error = '';
    }

    deleteArchivedType(type: TicketType): void {
        if (!type.id.startsWith('local-type-')) return;
        if (!confirm(`Удалить тип заявки «${type.name}» из локального списка?`)) return;
        this.archivedTicketTypes = this.archivedTicketTypes.filter(item => item.id !== type.id);
        this.ticketTypeChangesDirty = true;
    }

    saveTicketTypeChanges(): void {
        this.saveSettings();
    }

    discardTicketTypeChanges(): void {
        this.ticketTypes = this.cloneTicketTypes(this.savedTicketTypes);
        this.archivedTicketTypes = this.cloneTicketTypes(this.savedArchivedTicketTypes);
        this.ticketTypeChangesDirty = false;
        this.closeTicketTypeEditor();
        this.remapTicketTypeSla();
        this.syncFormTicketTypes();
        this.error = '';
    }

    previewStart = '';
    previewLoading = false;
    previewResult = '';

    previewSla(type: TicketType, level: string): void {
        const cell = type.slaByCriticality?.[level];
        if (!this.previewStart || !cell || this.slaError(type, level)) return;
        this.previewLoading = true;
        this.previewResult = '';
        this.tenantSettingsApi.previewSla(new Date(this.previewStart).toISOString(), +cell.reaction, +cell.resolution)
            .pipe(finalize(() => {
                this.previewLoading = false;
                this.changeDetector.markForCheck();
            })).subscribe({
                next: result => {
                    const local = (value: string) => new Date(value).toLocaleString('ru-RU');
                    this.previewResult = type.name + ' · ' + level + ' · ' + cell.reaction + '/' + cell.resolution +
                        ' мин. Реакция до ' + local(result.respondBy) + ', решение до ' + local(result.resolveBy) +
                        ' при начале работы в момент окончания срока реакции и без пауз. Местное время, календарь ' + result.timeZoneId + '.';
                },
                error: err => this.previewResult = this.apiError(err, 'Не удалось рассчитать сроки.'),
            });
    }

    slaError(type: TicketType, level: string): string {
        const cell = type.slaByCriticality?.[level];
        if (!type.slaEnabled || cell?.disabled) return '';
        if (!cell || ![cell.reaction, cell.resolution].every(v => /^\d+$/.test(v) && +v > 0 && +v <= 2147483647))
            return 'Укажите целые положительные минуты';
        return +cell.reaction > +cell.resolution ? 'Решение раньше реакции' : '';
    }

    copySla(target: TicketType, id: string): void {
        const source = this.ticketTypes.find(t => t.id === id);
        if (source) target.slaByCriticality = structuredClone(source.slaByCriticality);
    }

    fillSla(type: TicketType, level: string): void {
        const cell = type.slaByCriticality?.[level];
        if (cell && this.settings && !this.slaError(type, level))
            type.slaByCriticality = Object.fromEntries(this.settings.criticalities.map(key => [key, { ...cell }]));
    }

    setTypeSla(type: TicketType, level: string, metric: 'reaction' | 'resolution', value: string): void {
        type.slaByCriticality ??= {};
        type.slaByCriticality[level] ??= { reaction: type.reactionSla, resolution: type.resolutionSla };
        type.slaByCriticality[level][metric] = value;
        this.ticketTypeChangesDirty = true;
    }
    togglePortalSla(field: string, event: Event): void { if (!this.settings) return; this.settings.portalSlaFields = this.toggleString(this.settings.portalSlaFields, field, (event.target as HTMLInputElement).checked); }
    toggleWorkingDay(day: string, event: Event): void { if (!this.settings) return; this.settings.workingDays = this.toggleString(this.settings.workingDays, day, (event.target as HTMLInputElement).checked); }
    addHoliday(): void { if (!this.settings || !this.newHoliday || this.settings.holidays.includes(this.newHoliday)) return; this.settings.holidays = [...this.settings.holidays, this.newHoliday].sort(); this.newHoliday = ''; }
    removeHoliday(date: string): void { if (this.settings) this.settings.holidays = this.settings.holidays.filter(holiday => holiday !== date); }
    readonly deskRoles = [
        { code: 'admin', name: 'Администратор' }, { code: 'manager', name: 'Руководитель' },
        { code: 'agent', name: 'Инженер' },
    ];
    readonly deskActions = [
        { key: 'queue', name: 'Общая очередь', roles: ['admin','manager','agent'] },
        { key: 'assign', name: 'Назначение исполнителя', roles: ['admin','manager'] },
        { key: 'priority', name: 'Изменение критичности', roles: ['admin','manager','agent'] },
        { key: 'accept', name: 'Принятие эскалаций', roles: ['admin','manager'] },
        { key: 'reject', name: 'Отклонение ручных эскалаций', roles: ['admin','manager'] },
        { key: 'reports', name: 'Просмотр отчётов', roles: ['admin','manager','agent'] },
        { key: 'users', name: 'Управление пользователями', roles: ['admin'] },
        { key: 'sla', name: 'Настройка SLA', roles: ['admin'] },
    ];

    togglePermission(key: string, role: string, event: Event): void {
        if (!this.settings || !this.canManageAdminCreationSetting) return;
        if (key === 'reports') return this.toggleReportRole(role, event);
        this.settings.disabledDeskPermissions = this.toggleString(this.settings.disabledDeskPermissions ?? [],
            key + '.' + role, !(event.target as HTMLInputElement).checked);
    }

    toggleReportRole(role: string, event: Event): void { if (!this.settings) return; this.settings.reportAccessRoles = this.toggleString(this.settings.reportAccessRoles ?? [], role, (event.target as HTMLInputElement).checked); }
    savePolicies(): void {
        if (this.savingPolicies || !this.policies.length) return;
        const missingManager = this.policies.find(policy => policy.isActive && (policy.onSlaBreach || policy.onManual) && !this.defaultManagerName && policy.managerUserId === null);
        if (missingManager) {
            this.error = `Выберите руководителя для эскалации по типу «${missingManager.ticketTypeName}».`;
            this.changeDetector.markForCheck();
            return;
        }
        this.savingPolicies = true;
        this.error = '';
        this.workspace.saveEscalationPolicies(this.policies).subscribe({
            next: policies => {
                this.policies = policies;
                this.notice = 'Правила эскалации сохранены.';
                this.savingPolicies = false;
                this.changeDetector.markForCheck();
            },
            error: err => {
                this.error = this.apiError(err, 'Не удалось сохранить правила эскалации.');
                this.savingPolicies = false;
                this.changeDetector.markForCheck();
            },
        });
    }
    addField(form: TicketFormDefinition): void {
        const name = this.newFieldName.trim();
        if (!name) return;
        if (this.newFieldType === 'asset' && form.fields.some(field => field.type === 'asset')) {
            this.error = 'В одной форме можно связать заявку только с одним активом.';
            return;
        }
        form.fields = [...form.fields, {
            id: `field-${Date.now()}-${++this.localIdSequence}`,
            name,
            type: this.newFieldType,
            required: false,
            visibleToRequester: true,
        }];
        this.newFieldName = '';
        this.changeDetector.markForCheck();
    }
    loadForm(ticketTypeId: string): void {
        this.error = '';
        this.notice = '';
        this.forms = [];
        const requestVersion = ++this.formRequestVersion;
        if (!ticketTypeId) {
            this.formLoading = false;
            return;
        }

        const cachedDraft = this.formDrafts.get(ticketTypeId);
        const cachedForm = cachedDraft ?? this.savedFormDrafts.get(ticketTypeId);
        if (cachedForm) {
            this.forms = [cachedForm];
            this.formLoading = false;
            return;
        }

        this.formLoading = true;
        this.tenantSettingsApi.getFormTemplate(ticketTypeId, false).subscribe({
            next: form => {
                if (requestVersion !== this.formRequestVersion) return;
                const draft = this.cloneForm(form);
                this.formDrafts.set(ticketTypeId, draft);
                this.forms = [draft];
                this.formLoading = false;
                this.changeDetector.markForCheck();
            },
            error: err => {
                if (requestVersion !== this.formRequestVersion) return;
                this.formLoading = false;
                this.error = err.message;
                this.changeDetector.markForCheck();
            },
        });
    }
    moveField(form: TicketFormDefinition, event: Pick<CdkDragDrop<FormFieldDefinition[]>, 'previousIndex' | 'currentIndex'>): void {
        moveItemInArray(form.fields, event.previousIndex, event.currentIndex);
        form.fields = [...form.fields];
        this.changeDetector.markForCheck();
    }
    removeField(form: TicketFormDefinition, field: FormFieldDefinition): void {
        if (field.immutable) {
            this.error = `Встроенное поле «${field.name}» нельзя удалить.`;
            return;
        }
        form.fields = form.fields.filter(item => item.id !== field.id);
        for (const dependent of form.fields) {
            if (dependent.conditionFieldId === field.id) this.setConditionField(dependent, '');
        }
        this.changeDetector.markForCheck();
    }
    setOptions(field: FormFieldDefinition, value: string): void { field.options = value.split(',').map(item => item.trim()).filter(Boolean); }
    setDictionary(field: FormFieldDefinition, code: string): void {
        if (code) {
            field.dictionaryCode = code;
            delete field.options;
        } else {
            delete field.dictionaryCode;
            delete field.options;
        }
    }
    setConditionField(field: FormFieldDefinition, fieldId: string): void {
        if (!fieldId) {
            delete field.conditionFieldId;
            delete field.conditionOperator;
            delete field.conditionValue;
            return;
        }
        field.conditionFieldId = fieldId;
        field.conditionOperator = 'equals';
        field.conditionValue = '';
    }
    conditionSourceIsNumeric(form: TicketFormDefinition, field: FormFieldDefinition): boolean {
        return form.fields.find(item => item.id === field.conditionFieldId)?.type === 'number';
    }
    saveForm(form: TicketFormDefinition): void {
        if (this.savingFormIds.has(form.ticketTypeId)) return;
        for (const field of form.fields) {
            if (field.type === 'dictionary' && !field.immutable
                && !field.dictionaryCode && !field.options?.length) {
                this.error = `Для поля «${field.name}» выберите справочник.`;
                return;
            }
            if (!field.conditionFieldId) continue;
            const source = form.fields.find(item => item.id === field.conditionFieldId);
            if (!source || source.id === field.id) {
                this.error = `Для поля «${field.name}» выберите существующее поле условия.`;
                return;
            }
            if (!field.conditionOperator || !field.conditionValue?.trim()) {
                this.error = `Для поля «${field.name}» заполните оператор и значение условия.`;
                return;
            }
            if (field.conditionOperator === 'greaterThan'
                && (source.type !== 'number' || !Number.isFinite(Number(field.conditionValue)))) {
                this.error = `Условие «Больше» для поля «${field.name}» требует числовое поле и значение.`;
                return;
            }
        }
        this.error = '';
        this.notice = '';
        this.savingFormIds.add(form.ticketTypeId);
        this.tenantSettingsApi.saveForm(this.cloneForm(form)).subscribe({
            next: savedForm => {
                const saved = this.cloneForm(savedForm);
                this.savedFormDrafts.set(saved.ticketTypeId, saved);
                this.formDrafts.set(saved.ticketTypeId, saved);
                if (this.formId === saved.ticketTypeId) this.forms = [saved];
                this.savingFormIds.delete(form.ticketTypeId);
                this.notice = 'Схема формы сохранена.';
                this.changeDetector.markForCheck();
            },
            error: err => {
                this.savingFormIds.delete(form.ticketTypeId);
                this.error = err?.error?.detail ?? err?.message ?? 'Не удалось сохранить схему формы.';
                this.changeDetector.markForCheck();
            },
        });
    }
    loadReports(): void {
        const requestId = ++this.reportsRequestId;
        this.reportLoading = true;
        this.reportError = '';
        this.changeDetector.markForCheck();
        this.tenantSettingsApi.getReports(this.reportFrom || undefined, this.reportTo || undefined).subscribe({
            next: reports => {
                if (requestId !== this.reportsRequestId) return;
                this.reports = reports;
                this.reportLoading = false;
                this.changeDetector.markForCheck();
                if (this.reportDetailOpen) this.loadReportDetails();
            },
            error: err => {
                if (requestId !== this.reportsRequestId) return;
                this.reportError = err?.error?.detail ?? err.message ?? 'Не удалось загрузить отчёты.';
                this.reportLoading = false;
                this.changeDetector.markForCheck();
            },
        });
    }
    openReport(report: ReportSummary): void {
        this.activeReport = report;
        this.reportDetailOpen = true;
        this.reportDetailSkip = 0;
        this.loadReportDetails();
        this.changeDetector.markForCheck();
    }
    closeReport(): void {
        this.reportDetailRequestId++;
        this.reportDetailOpen = false;
        this.reportDetailLoading = false;
        this.reportDetail = null;
        this.activeReport = null;
        this.changeDetector.markForCheck();
    }
    changeReportPage(direction: -1 | 1): void {
        this.reportDetailSkip = Math.max(0, this.reportDetailSkip + direction * this.reportDetailTake);
        this.loadReportDetails();
    }
    loadReportDetails(): void {
        if (!this.activeReport) return;
        const requestId = ++this.reportDetailRequestId;
        this.reportDetail = null;
        this.reportDetailLoading = true;
        this.reportError = '';
        this.changeDetector.markForCheck();
        this.tenantSettingsApi.getReportDetails(
            this.activeReport.id,
            this.reportFrom || undefined,
            this.reportTo || undefined,
            this.reportDetailSkip,
            this.reportDetailTake,
        ).subscribe({
            next: detail => {
                if (requestId !== this.reportDetailRequestId) return;
                this.reportDetail = detail;
                this.reportDetailLoading = false;
                this.changeDetector.markForCheck();
            },
            error: err => {
                if (requestId !== this.reportDetailRequestId) return;
                this.reportError = err?.error?.detail ?? err.message ?? 'Не удалось загрузить детализацию отчёта.';
                this.reportDetailLoading = false;
                this.changeDetector.markForCheck();
            },
        });
    }
    private toDateInput(date: Date): string {
        const year = date.getFullYear();
        const month = String(date.getMonth() + 1).padStart(2, '0');
        const day = String(date.getDate()).padStart(2, '0');
        return `${year}-${month}-${day}`;
    }
    downloadCsv(reportType: string): void {
        this.downloadingReportId = reportType;
        this.reportError = '';
        this.tenantSettingsApi.downloadReportCsv(reportType, this.reportFrom || undefined, this.reportTo || undefined).subscribe({
            next: blob => {
                const url = URL.createObjectURL(blob);
                const anchor = document.createElement('a');
                anchor.href = url;
                anchor.download = `itsm-${reportType}.csv`;
                anchor.click();
                URL.revokeObjectURL(url);
                this.downloadingReportId = null;
            },
            error: err => {
                this.reportError = err?.error?.detail ?? err.message ?? 'Не удалось скачать CSV.';
                this.downloadingReportId = null;
            },
        });
    }

    private syncFormTicketTypes(): void {
        this.formTicketTypes = this.ticketTypes.map(type => ({
            id: type.id,
            name: type.name,
            code: type.repair ? 'repair' : null,
            isBuiltIn: type.builtIn ?? type.repair,
            isPortalAvailable: type.portalAvailable,
        }));
    }

    private cloneTicketType(type: TicketType): TicketType {
        return {
            ...type,
            slaValues: type.slaValues?.map(value => ({ ...value })),
            slaByCriticality: type.slaByCriticality
                ? Object.fromEntries(Object.entries(type.slaByCriticality).map(([level, sla]) => [level, { ...sla }]))
                : undefined,
        };
    }

    private cloneTicketTypes(types: TicketType[]): TicketType[] {
        return types.map(type => this.cloneTicketType(type));
    }

    private normalizeSettings(settings: AdminSettings): AdminSettings {
        const levels: CriticalityLevelOption[] = settings.criticalityLevels?.length
            ? settings.criticalityLevels.map(level => ({ ...level }))
            : settings.criticalities.map((name, index) => ({
                id: 0,
                code: '',
                name,
                sortOrder: index + 1,
                isActive: true,
                assignedTicketCount: 0,
                canDelete: true,
            }));
        return {
            ...settings,
            autoAssignmentRoles: [...(settings.autoAssignmentRoles ?? ['agent'])].sort(),
            autoAssignmentExcludedUserIds: [...(settings.autoAssignmentExcludedUserIds ?? [])]
                .sort((left, right) => left - right),
            criticalities: [...settings.criticalities],
            criticalityLevels: levels,
            maxCriticalityLevels: settings.maxCriticalityLevels ?? 5,
            minCriticalityLevels: settings.minCriticalityLevels ?? 3,
            canManageAdminCreation: settings.canManageAdminCreation ?? this.auth.isTenantOwner(),
            slaEnabled: settings.slaEnabled,
        };
    }

    private loadTypeLists(settings: AdminSettings): void {
        this.ticketTypes = this.cloneTicketTypes(settings.ticketTypes ?? []);
        this.archivedTicketTypes = this.cloneTicketTypes(settings.archivedTicketTypes ?? []);
        this.remapTicketTypeSla();
        this.savedTicketTypes = this.cloneTicketTypes(this.ticketTypes);
        this.savedArchivedTicketTypes = this.cloneTicketTypes(this.archivedTicketTypes);
        this.ticketTypesLoaded = true;
        this.ticketTypeChangesDirty = false;
    }

    private remapTicketTypeSla(): void {
        if (!this.settings) return;
        const levels = this.settings.criticalityLevels ?? [];
        const nameById = new Map(levels.map(level => [String(level.id), level.name]));
        for (const type of [...this.ticketTypes, ...this.archivedTicketTypes]) {
            const cells: NonNullable<TicketType['slaByCriticality']> = {};
            for (const level of this.settings.criticalities) {
                cells[level] = type.slaByCriticality?.[level] ?? { reaction: '', resolution: '' };
            }
            for (const value of type.slaValues ?? []) {
                const name = value.criticalityName || nameById.get(String(value.criticalityLevelId)) || '';
                if (!name) continue;
                cells[name] = {
                    disabled: value.isDisabled,
                    reaction: value.reactionTimeMinutes == null ? '' : String(value.reactionTimeMinutes),
                    resolution: value.resolutionTimeMinutes == null ? '' : String(value.resolutionTimeMinutes),
                };
            }
            if (Object.keys(cells).length) type.slaByCriticality = cells;
        }
    }

    private settingsSnapshot(): string {
        return JSON.stringify({
            settings: this.settings,
            ticketTypes: this.ticketTypes,
            archivedTicketTypes: this.archivedTicketTypes,
            manualAssignerUserId: this.manualAssignerUserId,
            serviceDeskHeadUserId: this.serviceDeskHeadUserId,
            allowAdminsCreateAdmins: this.allowAdminsCreateAdmins,
            twoFactorMode: this.twoFactorMode,
            twoFactorGraceDays: this.twoFactorGraceDays,
        });
    }

    private refreshDirtyBaselineIfLoaded(): void {
        if (!this.savedSettingsSnapshot
            && this.settingsLoaded
            && this.section === 'settings'
            && (this.page !== 'ticket-types' || this.ticketTypesLoaded)
            && (this.page !== 'head' || this.serviceDeskHeadLoaded)
            && (!['admin-rights', 'security'].includes(this.page) || this.tenantPolicyLoaded)) {
            if (this.section === 'settings' && this.tenantPolicyLoaded && this.settings) {
                this.settings.allowAdminsCreateAdmins = this.allowAdminsCreateAdmins;
            }
            this.markSettingsClean();
        }
    }

    private markSettingsClean(): void {
        this.savedSettingsSnapshot = this.settingsSnapshot();
    }

    canDeactivate(): boolean {
        return !this.hasUnsavedSettings || confirm('Есть несохранённые изменения настроек. Покинуть страницу без сохранения?');
    }

    @HostListener('window:beforeunload', ['$event'])
    onBeforeUnload(event: BeforeUnloadEvent): void {
        if (!this.hasUnsavedSettings) return;
        event.preventDefault();
        event.returnValue = '';
    }

    private cloneForm(form: TicketFormDefinition): TicketFormDefinition {
        return {
            ...form,
            fields: form.fields.map(field => ({
                ...field,
                options: field.options ? [...field.options] : undefined,
            })),
        };
    }

    private toggleString(values: string[], value: string, enabled: boolean): string[] { return enabled ? [...new Set([...values, value])] : values.filter(item => item !== value); }
    private defaultFields(id: string): FormFieldDefinition[] { return [
        { id: `${id}-title`, name: 'Тема', type: 'string', required: true, visibleToRequester: true, immutable: true },
        { id: `${id}-description`, name: 'Описание', type: 'textarea', required: true, visibleToRequester: true, immutable: true },
        { id: `${id}-priority`, name: 'Критичность', type: 'dictionary', required: true, visibleToRequester: true, options: this.settings?.criticalities, immutable: true },
    ]; }

    editUser(user: UserSummary): void {
        if (!this.canEditUser(user)) return;
        this.expandedUserId = user.id;
        this.editingUserId = user.id;
        const roleIds = this.isTenantOwner(user)
            ? [...user.roleIds]
            : user.roleIds.filter(roleId => this.assignableRoles.some(role => role.id === roleId)).slice(0, 1);
        this.editingUser = { ...user, roleIds };
    }

    resetUserMfa(user: UserSummary): void {
        if (!this.canEditUser(user) || !confirm(`Сбросить 2FA для пользователя «${user.fullName}»? При следующем входе потребуется настроить её заново.`)) return;
        this.error = '';
        this.notice = '';
        this.admin.resetMfa(user.id).subscribe({
            next: updated => {
                this.usersList = this.usersList.map(item => item.id === updated.id ? updated : item);
                this.notice = `2FA пользователя «${user.fullName}» сброшена.`;
                this.changeDetector.markForCheck();
            },
            error: err => {
                this.error = err.message || 'Не удалось сбросить 2FA.';
                this.changeDetector.markForCheck();
            },
        });
    }

    resetUserPassword(user: UserSummary): void {
        if (!this.canEditUser(user)) return;

        this.passwordRequirements.describe().subscribe(description => {
            const newPassword = prompt(`Введите новый пароль для «${user.fullName}».\n${description}`);
            if (newPassword === null) return;

            this.error = '';
            this.notice = '';
            this.saveUserPassword(user, newPassword);
        });
    }

    private saveUserPassword(user: UserSummary, newPassword: string): void {
        this.admin.resetPassword(user.id, newPassword).subscribe({
            next: updated => {
                this.usersList = this.usersList.map(item => item.id === updated.id ? updated : item);
                this.notice = `Пароль пользователя «${user.fullName}» сброшен.`;
                this.changeDetector.markForCheck();
            },
            error: err => {
                this.error = err.error?.message || err.message || 'Не удалось сбросить пароль.';
                this.changeDetector.markForCheck();
            },
        });
    }

    toggleUserDetails(userId: number): void {
        this.expandedUserId = this.expandedUserId === userId ? null : userId;
    }

    cancelEdit(): void {
        this.editingUserId = null;
        this.editingUser = null;
        this.expandedUserId = null;
        this.error = '';
    }

    toggleEditingUserRole(roleId: number, event: Event): void {
        if (!this.editingUser) return;
        const selectedRole = this.availableRoles.find(role => role.id === roleId);
        if (selectedRole?.code === 'tenant_owner') return;
        const checked = (event.target as HTMLInputElement).checked;
        this.editingUser.roleIds = checked ? [roleId] : [];
    }

    saveUser(userId: number): void {
        const target = this.usersList.find(user => user.id === userId);
        if (target && !this.canEditUser(target)) {
            this.error = 'Изменять учётную запись владельца может только глобальный администратор.';
            return;
        }
        if (target && this.isSelfTenantOwner(target) && this.editingUser?.isActive === false) {
            this.error = 'Владелец тенанта не может деактивировать собственную учётную запись.';
            return;
        }
        if (!this.editingUser || !this.editingUser.roleIds || this.editingUser.roleIds.length === 0) {
            this.error = 'Назначьте пользователю хотя бы одну роль.';
            return;
        }
        const request: UpdateAdminUserRequest = {
            username: this.editingUser.username ?? '',
            email: this.editingUser.email ?? '',
            fullName: this.editingUser.fullName ?? '',
            department: this.editingUser.department ?? null,
            managerId: this.editingUser.managerId ?? null,
            tenantId: this.editingUser.tenantId ?? null,
            isActive: this.editingUser.isActive ?? true,
            roleIds: this.editingUser.roleIds,
        };
        this.admin.updateUser(userId, request).subscribe({
            next: updated => {
                this.usersList = this.usersList.map(u => u.id === userId ? updated : u);
                this.editingUserId = null;
                this.editingUser = null;
                this.expandedUserId = null;
                this.notice = 'Пользователь обновлён.';
                this.error = '';
                this.loadUserQuota();
            },
            error: err => {
                this.error = err.message || 'Не удалось обновить пользователя.';
            },
        });
    }

    private loadUserQuota(): void {
        this.quotaError = '';
        this.quotaService.getCurrentTenantQuota().subscribe({
            next: quota => {
                this.userQuota = quota;
                this.changeDetector.markForCheck();
            },
            error: () => {
                this.quotaError = 'Не удалось загрузить состояние лимита пользователей.';
                this.changeDetector.markForCheck();
            },
        });
    }

    findUserName(userId: number | null): string | undefined {
        if (!userId) return undefined;
        return this.usersList.find(u => u.id === userId)?.fullName;
    }

    findRoleName(roleId: number): string | undefined {
        return this.availableRoles.find(r => r.id === roleId)?.name;
    }

    getUserRoles(user: UserSummary): RoleSummary[] {
        return user.roleIds
            .map(id => this.availableRoles.find(role => role.id === id))
            .filter((role): role is RoleSummary => role !== undefined);
    }

    isTenantOwner(user: UserSummary): boolean {
        return user.roleCodes?.includes('tenant_owner') === true
            || user.roleIds.some(id => this.availableRoles.find(role => role.id === id)?.code === 'tenant_owner');
    }

    get usersReadOnly(): boolean {
        return !this.auth.isTenantOwner() && !!this.settings?.disabledDeskPermissions?.includes('users.admin');
    }

    canEditUser(user: UserSummary): boolean {
        if (this.usersReadOnly) return false;
        return !this.isTenantOwner(user) || this.auth.isTenantAdmin() || this.auth.isTenantOwner();
    }

    canResetUserMfa(user: UserSummary): boolean {
        return !this.isCurrentUser(user) && this.canEditUser(user);
    }

    canResetUserPassword(user: UserSummary): boolean {
        if (this.isCurrentUser(user) || !this.canEditUser(user)) return false;
        const targetIsAdmin = user.roleCodes?.includes('admin')
            || this.getUserRoles(user).some(role => role.code === 'admin');
        return !targetIsAdmin || this.isTenantOwner(user) || this.auth.isTenantOwner();
    }

    private isCurrentUser(user: UserSummary): boolean {
        return user.username.toLocaleLowerCase() === this.auth.getLogin().toLocaleLowerCase();
    }

    isSelfTenantOwner(user: UserSummary): boolean {
        return this.isTenantOwner(user) && this.auth.isTenantOwner()
            && user.username.toLocaleLowerCase() === this.auth.getLogin().toLocaleLowerCase();
    }

    clearUserFilters(): void {
        this.usersSearch = '';
        this.usersDepartmentFilter = '';
        this.usersRoleFilter = '';
        this.usersStatusFilter = '';
    }
}
