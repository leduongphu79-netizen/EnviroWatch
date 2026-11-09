// B9. Dang xuat da tab, doi tai khoan giua cac tab.
// Tieu chi dat: dang xuat o tab A dua tab B dang o trang can dang nhap ve /login; dang nhap tai khoan khac o tab A lam tab B tai lai va hien nguoi moi.
// Du lieu: hai tai khoan e2e-b9-*@test.invalid. Don: e2e/README.md.
import { expect, test } from '@playwright/test';
import { newSignedInUser, register, signIn, uniqueEmail } from './support';

test('signing out in one tab reaches the others', async ({ context, request }) => {
  const a = await context.newPage();
  await newSignedInUser(a, request, 'b9a');
  const b = await context.newPage();
  await b.goto('/account');
  await expect(b.getByRole('heading', { name: 'Account' })).toBeVisible();

  await a.getByRole('button', { name: 'Sign out' }).click();

  await expect(b).toHaveURL(/\/login/, { timeout: 10_000 });
});

test('a different user signing in reloads the other tabs', async ({ context, request }) => {
  const a = await context.newPage();
  await newSignedInUser(a, request, 'b9b');
  const b = await context.newPage();
  await b.goto('/');
  await expect(b.getByRole('button', { name: 'Sign out' })).toBeVisible();

  const email = uniqueEmail('b9c');
  await register(request, email, 'Second Person');
  // Khong dang xuat truoc: chinh viec doi nguoi moi kich hoat tai lai o tab kia (§4.5).
  await signIn(a, email);

  await expect(b.getByText('Second Person')).toBeVisible({ timeout: 10_000 });
});
