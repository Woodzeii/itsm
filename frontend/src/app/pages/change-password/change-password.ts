import { ChangeDetectorRef, Component, OnInit, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { TwoFactorService } from '../../core/auth/two-factor.service';
import { AuthService } from '../../core/auth/auth.service';
import { PasswordRequirementsService } from '../../core/auth/password-requirements.service';

@Component({
    selector: 'app-change-password',
    standalone: true,
    imports: [FormsModule],
    template: `
    <main class="page">
      <form class="card" (ngSubmit)="submit()">
        <p class="eyebrow">Безопасность учётной записи</p>
        <h1>Задайте новый пароль</h1>
        <p class="description">Для продолжения работы необходимо сменить пароль.</p>
        @if (error) { <p class="message error" role="alert">{{ error }}</p> }
        <label>Текущий пароль
          <input name="currentPassword" [(ngModel)]="currentPassword" type="password" autocomplete="current-password" required />
        </label>
        <label>Новый пароль
          <input name="newPassword" [(ngModel)]="newPassword" type="password" autocomplete="new-password" required />
          @if (passwordRequirements) { <small>{{ passwordRequirements }}</small> }
        </label>
        <label>Повторите новый пароль
          <input name="confirmPassword" [(ngModel)]="confirmPassword" type="password" autocomplete="new-password" required />
        </label>
        <button type="submit" [disabled]="saving || !currentPassword || !newPassword || newPassword !== confirmPassword">
          {{ saving ? 'Сохранение…' : 'Сменить пароль' }}
        </button>
      </form>
    </main>
  `,
    styles: [`
      :host { display:block; min-height:100vh; font-family:Arial,sans-serif; }
      .page { min-height:100vh; display:grid; place-items:center; padding:24px; background:#eef4ff; }
      .card { width:min(100%,440px); display:grid; gap:14px; padding:30px; border-radius:12px; background:#fff; box-shadow:0 10px 30px rgba(15,23,42,.12); }
      .eyebrow { margin:0; color:#2563eb; font-size:11px; font-weight:700; text-transform:uppercase; }
      h1 { margin:0; color:#111827; font-size:23px; }
      .description { margin:0; color:#667085; font-size:13px; line-height:1.5; }
      label { display:grid; gap:6px; color:#475467; font-size:12px; }
      input { min-height:40px; padding:8px 10px; border:1px solid #d0d5dd; border-radius:6px; font:inherit; }
      button { min-height:40px; border:0; border-radius:6px; background:#2563eb; color:#fff; font:inherit; font-weight:600; cursor:pointer; }
      button:disabled { opacity:.55; cursor:default; }
      .message { margin:0; padding:10px; border-radius:5px; font-size:12px; }
      .error { color:#a93232; background:#fff0ef; }
    `],
})
export class ChangePasswordComponent implements OnInit {
    private readonly auth = inject(AuthService);
    private readonly passwordService = inject(TwoFactorService);
    private readonly requirements = inject(PasswordRequirementsService);
    private readonly router = inject(Router);
    private readonly cdr = inject(ChangeDetectorRef);

    currentPassword = '';
    newPassword = '';
    confirmPassword = '';
    error = '';
    saving = false;
    passwordRequirements = '';

    ngOnInit(): void {
        this.loadPasswordRequirements();
    }

    private loadPasswordRequirements(): void {
        this.requirements.describe().subscribe(description => {
            this.passwordRequirements = description;
            this.cdr.markForCheck();
        });
    }

    submit(): void {
        if (this.saving || !this.currentPassword || !this.newPassword) return;
        if (this.newPassword !== this.confirmPassword) {
            this.error = 'Пароли не совпадают.';
            return;
        }

        this.error = '';
        this.saving = true;
        this.passwordService.changePassword({
            currentPassword: this.currentPassword,
            newPassword: this.newPassword,
        }).subscribe({
            next: () => this.auth.loadSession().subscribe({
                next: session => {
                    this.saving = false;
                    this.router.navigateByUrl(session.requiresRoleSelection
                        ? '/select-role'
                        : this.auth.homeUrlForRole(session.activeRole ?? session.roles[0]));
                },
                error: error => {
                    this.saving = false;
                    this.error = this.getErrorMessage(error);
                    this.cdr.markForCheck();
                },
            }),
            error: error => {
                this.saving = false;
                this.error = this.getErrorMessage(error);
                this.loadPasswordRequirements();
                this.cdr.markForCheck();
            },
        });
    }

    private getErrorMessage(error: unknown): string {
        if (typeof error === 'object' && error !== null) {
            const payload = error as { error?: { message?: unknown }; message?: unknown };
            if (typeof payload.error?.message === 'string') return payload.error.message;
            if (typeof payload.message === 'string') return payload.message;
        }
        return 'Не удалось изменить пароль.';
    }
}
