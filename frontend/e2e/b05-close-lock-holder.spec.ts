// B5. Dong tab dang giu khoa ew-refresh.
// Tieu chi dat: tab con lai van lam moi duoc va khong bi dang xuat.
// Du lieu: mot tai khoan e2e-b5-*@test.invalid. Don: e2e/README.md.
// Giu request o tang route de no CHUA toi server khi tab bi dong: neu server da xoay token thi mat phan hoi se ket thuc phien (gioi han da biet, §4.4).
import { expect, test } from '@playwright/test';
import { newSignedInUser, readSession, setTokenLifetime } from './support';

test('the other tab still refreshes after the lock holder closes', async ({ context, request }) => {
  const holder = await context.newPage();
  await newSignedInUser(holder, request, 'b5');
  const other = await context.newPage();
  await other.goto('/');
  const before = (await readSession(holder))!.refreshToken;

  let held = true;
  await holder.route('**/api/identity/auth/refresh', async route => {
    if (held) {
      await new Promise(resolve => setTimeout(resolve, 60_000));
    }

    await route.continue();
  });

  await setTokenLifetime(holder, 30);
  await holder.reload();
  await holder.waitForTimeout(1_000);
  held = false;
  await holder.close();

  await other.reload();
  await expect.poll(async () => (await readSession(other))?.refreshToken, { timeout: 30_000 }).not.toBe(before);
  await expect(other.getByRole('button', { name: 'Sign out' })).toBeVisible();
});
