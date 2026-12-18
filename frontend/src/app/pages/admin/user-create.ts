import { CommonModule } from '@angular/common';
import { Component, OnInit, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { AdminService } from '../../core/admin/admin.service';
import { AuthService } from '../../core/auth/auth.service';
import { CreateAdminUserRequest, RoleSummary, UserSummary } from '../../core/admin/admin.models';
import { DictionaryValueDto } from '../../core/dictionaries/dictionary.models';
import { DictionaryApiService } from '../../core/dictionaries/dictionary.service';
import { HttpWorkspaceApiService } from '../../core/workspace/http-workspace-api.service';

@Component({
    selector: 'app-user-create',
    standalone: true,
    imports: [CommonModule, FormsModule],
    template: `
    <section class="page">
      <header class="heading">
        <div><p class="eyebrow">Администрирование</p><h1>Новый пользователь</h1><p class="intro">Создайте учётную запись и назначьте одну или несколько ролей.</p></div>
      </header>

      @if (error) { <p class="feedback error" role="alert">{{ error }}</p> }
      @if (notice) { <p class="feedback success" role="status">{{ notice }}</p> }

      <form class="user-form" autocomplete="off" (ngSubmit)="createUser()">
        <section class="panel">
          <header><span class="step">01</span><div><h2>Основные данные</h2><p>Контактные и организационные сведения</p></div></header>
          <div class="field-grid">
            <label class="wide">ФИО
              <input name="fullName" [(ngModel)]="form.fullName" autocomplete="name" required />
              @if (getFieldErrors('fullName').length > 0) {
                <div class="field-errors">
                  @for (err of getFieldErrors('fullName'); track err) {
                    <p class="error-item">✘ {{ err }}</p>
                  }
                </div>
              }
            </label>
            <label>Email (логин)
              <input name="newUserEmail" type="email" [(ngModel)]="form.email" autocomplete="off" required />
              @if (getFieldErrors('email').length > 0) {
                <div class="field-errors">
                  @for (err of getFieldErrors('email'); track err) {
                    <p class="error-item">✘ {{ err }}</p>
                  }
                </div>
              }
            </label>
            <label>Username
              <input name="newUserLogin" [(ngModel)]="form.username" autocomplete="off" required />
              @if (getFieldErrors('username').length > 0) {
                <div class="field-errors">
                  @for (err of getFieldErrors('username'); track err) {
                    <p class="error-item">✘ {{ err }}</p>
                  }
                </div>
              }
            </label>
            <label>Подразделение
              <select name="department" [(ngModel)]="form.department">
                <option [ngValue]="null">Не указано</option>
                @for (department of departmentValues; track department.code) {
                  <option [ngValue]="department.name">{{ department.name }}</option>
                }
              </select>
              @if (getFieldErrors('department').length > 0) {
                <div class="field-errors">
                  @for (err of getFieldErrors('department'); track err) {
                    <p class="error-item">✘ {{ err }}</p>
                  }
                </div>
              }
            </label>
            <label>Руководитель
              <select name="managerId" [(ngModel)]="form.managerId">
                <option [ngValue]="null">Не назначен</option>
                @for (manager of managers; track manager.id) { <option [ngValue]="manager.id">{{ manager.fullName }} · {{ manager.department }}</option> }
              </select>
            </label>
          </div>
        </section>

        <section class="panel">
          <header><span class="step">02</span><div><h2>Авторизация и безопасность</h2><p>Первичный пароль и доступ к системе</p></div></header>
          <div class="security-grid">
            <label>Первичный пароль
              <input name="initialPassword" type="password" [(ngModel)]="form.initialPassword" autocomplete="new-password" required />
              <small>Не менее 12 символов, с заглавной буквой и спецсимволом.</small>
              @if (getPasswordErrors().length > 0) {
                <div class="password-errors">
                  @for (error of getPasswordErrors(); track error) {
                    <p class="error-item">✘ {{ error }}</p>
                  }
                </div>
              }
            </label>
            <label class="active-toggle"><input name="isActive" type="checkbox" [(ngModel)]="form.isActive" /><span><strong>Учётная запись активна</strong><small>Отключите, чтобы создать пользователя заблокированным.</small></span></label>
          </div>
        </section>

        <section class="panel">
          <header><span class="step">03</span><div><h2>Назначение роли</h2><p>Выберите одну роль: администратор, руководитель, инженер ТП или пользователь портала</p></div></header>
          <div class="role-grid single-select">
            <label>Роль
              <select name="roleId" [ngModel]="selectedRoleId" (ngModelChange)="selectRole($event)">
                <option [ngValue]="null">Не выбрана</option>
                @for (role of availableRolesForCreate; track role.id) {
                  <option [ngValue]="role.id" [disabled]="isRoleBlocked(role)">{{ role.name }}@if (isRoleBlocked(role)) { — {{ adminRoleBlockedMessage }} }</option>
                }
              </select>
            </label>
          </div>
          @if (availableRolesForCreate.length && !selectedRoleId) { <p class="role-hint">Выберите хотя бы одну роль.</p> }
          @if (isAdminRoleBlockedForCurrentUser) { <p class="role-hint">{{ adminRoleBlockedMessage }}</p> }
        </section>

        <footer class="form-actions"><span>Пароль не отображается в списке пользователей.</span><button class="primary" type="submit" [disabled]="saving || roles.length === 0 || !isFormValid()">{{ saving ? 'Создание…' : 'Создать пользователя' }}</button></footer>
      </form>
    </section>
  `,
    styles: [`
      :host { display:block; color:#202734; }
      .page { max-width:980px; margin:auto; padding:25px 28px 38px; }
      .heading { margin-bottom:20px; }
      .eyebrow { margin:0 0 4px; color:#8993a1; font-size:10px; }
      h1 { margin:0; font-size:23px; }
      .intro { margin:7px 0 0; color:#778292; font-size:12px; }
      .panel { margin-bottom:13px; border:1px solid #e2e7ed; border-radius:7px; background:#fff; }
      .panel > header { display:flex; align-items:center; gap:12px; padding:16px; border-bottom:1px solid #edf0f4; }
      .step { width:29px; height:29px; display:grid; place-items:center; border-radius:5px; background:#edf4ff; color:#2864bf; font-size:10px; font-weight:700; }
      h2 { margin:0; font-size:13px; }
      .panel > header p { margin:4px 0 0; color:#8993a1; font-size:10px; }
      .field-grid { display:grid; grid-template-columns:repeat(2,minmax(0,1fr)); gap:14px; padding:16px; }
      label { display:grid; gap:6px; color:#657181; font-size:10px; }
      input:not([type=checkbox]), select { width:100%; min-width:0; min-height:37px; padding:8px 10px; border:1px solid #dfe4ea; border-radius:5px; background:#fff; color:#303b49; font:inherit; font-size:12px; }
      input:focus, select:focus { outline:2px solid #8db7f3; outline-offset:1px; border-color:#4d88d9; }
      .wide { grid-column:1/-1; }
      .security-grid { display:grid; grid-template-columns:1fr 1fr; align-items:center; gap:18px; padding:16px; }
      .security-grid small { color:#8993a1; font-size:9px; line-height:1.5; }
      .password-errors { margin-top:8px; padding:8px; border-radius:4px; background:#fff0ef; }
      .field-errors { margin-top:6px; padding:6px 8px; border-radius:4px; background:#fff0ef; }
      .error-item { margin:4px 0; color:#a93232; font-size:9px; line-height:1.4; }
      .error-item:first-child { margin-top:0; }
      .error-item:last-child { margin-bottom:0; }
      .active-toggle { display:flex; align-items:flex-start; gap:10px; padding:12px; border:1px solid #e6eaf0; border-radius:5px; }
      .active-toggle input, .role-option input { accent-color:#2872c8; }
      .active-toggle input { margin:2px 0 0; }
      .active-toggle span { display:grid; gap:4px; }
      .active-toggle strong { color:#414c5a; font-size:11px; font-weight:600; }
      .role-grid { display:grid; grid-template-columns:repeat(2,minmax(0,1fr)); gap:8px; margin:0; padding:16px; border:0; }
      .role-option { display:flex; align-items:center; gap:9px; min-height:42px; padding:0 11px; border:1px solid #e6eaf0; border-radius:5px; color:#414c5a; cursor:pointer; }
      .role-option:has(input:checked) { border-color:#8db7f3; background:#f5f9ff; }
      .role-option input { margin:0; }
      .role-hint { margin:0 16px 14px; color:#a34438; font-size:10px; }
      .form-actions { display:flex; align-items:center; justify-content:space-between; gap:12px; padding:4px 0; }
      .form-actions > span { color:#8993a1; font-size:10px; }
      .primary { min-height:38px; padding:0 15px; border:0; border-radius:5px; background:#2563eb; color:#fff; font-size:11px; font-weight:650; cursor:pointer; }
      .primary:disabled { opacity:.55; cursor:not-allowed; }
      .feedback { padding:10px 12px; border-radius:4px; font-size:11px; }
      .error { color:#a93232; background:#fff0ef; }
      .success { color:#176f52; background:#edf8f2; }
      .visually-hidden { position:absolute; width:1px; height:1px; padding:0; margin:-1px; overflow:hidden; clip:rect(0,0,0,0); white-space:nowrap; border:0; }
      @media(max-width:650px) {
        .page { padding:20px 13px 30px; }
        .field-grid,.security-grid,.role-grid { grid-template-columns:1fr; }
        .wide { grid-column:auto; }
        .form-actions { align-items:stretch; flex-direction:column; }
      }
    `],
})
export class UserCreateComponent implements OnInit {
    private readonly admin = inject(AdminService);
    private readonly auth = inject(AuthService);
    private readonly tenantSettingsApi = inject(HttpWorkspaceApiService);
    private readonly dictionaryApi = inject(DictionaryApiService);
    private readonly router = inject(Router);

    managers: UserSummary[] = [];
    roles: RoleSummary[] = [];
    departmentValues: DictionaryValueDto[] = [];
    saving = false;
    error = '';
    notice = '';
    selectedRoleId: number | null = null;
    allowAdminsCreateAdmins = true;
    form = this.emptyForm();

    get availableRolesForCreate(): RoleSummary[] {
        return this.roles.filter(role => ['admin', 'manager', 'agent', 'portal_user'].includes(role.code));
    }

    get isAdminRoleBlockedForCurrentUser(): boolean {
        return this.auth.getRole() === 'admin' && !this.allowAdminsCreateAdmins;
    }

    get adminRoleBlockedMessage(): string {
        return 'Создание админа недоступно. Обратитесь к владельцу тенанта';
    }

    ngOnInit(): void {
        this.tenantSettingsApi.getTenantAdminCreationPolicy().subscribe({
            next: settings => {
                this.allowAdminsCreateAdmins = settings.allowAdminsCreateAdmins;
            },
            error: err => {
                this.allowAdminsCreateAdmins = false;
                this.error = err.message || 'Не удалось загрузить настройки тенанта.';
            },
        });
        this.admin.getUsers().subscribe({
            next: users => this.managers = users.filter(user => user.isActive),
            error: err => this.error = err.message || 'Не удалось загрузить список пользователей.',
        });
        this.admin.getRoles().subscribe({
            next: roles => {
                this.roles = roles.filter(role => ['admin', 'manager', 'agent', 'portal_user'].includes(role.code));
                this.selectedRoleId = this.form.roleIds[0] ?? null;
            },
            error: err => this.error = err.message || 'Не удалось загрузить справочник ролей.',
        });
        this.dictionaryApi.getValues('departments').subscribe({
            next: values => this.departmentValues = values.filter(value => !value.isArchived),
            error: err => this.error = err.message || 'Не удалось загрузить подразделения.',
        });
    }

    selectRole(roleId: number | null): void {
        this.selectedRoleId = roleId;
        this.form.roleIds = roleId ? [roleId] : [];
    }

    isRoleBlocked(role: RoleSummary): boolean {
        return role.code === 'admin' && this.isAdminRoleBlockedForCurrentUser;
    }

    createUser(): void {
        const allErrors = this.getAllFormErrors();
        if (allErrors.length > 0) {
            this.error = 'Ошибки в форме:\n' + allErrors.join('\n');
            return;
        }
        if (this.saving || !this.form.roleIds.length) return;
        this.saving = true;
        this.error = '';
        this.notice = '';

        const tenantId = this.auth.getTenantId();
        const request: CreateAdminUserRequest = {
            ...this.form,
            tenantId,
            managerId: this.form.managerId,
        };

        this.admin.createUser(request).subscribe({
            next: user => {
                this.saving = false;
                void this.router.navigate(['/admin/users'], {
                    state: { userCreated: user.fullName },
                }).catch(err => {
                    this.error = err.message || 'Пользователь создан, но не удалось открыть список пользователей.';
                });
            },
            error: err => {
                this.error = err.message || 'Не удалось создать пользователя.';
                this.saving = false;
            },
        });
    }

    isFormValid(): boolean {
        return this.getAllFormErrors().length === 0 && this.form.roleIds.length > 0;
    }

    getAllFormErrors(): string[] {
        const errors: string[] = [];
        
        errors.push(...this.getFieldErrors('fullName'));
        errors.push(...this.getFieldErrors('email'));
        errors.push(...this.getFieldErrors('username'));
        errors.push(...this.getFieldErrors('department'));
        errors.push(...this.getPasswordErrors());

        return errors;
    }

    getFieldErrors(field: keyof CreateAdminUserRequest): string[] {
        const errors: string[] = [];
        const value = this.form[field] as string | null | undefined;

        if (!value || (typeof value === 'string' && !value.trim())) {
            return errors;
        }

        if (field === 'fullName') {
            if (value.length < 3) errors.push('ФИО должно содержать минимум 3 символа');
            if (value.length > 100) errors.push('ФИО не должно превышать 100 символов');
            if (!/^[а-яА-ЯёЁa-zA-Z\s\-'.]+$/.test(value)) errors.push('ФИО содержит недопустимые символы');
        }

        if (field === 'email') {
            const emailRegex = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;
            if (!emailRegex.test(value)) errors.push('Некорректный адрес Email');
            if (value.length > 100) errors.push('Email не должен превышать 100 символов');
        }

        if (field === 'username') {
            if (value.length < 3) errors.push('Username должен содержать минимум 3 символа');
            if (value.length > 50) errors.push('Username не должен превышать 50 символов');
            if (!/^[a-zA-Z0-9._-]+$/.test(value)) errors.push('Username может содержать только букв, цифр, точек, подчёркиваний и дефисов');
        }

        if (field === 'department') {
            if (value.length < 2) errors.push('Департамент должен содержать минимум 2 символа');
            if (value.length > 100) errors.push('Департамент не должен превышать 100 символов');
        }

        return errors;
    }

    getPasswordErrors(): string[] {
        const pwd = this.form.initialPassword;
        const errors: string[] = [];

        if (!pwd) return errors;

        if (pwd.length < 12) {
            errors.push('Пароль: минимум 12 символов');
        }
        if (!/[A-Z]/.test(pwd)) {
            errors.push('Пароль: требуется заглавная буква');
        }
        if (!/[!@#$%^&*()_+\-=\[\]{};':"\\|,.<>\/?]/.test(pwd)) {
            errors.push('Пароль: требуется спецсимвол');
        }

        return errors;
    }

    private emptyForm(): CreateAdminUserRequest {
        return { fullName: '', email: '', username: '', department: null, managerId: null, tenantId: null, initialPassword: '', isActive: true, roleIds: [] };
    }
}