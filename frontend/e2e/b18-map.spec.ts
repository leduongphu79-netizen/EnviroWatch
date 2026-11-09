// B18. Leaflet co bo cuc that.
// Tieu chi dat: container cao > 0; 28 marker; marker focus duoc va Enter mo popup; danh sach xep hang co 28 lien ket.
// Du lieu: khong tao tai khoan; dung du lieu Environmental da co.
import { expect, test } from '@playwright/test';

test('the map has layout, 28 markers, keyboard access and a full list', async ({ page }, testInfo) => {
  await page.goto('/');
  await expect(page.locator('.marker-aqi').first()).toBeVisible({ timeout: 15_000 });

  const box = await page.locator('.region-map').boundingBox();
  const markers = await page.locator('.marker-aqi').count();
  const links = await page.getByRole('table').getByRole('link').count();
  await testInfo.attach('map', { contentType: 'application/json', body: JSON.stringify({ box, markers, links }, null, 2) });

  expect(box!.width).toBeGreaterThan(0);
  expect(box!.height).toBeGreaterThan(0);
  expect(markers).toBe(28);
  expect(links).toBe(28);

  const marker = page.locator('.leaflet-marker-icon').first();
  await marker.focus();
  await expect(marker).toBeFocused();
  await page.keyboard.press('Enter');

  await expect(page.locator('.map-popup').first()).toBeVisible();
});

test('layers toggle and report their state', async ({ page }) => {
  await page.goto('/');
  await expect(page.locator('.marker-aqi').first()).toBeVisible({ timeout: 15_000 });
  await expect(page.locator('.wind-arrow')).toHaveCount(0);

  const wind = page.getByRole('button', { name: 'Wind direction (simulated)' });
  await wind.click();

  await expect(wind).toHaveAttribute('aria-pressed', 'true');
  await expect(page.locator('.wind-arrow')).toHaveCount(28);
});
