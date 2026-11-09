// Buoc 3c, muc 4-5: da tab khi dang xuat / doi nguoi, va IDOR tren giao dien.
// Tieu chi: dang xuat mot tab dua tab kia ve /login; doi nguoi o tab thu hai lam tab cu tai lai, khong lo thong bao cua nguoi truoc; B khong thay du lieu cua A, id cua A ra "not found".
// Du lieu: cac tai khoan e2e-c4*-*@test.invalid, mot subscription, mot canh bao Ha Noi. Don: e2e/README.md.
import { expect, test, type APIRequestContext } from '@playwright/test';
import { GATEWAY, PASSWORD, db, login, publishAlert, readSession, register, signIn, subscribe, uniqueEmail } from './support';

async function userWithNotification(request: APIRequestContext, tag: string): Promise<{ email: string; userId: string; notificationId: string; title: string }> {
  const email = uniqueEmail(tag);
  await register(request, email, 'Person A Secret Name');
  const tokens = await login(request, email);
  await subscribe(request, tokens.accessToken, 'hanoi');
  const userId = tokens.user.id;
  await expect.poll(() => db('notification_db', `select count(*) from subscriptions where user_id='${userId}' and enabled`)[0], { timeout: 30_000, intervals: [200] }).toBe('1');
  publishAlert('hanoi', new Date().toISOString());
  await expect.poll(() => db('notification_db', `select count(*) from notifications where user_id='${userId}'`)[0], { timeout: 30_000, intervals: [200] }).toBe('1');
  const [line] = db('notification_db', `select id, title from notifications where user_id='${userId}'`);
  const [notificationId, title] = line!.split('|');
  return { email, userId, notificationId: notificationId!, title: title! };
}

test('sign-out and a change of account across tabs never show the previous person', async ({ context, request }, testInfo) => {
  const a = await userWithNotification(request, 'c4a');
  const emailB = uniqueEmail('c4b');
  await register(request, emailB, 'Person B');

  const t1 = await context.newPage();
  await signIn(t1, a.email);
  await t1.goto('/notifications');
  const t2 = await context.newPage();
  await t2.goto('/notifications');
  await expect(t1.locator('ul.inbox > li')).toHaveCount(1);
  await expect(t2.locator('ul.inbox > li')).toHaveCount(1);

  await t1.getByRole('button', { name: 'Sign out' }).click();
  await expect(t2).toHaveURL(/\/login/, { timeout: 10_000 });
  await expect.soft(t2.locator('ul.inbox > li')).toHaveCount(0);
  expect.soft(await t2.content(), 'no notification text after sign-out').not.toContain(a.title);

  await signIn(t1, a.email);
  await t1.goto('/notifications');
  await expect(t1.locator('ul.inbox > li')).toHaveCount(1);
  await t1.evaluate(() => {
    (window as unknown as { __old: boolean }).__old = true;
  });

  await t2.goto('/login');
  await signIn(t2, emailB);

  await expect
    .poll(() => t1.evaluate(() => (window as unknown as { __old?: boolean }).__old ?? false), { timeout: 15_000, message: 'the old tab must reload' })
    .toBe(false);
  await expect(t1.getByText('No notifications.')).toBeVisible({ timeout: 15_000 });
  await expect.soft(t1.locator('ul.inbox > li')).toHaveCount(0);
  await expect.soft(t1.locator('span.badge[role="img"]')).toHaveCount(0);
  const content = await t1.content();
  const leftovers = {
    title: content.includes(a.title),
    email: content.includes(a.email),
    name: content.includes('Person A Secret Name'),
    storage: await t1.evaluate(needle => Object.values(localStorage).filter(value => value.includes(needle)).length, a.email),
  };
  await testInfo.attach('account-change', { contentType: 'application/json', body: JSON.stringify(leftovers) });
  expect(leftovers).toEqual({ title: false, email: false, name: false, storage: 0 });
});

test('user B cannot see or touch the notifications of user A', async ({ page, request }, testInfo) => {
  const a = await userWithNotification(request, 'c5a');
  const emailB = uniqueEmail('c5b');
  await register(request, emailB, 'Person B');
  await signIn(page, emailB);

  await page.goto('/notifications');
  await expect(page.getByText('No notifications.')).toBeVisible();
  await expect.soft(page.locator('ul.inbox > li')).toHaveCount(0);
  await page.goto('/subscriptions');
  await expect.soft(page.getByText('You have no subscriptions yet.')).toBeVisible();

  await page.goto(`/notifications/${a.notificationId}`);
  await expect(page.getByRole('heading', { name: 'Page not found' })).toBeVisible();
  expect.soft(await page.content()).not.toContain(a.title);

  const token = (await readSession(page))!.accessToken;
  const direct = await page.evaluate(
    async ({ base, bearer, id }) => {
      const headers = { Authorization: `Bearer ${bearer}`, 'Content-Type': 'application/json' };
      const list = await fetch(`${base}/api/notifications`, { headers });
      const read = await fetch(`${base}/api/notifications/${id}/read`, { method: 'POST', headers });
      const readBody = (await read.json()) as { type: string };
      const unknown = await fetch(`${base}/api/notifications/00000000-0000-4000-8000-000000000000/read`, { method: 'POST', headers });
      const unknownBody = (await unknown.json()) as { type: string };
      const all = await fetch(`${base}/api/notifications/read-all`, { method: 'POST', headers, body: JSON.stringify({ upTo: id }) });
      return { items: ((await list.json()) as { items: unknown[] }).items.length, read: read.status, readType: readBody.type, unknown: unknown.status, unknownType: unknownBody.type, readAll: all.status };
    },
    { base: GATEWAY, bearer: token, id: a.notificationId },
  );
  const stillUnread = db('notification_db', `select count(*) from notifications where id='${a.notificationId}' and read_at is null`)[0];
  await testInfo.attach('idor', { contentType: 'application/json', body: JSON.stringify({ ...direct, stillUnread }) });

  expect.soft(direct.items).toBe(0);
  expect.soft(direct.read).toBe(404);
  expect.soft(direct.readType).toContain('notification-not-found');
  expect.soft(direct.readType, 'same answer as an unknown id').toBe(direct.unknownType);
  expect.soft(direct.readAll).toBe(404);
  expect(stillUnread).toBe('1');
  expect(PASSWORD.length).toBeGreaterThan(0);
});
