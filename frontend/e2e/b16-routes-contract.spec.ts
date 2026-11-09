// B16. Goi ca 25 route that qua Gateway, so TAP KHOA JSON voi fixture cua frontend, va doi chieu FakeIdentity voi Identity that.
// Tieu chi dat: du 25 route; khong lech khoa nao; trinh tu xoay / dung lai token cua FakeIdentity giong service that.
// Du lieu: cac tai khoan e2e-b16-*@test.invalid, mot tai khoan duoc cap admin tam va thu hoi cuoi spec, mot subscription, mot canh bao. Don: e2e/README.md.
import { expect, test, type APIRequestContext, type APIResponse } from '@playwright/test';
import { FakeIdentity } from '../tests/fakes';
import * as fx from '../tests/fixtures/handoff';
import { GATEWAY, PASSWORD, grantAdmin, publishAlert, register, revokeAdmin, uniqueEmail } from './support';

function paths(value: unknown, prefix = ''): string[] {
  if (Array.isArray(value)) {
    return value.length > 0 ? paths(value[0], `${prefix}[]`) : [`${prefix}[]`];
  }

  if (typeof value === 'object' && value !== null) {
    return Object.entries(value).flatMap(([key, item]) => paths(item, prefix === '' ? key : `${prefix}.${key}`));
  }

  return [prefix];
}

class Contract {
  readonly seen = new Set<string>();
  readonly mismatches: string[] = [];

  compare(route: string, actual: unknown, expected: unknown): void {
    this.seen.add(route);
    const a = new Set(paths(actual));
    const e = new Set(paths(expected));
    const missing = [...e].filter(p => !a.has(p));
    const extra = [...a].filter(p => !e.has(p));
    if (missing.length > 0 || extra.length > 0) {
      this.mismatches.push(`${route}: missing=[${missing.join(', ')}] extra=[${extra.join(', ')}]`);
    }
  }

  async status(route: string, response: APIResponse, expected: number): Promise<void> {
    this.seen.add(route);
    if (response.status() !== expected) {
      this.mismatches.push(`${route}: status ${response.status()} expected ${expected}: ${(await response.text()).slice(0, 200)}`);
    }
  }
}

const bearer = (token: string) => ({ Authorization: `Bearer ${token}` });
const metricInfo = { metric: '', label: '', short: '', unit: '', group: '', decimals: 0, standard: '', illustrative: false, note: null, bands: [{ upTo: 0, label: '', level: 0, color: '' }] };

interface Tokens {
  accessToken: string;
  refreshToken: string;
  user: { id: string };
}

async function loginAs(request: APIRequestContext, email: string): Promise<Tokens> {
  const response = await request.post(`${GATEWAY}/api/identity/auth/login`, { data: { email, password: PASSWORD } });
  expect(response.status()).toBe(200);
  return response.json() as Promise<Tokens>;
}

