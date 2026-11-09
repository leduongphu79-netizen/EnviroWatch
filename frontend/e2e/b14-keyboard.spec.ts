// B14. Chi dung ban phim qua cac man hinh chinh.
// Tieu chi dat: Tab dau tien la skip link va dua focus vao main; dang nhap bang ban phim; vao vung tu danh sach, focus nam o h1; khong ket focus.
// Du lieu: mot tai khoan e2e-b14-*@test.invalid. Don: e2e/README.md.
import { expect, test } from '@playwright/test';
import { PASSWORD, register, uniqueEmail } from './support';

test('the main flow works with the keyboard alone', async ({ page, request }) => {
  const email = uniqueEmail('b14');
  await register(request, email);

  await page.goto('/');
  await page.keyboard.press('Tab');
  await expect(page.getByRole('link', { name: 'Skip to content' })).toBeFocused();
  await page.keyboard.press('Enter');
  await expect(page.locator('main')).toBeFocused();

  await page.goto('/login');
  await page.getByLabel('Email').focus();
  await page.keyboard.type(email);
  await page.keyboard.press('Tab');
  await page.keyboard.type(PASSWORD);
  await page.keyboard.press('Enter');
  await expect(page.getByRole('button', { name: 'Sign out' })).toBeVisible();

  await page.goto('/');
  const link = page.getByRole('table').getByRole('link').first();
  await expect(link).toBeVisible();
  const name = await link.textContent();
  await link.focus();
  await page.keyboard.press('Enter');

  await expect(page.getByRole('heading', { name: name!, level: 1 })).toBeFocused();

  // Khong ket focus: nhan Tab nhieu lan van di chuyen.
  const visited = new Set<string>();
  for (let i = 0; i < 20; i++) {
    await page.keyboard.press('Tab');
    visited.add(await page.evaluate(() => document.activeElement?.outerHTML.slice(0, 80) ?? ''));
  }

  expect(visited.size).toBeGreaterThan(3);
});
