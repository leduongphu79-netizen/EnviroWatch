// B4. Lam moi token khi nhieu tab cung sap het han.
// Tieu chi dat: dung MOT POST /auth/refresh trong toan bo cac tab; khong tab nao bi dang xuat.
// Du lieu: mot tai khoan e2e-b4-*@test.invalid. Don: e2e/README.md.
import { expect, test } from '@playwright/test';
import { countRequests, newSignedInUser, readSession, setTokenLifetime } from './support';

test('three tabs refresh together with exactly one request', async ({ context, request }, testInfo) => {
  const first = await context.newPage();
  await newSignedInUser(first, request, 'b4');
  const pages = [first, await context.newPage(), await context.newPage()];
  await Promise.all(pages.slice(1).map(page => page.goto('/')));

  const refreshes = countRequests(context, (url, method) => method === 'POST' && url.endsWith('/auth/refresh'));
  const before = (await readSession(first))!.refreshToken;
  await setTokenLifetime(first, 30);

  await Promise.all(pages.map(page => page.reload()));
  await expect.poll(refreshes, { timeout: 20_000 }).toBeGreaterThan(0);
  await first.waitForTimeout(3_000);
  await testInfo.attach('refreshes', { contentType: 'application/json', body: JSON.stringify({ refreshes: refreshes() }) });

  expect(refreshes()).toBe(1);
  for (const page of pages) {
    await expect(page.getByRole('button', { name: 'Sign out' })).toBeVisible();
    expect((await readSession(page))!.refreshToken).not.toBe(before);
  }
});