test('all 25 routes answer with the shapes the frontend expects', async ({ request }, testInfo) => {
  test.setTimeout(180_000);
  const c = new Contract();
  const get = (path: string, token?: string) => request.get(`${GATEWAY}${path}`, token ? { headers: bearer(token) } : {});

  // R1-R6, R11: cong khai.
  c.compare('R1 env-regions', await (await get('/api/environmental/regions')).json(), [fx.region]);
  c.compare('R2 env-metrics', await (await get('/api/environmental/metrics')).json(), { groups: [{ id: '', label: '' }], metrics: [metricInfo] });
  c.compare('R3 env-current', await (await get('/api/environmental/regions/hanoi/current')).json(), fx.current);
  c.compare('R4 env-history', await (await get('/api/environmental/regions/hanoi/history?metric=aqi&hours=168')).json(), fx.history);
  c.compare('R5 env-map', await (await get('/api/environmental/map')).json(), [fx.mapEntry]);
  c.compare('R6 env-fires', await (await get('/api/environmental/fires')).json(), fx.fires);
  c.compare('R11 id-alert-rules', await (await get('/api/identity/alert-rules')).json(), [fx.alertRule]);

  // R7-R9, R12.
  const email = uniqueEmail('b16');
  const registered = await request.post(`${GATEWAY}/api/identity/auth/register`, { data: { email, password: PASSWORD, displayName: 'B16' } });
  await c.status('R7 id-register', registered, 201);
  c.compare('R7 id-register', await registered.json(), fx.profile);

  const loginResponse = await request.post(`${GATEWAY}/api/identity/auth/login`, { data: { email, password: PASSWORD } });
  const firstTokens = (await loginResponse.json()) as Tokens;
  c.compare('R8 id-login', firstTokens, fx.tokenResponse);

  const refreshed = await request.post(`${GATEWAY}/api/identity/auth/refresh`, { data: { refreshToken: firstTokens.refreshToken } });
  const tokens = (await refreshed.json()) as Tokens;
  c.compare('R9 id-refresh', tokens, fx.tokenResponse);
  const token = tokens.accessToken;

  c.compare('R12 id-me GET', await (await get('/api/identity/me', token)).json(), fx.profile);
  c.compare('R12 id-me PATCH', await (await request.patch(`${GATEWAY}/api/identity/me`, { headers: bearer(token), data: { displayName: 'B16 Renamed' } })).json(), fx.profile);

  // R14, R15.
  const created = await request.put(`${GATEWAY}/api/identity/me/subscriptions/danang`, { headers: bearer(token), data: {} });
  await c.status('R15 id-subscription PUT', created, 201);
  c.compare('R15 id-subscription PUT', await created.json(), fx.subscriptionAllRules);
  const updated = await request.put(`${GATEWAY}/api/identity/me/subscriptions/danang`, { headers: bearer(token), data: { minSeverity: 'warning', rules: ['aqi-unhealthy'], enabled: true } });
  c.compare('R15 id-subscription PUT rules', await updated.json(), fx.subscriptionWithRules);
  c.compare('R14 id-subscriptions', await (await get('/api/identity/me/subscriptions', token)).json(), [fx.subscriptionWithRules]);

  // R22-R25: can mot thong bao that.
  await new Promise(resolve => setTimeout(resolve, 8_000));
  publishAlert('danang', new Date().toISOString());
  let page: { items: Array<{ id: string }>; nextCursor: string | null } = { items: [], nextCursor: null };
  for (let i = 0; i < 30 && page.items.length === 0; i++) {
    await new Promise(resolve => setTimeout(resolve, 500));
    page = (await (await get('/api/notifications?limit=20', token)).json()) as typeof page;
  }

  expect(page.items.length, 'a real notification must arrive').toBeGreaterThan(0);
  c.compare('R22 notif-list', page, fx.notificationPage);
  c.compare('R23 notif-unread-count', await (await get('/api/notifications/unread-count', token)).json(), fx.unreadCount);
  const read = await request.post(`${GATEWAY}/api/notifications/${page.items[0]!.id}/read`, { headers: bearer(token) });
  c.compare('R24 notif-read', await read.json(), fx.notification);
  c.compare('R25 notif-read-all', await (await request.post(`${GATEWAY}/api/notifications/read-all`, { headers: bearer(token), data: { upTo: page.items[0]!.id } })).json(), fx.markAllRead);

  await c.status('R15 id-subscription DELETE', await request.delete(`${GATEWAY}/api/identity/me/subscriptions/danang`, { headers: bearer(token) }), 204);

  // R16-R21: can admin that.
  const adminEmail = uniqueEmail('b16admin');
  const targetEmail = uniqueEmail('b16target');
  await register(request, adminEmail);
  await register(request, targetEmail);
  grantAdmin(adminEmail);
  try {
    const admin = await loginAs(request, adminEmail);
    const list = await get('/api/identity/admin/users?page=1&pageSize=100', admin.accessToken);
    const body = (await list.json()) as { items: Array<{ id: string; email: string }>; page: number; pageSize: number; total: number };
    c.compare('R18 id-admin-users', body, { items: [fx.adminUser], page: 1, pageSize: 1, total: 1 });
    const target = body.items.find(user => user.email === targetEmail)!;

    const asAdmin = { headers: bearer(admin.accessToken) };
    c.compare('R21 id-admin-role', await (await request.put(`${GATEWAY}/api/identity/admin/users/${target.id}/role`, { ...asAdmin, data: { role: 'developer' } })).json(), fx.adminUser);

    const developer = await loginAs(request, targetEmail);
    const key = await request.post(`${GATEWAY}/api/identity/me/api-keys`, { headers: bearer(developer.accessToken), data: { name: 'b16' } });
    const createdKey = (await key.json()) as { id: string };
    c.compare('R16 id-api-keys POST', createdKey, fx.createdApiKey);
    c.compare('R16 id-api-keys GET', await (await get('/api/identity/me/api-keys', developer.accessToken)).json(), [fx.apiKey]);
    await c.status('R17 id-api-key', await request.delete(`${GATEWAY}/api/identity/me/api-keys/${createdKey.id}`, { headers: bearer(developer.accessToken) }), 204);

    c.compare('R19 id-admin-disable', await (await request.post(`${GATEWAY}/api/identity/admin/users/${target.id}/disable`, { ...asAdmin, data: { reason: 'b16' } })).json(), fx.adminUser);
    c.compare('R20 id-admin-enable', await (await request.post(`${GATEWAY}/api/identity/admin/users/${target.id}/enable`, asAdmin)).json(), fx.adminUser);
  } finally {
    revokeAdmin(adminEmail);
  }

  // R13, R10 cuoi cung: lam het hieu luc token.
  await c.status('R13 id-password', await request.post(`${GATEWAY}/api/identity/me/password`, { headers: bearer(token), data: { currentPassword: PASSWORD, newPassword: `${PASSWORD}-next` } }), 204);
  await c.status('R10 id-logout', await request.post(`${GATEWAY}/api/identity/auth/logout`, { data: { refreshToken: 'ewr_garbage' } }), 204);

  // ProblemDetails.
  const problem = await (await get('/api/environmental/regions/nowhere/current')).json();
  c.compare('ProblemDetails (service)', problem, fx.problems.invalidRegion);
  const gatewayProblem = await (await get('/api/identity/me')).json();
  c.compare('ProblemDetails (gateway)', gatewayProblem, fx.problems.gatewayUnauthorized);

  const ids = new Set([...c.seen].map(route => route.split(' ')[0]).filter(id => /^R\d+$/.test(id!)));
  await testInfo.attach('b16-report', { contentType: 'application/json', body: JSON.stringify({ routes: ids.size, calls: c.seen.size, mismatches: c.mismatches }, null, 2) });
  expect(ids.size).toBe(25);
  expect(c.mismatches).toEqual([]);
});

