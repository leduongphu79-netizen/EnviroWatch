// B13. Tile OpenStreetMap.
// Tieu chi dat: co tile tra 200 tu tile.openstreetmap.org; request co Referer; ghi cong hien thi.
// Du lieu: khong can tai khoan. Can Internet. Neu OSM tu choi Referer tu localhost thi ghi lai, khong sua Referrer-Policy thanh gia tri khac da chot.
import { expect, test } from '@playwright/test';

test('map tiles load with a Referer and attribution', async ({ page }, testInfo) => {
  const referers: string[] = [];
  const statuses: number[] = [];
  page.on('response', async response => {
    if (response.url().startsWith('https://tile.openstreetmap.org/')) {
      statuses.push(response.status());
      referers.push((await response.request().allHeaders())['referer'] ?? '');
    }
  });

  await page.goto('/');
  await expect(page.locator('.leaflet-control-attribution')).toContainText('OpenStreetMap', { timeout: 15_000 });
  await expect.poll(() => statuses.length, { timeout: 15_000 }).toBeGreaterThan(0);

  await page.waitForTimeout(3_000);
  await testInfo.attach('tiles', { contentType: 'application/json', body: JSON.stringify({ responses: statuses.length, ok: statuses.filter(status => status === 200).length, referers: [...new Set(referers)] }) });
  expect(statuses.some(status => status === 200)).toBe(true);
  expect(referers.every(referer => referer.startsWith('http://localhost:5173'))).toBe(true);
});
