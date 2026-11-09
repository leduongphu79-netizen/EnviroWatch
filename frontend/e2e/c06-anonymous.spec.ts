// Buoc 3c, muc 6-7: nguoi chua dang nhap, ban phim hoan chinh, hieu nang tai trang.
// Hieu nang khong co tieu chi, chi bao so. Du lieu: khong tao tai khoan.
import { expect, test, type Page } from '@playwright/test';

interface Walk {
  stops: number;
  markers: number;
  tableLinks: number;
  showButtons: number;
  repeatsBeforeEnd: number;
  ended: string;
}

/** Nhan Tab den khi roi tai lieu hoac quay lai phan tu dau. Lap lai giua duong tuc la ket focus. */
async function tabThrough(page: Page, max: number): Promise<Walk> {
  const seen = new Map<number, string>();
  let first = 0;
  let repeatsBeforeEnd = 0;
  let previous = 0;
  let ended = 'max';
  for (let i = 0; i < max; i++) {
    await page.keyboard.press('Tab');
    const stop = await page.evaluate(() => {
      const element = document.activeElement;
      if (element === null || element === document.body) {
        return null;
      }

      const holder = window as unknown as { __ids?: WeakMap<Element, number>; __next?: number };
      holder.__ids ??= new WeakMap();
      if (!holder.__ids.has(element)) {
        holder.__next = (holder.__next ?? 0) + 1;
        holder.__ids.set(element, holder.__next);
      }

      const kind = element.classList.contains('leaflet-marker-icon') ? 'marker' : element.closest('table') && element.tagName === 'A' ? 'tableLink' : /^Show .* on the map$/.test(element.getAttribute('aria-label') ?? '') ? 'show' : element.tagName;
      return { id: holder.__ids.get(element)!, kind };
    });
    if (stop === null) {
      ended = 'left the document';
      break;
    }

    if (first === 0) {
      first = stop.id;
    } else if (stop.id === first) {
      ended = 'wrapped to the first element';
      break;
    }

    if (seen.has(stop.id) || stop.id === previous) {
      repeatsBeforeEnd++;
    }

    seen.set(stop.id, stop.kind);
    previous = stop.id;
  }

  const kinds = [...seen.values()];
  return { stops: seen.size, markers: kinds.filter(k => k === 'marker').length, tableLinks: kinds.filter(k => k === 'tableLink').length, showButtons: kinds.filter(k => k === 'show').length, repeatsBeforeEnd, ended };
}

test('an anonymous visitor uses the map and a region, with the keyboard alone', async ({ page }, testInfo) => {
  test.setTimeout(180_000);
  await page.goto('/');
  await expect(page.locator('.marker-aqi').first()).toBeVisible({ timeout: 15_000 });
  await expect.soft(page.getByRole('button', { name: 'Sign out' })).toHaveCount(0);
  await expect.soft(page.locator('.marker-aqi')).toHaveCount(28);
  await expect.soft(page.getByRole('table').getByRole('link')).toHaveCount(28);

  const walkMap = await tabThrough(page, 200);
  expect.soft(walkMap.repeatsBeforeEnd, 'no focus trap on the map page').toBe(0);
  expect.soft(walkMap.markers).toBe(28);
  expect.soft(walkMap.tableLinks).toBe(28);

  await page.goto('/');
  await expect(page.getByRole('table').getByRole('link').first()).toBeVisible();
  const link = page.getByRole('table').getByRole('link', { name: 'Hanoi' });
  await link.focus();
  await page.keyboard.press('Enter');
  await expect(page.getByRole('heading', { name: 'Hanoi', level: 1 })).toBeFocused();

  const period = page.getByLabel('Period');
  await period.focus();
  await page.keyboard.press('End');
  await expect.soft(period).toHaveValue('720');
  await page.keyboard.press('ArrowUp');
  await expect.soft(period).toHaveValue('168');
  await expect(page.locator('.trend-chart canvas').first()).toBeVisible({ timeout: 15_000 });
  await page.waitForTimeout(800);
  const painted = await page.evaluate(() => {
    const canvas = document.querySelector<HTMLCanvasElement>('.trend-chart canvas')!;
    const data = canvas.getContext('2d')!.getImageData(0, 0, canvas.width, canvas.height).data;
    let count = 0;
    for (let i = 3; i < data.length; i += 4) {
      count += data[i]! > 0 ? 1 : 0;
    }

    return { width: canvas.width, height: canvas.height, painted: count };
  });
  expect.soft(painted.painted).toBeGreaterThan(0);

  const toggle = page.getByRole('button', { name: 'View as table' });
  await toggle.focus();
  await page.keyboard.press('Enter');
  await expect.soft(page.getByRole('button', { name: 'Hide table' })).toHaveAttribute('aria-expanded', 'true');
  const tableRows = await page.locator('.data-table tbody tr').count();
  expect.soft(tableRows).toBeGreaterThan(0);

  await page.locator('main h1').focus();
  const walkRegion = await tabThrough(page, 120);
  expect.soft(walkRegion.repeatsBeforeEnd, 'no focus trap on the region page').toBe(0);

  await testInfo.attach('anonymous', { contentType: 'application/json', body: JSON.stringify({ walkMap, walkRegion, painted, tableRows }) });
});

test('initial page load with an empty cache', async ({ browser }, testInfo) => {
  test.setTimeout(180_000);
  const samples: Array<Record<string, number>> = [];
  for (let i = 0; i < 5; i++) {
    const context = await browser.newContext({ baseURL: 'http://localhost:5173' });
    const page = await context.newPage();
    await page.goto('/', { waitUntil: 'load' });
    await expect(page.locator('.marker-aqi').first()).toBeVisible({ timeout: 15_000 });
    samples.push(
      await page.evaluate(html => {
        const navigation = performance.getEntriesByType('navigation')[0] as PerformanceNavigationTiming;
        const initial = new Set([...html.matchAll(/(?:src|href)="(\/assets\/[^"]+\.js)"/g)].map(match => new URL(match[1]!, location.origin).href));
        const scripts = performance.getEntriesByType('resource').filter(entry => entry.name.endsWith('.js') && entry.name.startsWith(location.origin)) as PerformanceResourceTiming[];
        const sum = (list: PerformanceResourceTiming[], read: (e: PerformanceResourceTiming) => number) => list.reduce((total, entry) => total + read(entry), 0);
        const first = scripts.filter(entry => initial.has(entry.name));
        return {
          domContentLoaded: navigation.domContentLoadedEventEnd,
          load: navigation.loadEventEnd,
          initialFiles: first.length,
          initialEncoded: sum(first, e => e.encodedBodySize),
          initialDecoded: sum(first, e => e.decodedBodySize),
          allJsFiles: scripts.length,
          allJsEncoded: sum(scripts, e => e.encodedBodySize),
          allJsDecoded: sum(scripts, e => e.decodedBodySize),
        };
      }, await (await context.request.get('/')).text()),
    );
    await context.close();
  }

  await testInfo.attach('performance', { contentType: 'application/json', body: JSON.stringify(samples) });
  expect(samples).toHaveLength(5);
});