test('FakeIdentity behaves like the real Identity on rotation and reuse', async ({ request }) => {
  const fake = new FakeIdentity();
  const refreshFake = async (refreshToken: string) => {
    const response = await fake.transport('/api/identity/auth/refresh', { method: 'POST', body: JSON.stringify({ refreshToken }) });
    return { status: response.status, body: (await response.json()) as { type?: string; refreshToken?: string; accessToken?: string } };
  };
  const refreshReal = async (refreshToken: string) => {
    const response = await request.post(`${GATEWAY}/api/identity/auth/refresh`, { data: { refreshToken } });
    return { status: response.status(), body: (await response.json()) as { type?: string; refreshToken?: string; accessToken?: string } };
  };

  const email = uniqueEmail('b16fake');
  await register(request, email);
  const realLogin = await loginAs(request, email);
  const fakeLogin = fake.login();
  expect(new Set(paths(fakeLogin))).toEqual(new Set(paths(realLogin)));

  const realFirst = await refreshReal(realLogin.refreshToken);
  const fakeFirst = await refreshFake(fakeLogin.refreshToken);
  expect([realFirst.status, fakeFirst.status]).toEqual([200, 200]);
  expect(new Set(paths(fakeFirst.body))).toEqual(new Set(paths(realFirst.body)));

  const realReuse = await refreshReal(realLogin.refreshToken);
  const fakeReuse = await refreshFake(fakeLogin.refreshToken);
  expect([realReuse.status, fakeReuse.status]).toEqual([401, 401]);
  expect(fakeReuse.body.type).toBe(realReuse.body.type);

  const realAfter = await refreshReal(realFirst.body.refreshToken!);
  const fakeAfter = await refreshFake(fakeFirst.body.refreshToken!);
  expect([realAfter.status, fakeAfter.status]).toEqual([401, 401]);

  const me = await request.get(`${GATEWAY}/api/identity/me`, { headers: bearer(realFirst.body.accessToken!) });
  expect(me.status()).toBe(401);
  expect(fake.isAccessValid(fakeFirst.body.accessToken!)).toBe(false);
});
