// Buoc 3c: thong bao den trong khoang giua luc tai trang hop thu (full load) va lan tham do dau tien.
// Tieu chi cua 3c: thong bao moi den khi dang mo thi hien nut "N new notifications - Refresh".
// Hoi quy cho loi o frontend-design §17.5: hop thu lay so chua doc song song voi danh sach lam moc, lan tham do dau so voi moc.
// Du lieu: mot tai khoan e2e-c3-*@test.invalid, hai canh bao Ha Noi. Don: e2e/README.md.
import { expect, test } from '@playwright/test';
import { db, login, publishAlert, register, signIn, subscribe, uniqueEmail } from './support';

test('a notification arriving before the first poll after a page load still offers Refresh', async ({ page, request }, testInfo) => {
  test.setTimeout(240_000);
  const email = uniqueEmail('c3');
  await register(request, email);
  const tokens = await login(request, email);
  await subscribe(request, tokens.accessToken, 'hanoi');
  const userId = tokens.user.id;
  await expect.poll(() => db('notification_db', `select count(*) from subscriptions where user_id='${userId}' and enabled`)[0], { timeout: 30_000, intervals: [200] }).toBe('1');
  const rowCount = () => db('notification_db', `select count(*) from notifications where user_id='${userId}'`)[0];
  publishAlert('hanoi', new Date().toISOString());
  await expect.poll(rowCount, { timeout: 30_000, intervals: [200] }).toBe('1');

  await signIn(page, email);
  await expect(page.locator('span.badge[role="img"]')).toHaveText('1', { timeout: 75_000 });

  const polls = { n: 0 };
  await page.route('**/api/notifications/unread-count', route => {
    if (route.request().method() === 'GET') {
      polls.n++;
    }

    return route.continue();
  });
  await page.goto('/notifications');
  await expect(page.locator('ul.inbox > li')).toHaveCount(1);
  const pollsRightAfterLoad = polls.n;

  publishAlert('hanoi', new Date(Date.now() + 1000).toISOString());
  await expect.poll(rowCount, { timeout: 30_000, intervals: [200] }).toBe('2');
  await expect.poll(() => polls.n, { timeout: 75_000 }).toBeGreaterThan(pollsRightAfterLoad);
  await page.waitForTimeout(1_500);

  const badge = await page.locator('span.badge[role="img"]').textContent();
  const buttons = await page.locator('.new-items[aria-live="polite"]').getByRole('button').count();
  const rows = await page.locator('ul.inbox > li').count();
  await testInfo.attach('gap', { contentType: 'application/json', body: JSON.stringify({ pollsRightAfterLoad, pollsAfter: polls.n, badge, buttons, rows, dbRows: rowCount() }) });

  expect(buttons, 'the list is stale and nothing offers a refresh').toBe(1);
});
