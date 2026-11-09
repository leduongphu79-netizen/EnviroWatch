import type { ApiClient } from './client';
import type {
  AccountStatus,
  AdminUser,
  AlertRule,
  ApiKeyInfo,
  ChangePasswordRequest,
  CreatedApiKey,
  LoginRequest,
  Page,
  Profile,
  RegisterRequest,
  Role,
  Subscription,
  SubscriptionRequest,
  TokenResponse,
} from './types';

export interface UserQuery {
  page: number;
  pageSize: number;
  role?: Role | undefined;
  status?: AccountStatus | undefined;
}

const account = { auth: 'required', scope: 'account' } as const;
const signalOf = (signal?: AbortSignal) => (signal ? { signal } : {});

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
    return this.client.request('/api/identity/alert-rules', { auth: 'optional', scope: 'data', ...signalOf(signal) });
  }

  /** R12 GET. */
  me(signal?: AbortSignal): Promise<Profile> {
    return this.client.request('/api/identity/me', { ...account, ...signalOf(signal) });
  }

  /** R12 PATCH. */
  updateDisplayName(displayName: string): Promise<Profile> {
    return this.client.request('/api/identity/me', { ...account, method: 'PATCH', body: { displayName } });
  }

  /** R13. Policy `auth-strict`, tinh theo IP chu khong theo nguoi dung. */
  changePassword(body: ChangePasswordRequest): Promise<void> {
    return this.client.request('/api/identity/me/password', { method: 'POST', auth: 'required', scope: 'auth-strict', body });
  }

  /** R14. */
  subscriptions(signal?: AbortSignal): Promise<Subscription[]> {
    return this.client.request('/api/identity/me/subscriptions', { ...account, ...signalOf(signal) });
  }

  /** R15 PUT. */
  saveSubscription(region: string, body: SubscriptionRequest): Promise<Subscription> {
    return this.client.request(`/api/identity/me/subscriptions/${encodeURIComponent(region)}`, { ...account, method: 'PUT', body });
  }

  /** R15 DELETE. */
  deleteSubscription(region: string): Promise<void> {
    return this.client.request(`/api/identity/me/subscriptions/${encodeURIComponent(region)}`, { ...account, method: 'DELETE' });
  }

  /** R16 GET. */
  apiKeys(signal?: AbortSignal): Promise<ApiKeyInfo[]> {
    return this.client.request('/api/identity/me/api-keys', { ...account, ...signalOf(signal) });
  }

  /** R16 POST. Phan hoi nay la lan duy nhat khoa day du xuat hien. */
  createApiKey(name: string): Promise<CreatedApiKey> {
    return this.client.request('/api/identity/me/api-keys', { ...account, method: 'POST', body: { name } });
  }

  /** R17. */
  revokeApiKey(id: string): Promise<void> {
    return this.client.request(`/api/identity/me/api-keys/${encodeURIComponent(id)}`, { ...account, method: 'DELETE' });
  }

  /** R18. */
  adminUsers(query: UserQuery, signal?: AbortSignal): Promise<Page<AdminUser>> {
    const params = new URLSearchParams({ page: String(query.page), pageSize: String(query.pageSize) });
    if (query.role !== undefined) {
      params.set('role', query.role);
    }

    if (query.status !== undefined) {
      params.set('status', query.status);
    }

    return this.client.request(`/api/identity/admin/users?${params.toString()}`, { ...account, ...signalOf(signal) });
  }

  /** R19. Ly do la tuy chon. */
  disableUser(id: string, reason: string | undefined): Promise<AdminUser> {
    return this.client.request(`/api/identity/admin/users/${encodeURIComponent(id)}/disable`, {
      ...account,
      method: 'POST',
      ...(reason !== undefined ? { body: { reason } } : {}),
    });
  }

  /** R20. */
  enableUser(id: string): Promise<AdminUser> {
    return this.client.request(`/api/identity/admin/users/${encodeURIComponent(id)}/enable`, { ...account, method: 'POST' });
  }

  /** R21. */
  setUserRole(id: string, role: 'user' | 'developer'): Promise<AdminUser> {
    return this.client.request(`/api/identity/admin/users/${encodeURIComponent(id)}/role`, { ...account, method: 'PUT', body: { role } });
  }
}
