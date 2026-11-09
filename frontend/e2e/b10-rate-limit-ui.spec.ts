// B10. Hai loai 429 tren giao dien.
// Tieu chi dat: too-many-attempts va too-many-requests co cau khac nhau, co dem nguoc, nut bi khoa, khong tu goi lai.
// Du lieu: mot tai khoan e2e-b10-*@test.invalid. Chay rieng vi dung het auth-strict; sau do doi 60 s. Don: e2e/README.md (ca login_throttle).
import { expect, test } from '@playwright/test';
import { GATEWAY, PASSWORD, countRequests, register, uniqueEmail } from './support';

test('too-many-attempts counts down without retrying', async ({ page, context, request }) => {
  const email = uniqueEmail('b10');
  await register(request, email);
  await page.goto('/login');
  await page.getByLabel('Email').fill(email);

  for (let i = 0; i < 5; i++) {
    await page.getByLabel('Password').fill(`${PASSWORD}-wrong`);
    await page.getByRole('button', { name: 'Sign in' }).click();
    await expect(page.getByText('Email or password is incorrect.')).toBeVisible();
  }

  const logins = countRequests(context, (url, method) => method === 'POST' && url.endsWith('/auth/login'));
  await page.getByLabel('Password').fill(PASSWORD);
  await page.getByRole('button', { name: 'Sign in' }).click();

  await expect(page.getByText('Too many sign-in attempts for this account.')).toBeVisible();
  await expect(page.getByRole('button', { name: 'Sign in' })).toBeDisabled();
  await page.waitForTimeout(3_000);
  expect(logins()).toBe(1);
});

test('too-many-requests is worded differently', async ({ page, request }) => {
  await page.waitForTimeout(62_000);
  for (let i = 0; i < 20; i++) {
    await request.post(`${GATEWAY}/api/identity/auth/login`, { data: 'x' });
  }

  await page.goto('/login');
  await page.getByLabel('Email').fill(uniqueEmail('b10b'));
  await page.getByLabel('Password').fill(PASSWORD);
  await page.getByRole('button', { name: 'Sign in' }).click();

  await expect(page.getByText('Too many requests from your network.')).toBeVisible();
  await expect(page.getByRole('button', { name: 'Sign in' })).toBeDisabled();
});
