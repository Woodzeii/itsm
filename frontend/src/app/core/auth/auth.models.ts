export interface LoginRequest {
    username: string;
    password: string;
}

export interface LoginResponse {
    requiresTwoFactor: boolean;
    requiresTwoFactorSetup: boolean;
    canSkipTwoFactorSetup: boolean;
    userId: number;
    challengeId: string;
    secret: string;
    otpAuthUri: string;
    qrCodeImageBase64: string;
    message: string;
    accessToken?: string;
    tokenType?: string;
    expiresIn?: number;
    twoFactorGraceEndsAt?: string;
}

export interface VerifyTwoFactorRequest {
    challengeId: string;
    code: string;
    useRecoveryCode?: boolean;
}

export interface SkipTwoFactorSetupRequest {
    challengeId: string;
}

export interface VerifyTwoFactorResponse {
    accessToken: string;
    tokenType: string;
    expiresIn: number;
    recoveryCodes?: string[];
}

/** Ответ GET /api/auth/session — роли и активная роль сессии берутся с бэкенда. */
export interface SessionResponse {
    userId: number;
    login: string;
    email: string;
    roles: string[];
    activeRole: string | null;
    requiresRoleSelection: boolean;
    mustChangePassword: boolean;
    deploymentMode: 'SaaS' | 'OnPremise';
}

export interface SelectRoleRequest {
    role: string;
}

/** Ответ POST /api/auth/session/role — новый токен, ограниченный выбранной ролью. */
export interface SelectRoleResponse {
    accessToken: string;
    tokenType: string;
    expiresIn: number;
    activeRole: string;
    roles: string[];
    mustChangePassword: boolean;
}