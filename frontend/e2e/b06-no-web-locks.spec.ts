// B6. Phuong an du phong khi khong co Web Locks (lease trong localStorage).
// Tieu chi dat: luong thuong van chay: dang nhap, lam moi, khong bi dang xuat; ban ghi ew.refresh.lease duoc don.
// Du lieu: mot tai khoan e2e-b6-*@test.invalid. Don: e2e/README.md.
// Mot tab: phuong an nay giam chu khong loai bo duoc dua giua nhieu tab (§4.2), nen khong kiem da tab o day.
import { expect, test } from '@playwright/test';
import { countRequests, newSignedInUser, readSession, setTokenLifetime } from './support';

test('the lease fallback works in the ordinary flow', async ({ context, request }) => {
  await context.addInitScript(() => {
    Object.defineProperty(navigator, 'locks', { configurable: true, value: undefined });
  });
  const page = await context.newPage();
  await newSignedInUser(page, request, 'b6');
  expect(await page.evaluate(() => navigator.locks === undefined)).toBe(true);

  const refreshes = countRequests(context, (url, method) => method === 'POST' && url.endsWith('/auth/refresh'));
  const before = (await readSession(page))!.refreshToken;
  await setTokenLifetime(page, 30);
  await page.reload();

  await expect.poll(refreshes, { timeout: 20_000 }).toBe(1);
  await expect.poll(async () => (await readSession(page))?.refreshToken).not.toBe(before);
  await expect(page.getByRole('button', { name: 'Sign out' })).toBeVisible();
  await expect.poll(() => page.evaluate(() => localStorage.getItem('ew.refresh.lease'))).toBeNull();
});
