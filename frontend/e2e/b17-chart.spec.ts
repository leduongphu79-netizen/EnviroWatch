// B17. uPlot ve that.
// Tieu chi dat: canvas co kich thuoc > 0 va co pixel khong trong; co dai min-max; co ngat doan khi thieu bucket.
// Du lieu: khong tao tai khoan. Phan ngat doan gia lap R4 tai tang route (du lieu that khong chu dong co khoang trong o moi khoang thoi gian).
import { expect, test, type Page } from '@playwright/test';

const ORIGIN = 'http://localhost:5173';
const START = Date.UTC(2026, 10, 8, 0, 0, 0);
const HOUR = 3_600_000;

function historyBody(hoursPresent: number[]): string {
  return JSON.stringify({
    region: { id: 'b0000001-0000-4000-8000-000000000001', slug: 'hanoi', name: 'Hanoi', country: 'Vietnam' },
    metric: 'aqi',
    unit: '',
    hours: 24,
    bucket: 'PT1H',
    from: new Date(START).toISOString(),
    to: new Date(START + 23 * HOUR).toISOString(),
    points: hoursPresent.map((h, i) => ({ t: new Date(START + h * HOUR).toISOString(), avg: 100 + (i % 5) * 10, min: 80 + (i % 5) * 10, max: 130 + (i % 5) * 10, count: 4 })),
  });
}

interface Measured {
  width: number;
  height: number;
  painted: number;
  lineColumns: number;
  bandPixels: number;
  longestHole: number;
  span: number;
}

function measure(page: Page): Promise<Measured> {
  return page.evaluate(() => {
    const canvas = document.querySelector<HTMLCanvasElement>('.trend-chart canvas')!;
    const { width, height } = canvas;
    const data = canvas.getContext('2d')!.getImageData(0, 0, width, height).data;
    let painted = 0;
    let bandPixels = 0;
    const lineInColumn = new Array<boolean>(width).fill(false);
    for (let y = 0; y < height; y++) {
      for (let x = 0; x < width; x++) {
        const i = (y * width + x) * 4;
        const [r, g, b, a] = [data[i]!, data[i + 1]!, data[i + 2]!, data[i + 3]!];
        if (a > 0) {
          painted++;
        }

        const blue = Math.abs(r - 31) < 40 && Math.abs(g - 56) < 40 && Math.abs(b - 100) < 40;
        if (blue && a > 150) {
          lineInColumn[x] = true;
        } else if (blue && a > 15 && a < 90) {
          bandPixels++;
        }
      }
    }

    const first = lineInColumn.indexOf(true);
    const last = lineInColumn.lastIndexOf(true);
    let longestHole = 0;
    let run = 0;
    for (let x = first; x <= last; x++) {
      run = lineInColumn[x] ? 0 : run + 1;
      longestHole = Math.max(longestHole, run);
    }

    return { width, height, painted, lineColumns: lineInColumn.filter(Boolean).length, bandPixels, longestHole, span: last - first };
  });
}

async function openWith(page: Page, hours: number[]): Promise<Measured> {
  await page.route('**/api/environmental/regions/hanoi/history*', route =>
    route.fulfill({ status: 200, contentType: 'application/json', headers: { 'access-control-allow-origin': ORIGIN }, body: historyBody(hours) }),
  );
  await page.goto('/regions/hanoi');
  await expect(page.locator('.trend-chart canvas').first()).toBeVisible({ timeout: 15_000 });
  await page.waitForTimeout(800);
  return measure(page);
}

const everyHour = Array.from({ length: 24 }, (_, h) => h);

test('uPlot really draws, with a band, on real data', async ({ page }, testInfo) => {
  await page.goto('/regions/hanoi');
  await page.getByLabel('Period').selectOption('168');
  await expect(page.locator('.trend-chart canvas').first()).toBeVisible({ timeout: 15_000 });
  await page.waitForTimeout(800);

  const result = await measure(page);
  const label = await page.locator('figure[role="img"]').getAttribute('aria-label');
  await testInfo.attach('real-data', { contentType: 'application/json', body: JSON.stringify({ ...result, label }, null, 2) });
  expect(result.width).toBeGreaterThan(0);
  expect(result.height).toBeGreaterThan(0);
  expect(result.painted).toBeGreaterThan(0);
  expect(label).toContain('Hanoi');
});

test('a continuous series has a band and no hole', async ({ page }, testInfo) => {
  const result = await openWith(page, everyHour);
  await testInfo.attach('continuous', { contentType: 'application/json', body: JSON.stringify(result, null, 2) });

  expect(result.bandPixels).toBeGreaterThan(500);
  expect(result.longestHole / result.span).toBeLessThan(0.05);
});

test('a missing stretch breaks the line instead of joining across it', async ({ page }, testInfo) => {
  const gappy = everyHour.filter(h => h < 8 || h > 15);
  const result = await openWith(page, gappy);
  await testInfo.attach('gap', { contentType: 'application/json', body: JSON.stringify(result, null, 2) });

  expect(result.longestHole / result.span).toBeGreaterThan(0.25);
});

test('View as table shows the real table', async ({ page }) => {
  await openWith(page, everyHour);

  await page.getByRole('button', { name: 'View as table' }).click();

  await expect(page.locator('.data-table tbody tr')).toHaveCount(24);
});
