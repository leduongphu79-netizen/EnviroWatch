// B7. Token het han that.
// Tieu chi dat: sau khi token 1 phut het han (+ 30 s skew), mot thao tac can dang nhap van thanh cong sau dung mot lan lam moi.
// Du lieu: mot tai khoan e2e-b7-*@test.invalid. Don: e2e/README.md.
// Can Identity tam Jwt__AccessTokenLifetime=00:01:30 va E2E_SHORT_TOKEN=1. Spec bi bo qua neu khong co.
// Thoi han phai lon hon PROACTIVE_WINDOW_MS (60 s): voi 00:01:00 moi request deu lam moi, xem frontend-design §16.
import { expect, test } from '@playwright/test';
import { countRequests, newSignedInUser, setHidden } from './support';

test('an expired access token is refreshed once and the action succeeds', async ({ context, request }, testInfo) => {
  test.skip(process.env['E2E_SHORT_TOKEN'] !== '1', 'Needs Identity with a one minute access token');

  const page = await context.newPage();
  await newSignedInUser(page, request, 'b7');
  await page.goto('/account');
  await expect(page.getByRole('heading', { name: 'Profile' })).toBeVisible();

  // An tab de poller khong tu lam moi; token phai het han trong im lang.
  await setHidden(page, true);
  await page.waitForTimeout(95_000);
  const refreshes = countRequests(context, (url, method) => method === 'POST' && url.endsWith('/auth/refresh'));

  await setHidden(page, false);
  await page.getByLabel('Display name').fill('E2E After Expiry');
  await page.getByRole('button', { name: 'Save name' }).click();

  await expect(page.getByText('Saved.')).toBeVisible();
  await testInfo.attach('refreshes', { contentType: 'application/json', body: JSON.stringify({ refreshes: refreshes() }) });
  expect(refreshes()).toBeLessThanOrEqual(1);
  expect(page.url()).toContain('/account');
});
