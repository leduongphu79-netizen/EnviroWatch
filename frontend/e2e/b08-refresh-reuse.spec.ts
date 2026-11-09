// B8. Dung lai refresh token cu.
// Tieu chi dat: khi refresh token trong trinh duyet da bi xoay o noi khac, lan lam moi tiep theo ket thuc phien: ve man hinh phien ket thuc, khong treo, khong lap.
// Du lieu: mot tai khoan e2e-b8-*@test.invalid. Don: e2e/README.md.
import { expect, test } from '@playwright/test';
import { GATEWAY, countRequests, newSignedInUser, readSession, setTokenLifetime } from './support';

test('a replayed refresh token ends the session cleanly', async ({ context, request }) => {
  const page = await context.newPage();
  await newSignedInUser(page, request, 'b8');
  const { refreshToken } = (await readSession(page))!;

  // Xoay token ngoai trinh duyet: token trong localStorage thanh token cu.
  const rotated = await request.post(`${GATEWAY}/api/identity/auth/refresh`, { data: { refreshToken } });
  expect(rotated.status()).toBe(200);

  await page.goto('/notifications');
  const refreshes = countRequests(context, (url, method) => method === 'POST' && url.endsWith('/auth/refresh'));
  await setTokenLifetime(page, 30);
  await page.reload();

  await expect(page.getByRole('heading', { name: 'Session ended' })).toBeVisible({ timeout: 20_000 });
  expect(await readSession(page)).toBeNull();
  await page.waitForTimeout(3_000);
  expect(refreshes()).toBe(1);
});
