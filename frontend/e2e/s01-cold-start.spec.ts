// Kiem toan a1 (docs/system-test-plan.md §3a). Chay SAU khi stack vua khoi dong nguoi.
// Thoi gian tung service do bang .tmp/st-sampler.mjs vi phai bat dau truoc stack; spec nay kiem a1.2, a1.3, a1.4 va giao dien.
// Chi doc: khong tao tai khoan.
import { expect, test } from '@playwright/test';
import { GATEWAY } from './support';
import { ALL_QUEUES, consumersBound, dbAsync, exitedServices, queues, requireSystemTest } from './st-support';

requireSystemTest();

const EXPECTED_TABLES: Record<string, string[]> = {
  identity_db: ['users', 'subscriptions', 'refresh_tokens', 'login_throttle', 'api_keys'],
  environmental_db: ['readings'],
  alert_db: ['active_alerts', 'alert_events', 'region_readings'],
  notification_db: ['notifications', 'notification_deliveries', 'subscriptions', 'subscription_sync_state'],
};

test('a1: every container runs, the databases exist and the map answers', async ({ page, request }, testInfo) => {
  expect(await exitedServices(), 'a1.2 no container stopped').toEqual([]);

  const databases = await dbAsync('postgres', 'select datname from pg_database');
  for (const [database, tables] of Object.entries(EXPECTED_TABLES)) {
    expect(databases, `a1.3 ${database}`).toContain(database);
    const present = await dbAsync(database, `select tablename from pg_tables where schemaname='public'`);
    expect(present, `a1.3 ${database} tables`).toEqual(expect.arrayContaining(tables));
  }

  expect(await consumersBound(), 'a1.4 consumers on every queue').toBe(true);
  await testInfo.attach('queues', { contentType: 'application/json', body: JSON.stringify((await queues()).filter(q => ALL_QUEUES.includes(q.name))) });

  const map = await request.get(`${GATEWAY}/api/environmental/map`);
  expect(map.status()).toBe(200);
  expect(((await map.json()) as unknown[]).length).toBe(28);
  const rules = await request.get(`${GATEWAY}/api/identity/alert-rules`);
  expect(((await rules.json()) as unknown[]).length).toBe(11);

  await page.goto('/');
  await expect(page.locator('.marker-aqi')).toHaveCount(28, { timeout: 30_000 });
  await expect(page.getByRole('table').getByRole('link')).toHaveCount(28);
});
