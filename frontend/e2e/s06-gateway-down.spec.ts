// Kiem toan d3 (docs/system-test-plan.md §3d): dung gateway trong luc nguoi dung dang dang nhap. Edge va Chrome.
// Tieu chi: bao loi mang dung, KHONG dang xuat. Du lieu: tai khoan e2e-s6-*@test.invalid, vung Nha Trang.
import { expect, test } from '@playwright/test';
import { SESSION_KEY, signIn } from './support';
import { activeAlerts, clearScenario, newSubscriber, notificationCount, requireSystemTest, setScenario, stack, waitHealthy } from './st-support';

requireSystemTest();

const MESSAGE = 'Could not reach the server. Check your connection and try again.';

test('d3: with the gateway down the page reports it and the session survives', async ({ page, request }, testInfo) => {
  test.setTimeout(600_000);
  const user = await newSubscriber(request, 's6', ['nhatrang']);
  await setScenario('nhatrang');
  await expect.poll(() => notificationCount(user.user.id), { timeout: 90_000 }).toBe(2);

  let refreshes = 0;
  let polls = 0;
  page.on('request', r => {
    if (r.url().endsWith('/api/identity/auth/refresh')) {
      refreshes++;
    }

    if (r.url().endsWith('/api/notifications/unread-count')) {
      polls++;
    }
  });

  await signIn(page, user.email);
  await page.goto('/notifications');
  const badge = page.locator('span.badge[role="img"]');
  await expect(badge).toHaveText('2', { timeout: 75_000 });
  const session = () => page.evaluate(key => localStorage.getItem(key), SESSION_KEY);
  const before = await session();
  const refreshesBefore = refreshes;

  await stack(['stop', 'gateway']);
  try {
    await page.getByLabel('Unread only').check();
    await expect.soft(page.locator('[role="alert"]'), 'd3.1 message').toContainText(MESSAGE, { timeout: 15_000 });

    await page.waitForTimeout(75_000);
    expect.soft(new URL(page.url()).pathname, 'd3.2 still on the page').toBe('/notifications');
    expect.soft(await session(), 'd3.2 session kept').toBe(before);
    await expect.soft(badge, 'd3.3 badge kept').toHaveText('2');
  } finally {
    await stack(['start', 'gateway']);
  }

  await waitHealthy('gateway');
  const pollsAfterStart = polls;
  await page.getByLabel('Unread only').uncheck();
  await expect.soft(page.locator('ul.inbox > li'), 'd3.4 list works again').toHaveCount(2, { timeout: 15_000 });
  await expect.soft(page.locator('[role="alert"]'), 'd3.4 message cleared').toHaveCount(0);
  await expect.poll(() => polls, { timeout: 75_000, message: 'd3.4 polling resumes' }).toBeGreaterThan(pollsAfterStart);
  expect.soft(refreshes - refreshesBefore, 'd3.4 no needless refresh').toBe(0);
  await testInfo.attach('gateway', { contentType: 'application/json', body: JSON.stringify({ refreshes: refreshes - refreshesBefore, polls }) });

  await clearScenario();
  await expect.poll(() => activeAlerts('nhatrang'), { timeout: 60_000 }).toBe(0);
});
