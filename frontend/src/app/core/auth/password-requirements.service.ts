import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { catchError, map, of } from 'rxjs';
import { environment } from '../../../environments/environment';

interface PasswordRequirements {
    minLength: number;
    requireDigit: boolean;
    requireLowercase: boolean;
    requireUppercase: boolean;
    requireSpecial: boolean;
}

@Injectable({ providedIn: 'root' })
export class PasswordRequirementsService {
    private readonly http = inject(HttpClient);

    describe() {
        return this.http.get<PasswordRequirements>(`${environment.apiBaseUrl}/auth/password-requirements`).pipe(
            map(policy => {
                const requirements = [`минимум ${policy.minLength} символов`];
                if (policy.requireDigit) requirements.push('цифра');
                if (policy.requireLowercase) requirements.push('строчная буква');
                if (policy.requireUppercase) requirements.push('заглавная буква');
                if (policy.requireSpecial) requirements.push('спецсимвол');
                return `Требования к паролю: ${requirements.join(', ')}.`;
            }),
            catchError(() => of('')),
        );
    }
}
