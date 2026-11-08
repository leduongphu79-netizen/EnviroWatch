import type { ApiClient } from './client';
import type { AlertRule, LoginRequest, Profile, RegisterRequest, TokenResponse } from './types';

export class IdentityApi {
  constructor(private readonly client: ApiClient) {}

  /** R7. */
  register(body: RegisterRequest): Promise<Profile> {
    return this.client.request('/api/identity/auth/register', { method: 'POST', auth: 'none', scope: 'auth-strict', body });
  }

  /** R8. */
  login(body: LoginRequest): Promise<TokenResponse> {
    return this.client.request('/api/identity/auth/login', { method: 'POST', auth: 'none', scope: 'auth-strict', body });
  }

  /** R11. */
  alertRules(signal?: AbortSignal): Promise<AlertRule[]> {
    return this.client.request('/api/identity/alert-rules', { auth: 'optional', scope: 'data', ...(signal ? { signal } : {}) });
  }
}
