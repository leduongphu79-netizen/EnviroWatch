// Kiem toan c (docs/system-test-plan.md §3c): ban do va chi tiet vung hien du lieu cua chinh Ingestion. Sau it nhat 2 chu ky, kich ban da tat.
// Chi doc: khong tao tai khoan.
import { expect, test, type ConsoleMessage } from '@playwright/test';
import { GATEWAY } from './support';
import { dbAsync, requireSystemTest } from './st-support';

requireSystemTest();

interface MapRow {
  id: string;
  slug: string;
}

interface Current {
  metric: string;
  value: number | null;
  display: string | null;
  unit: string;
  recordedAt: string | null;
  source: string | null;
  stale: boolean | null;
}

const epoch = (text: string) => new Date(text.replace(' ', 'T').replace(/\+00$/, 'Z')).getTime();

test('c: 28 regions and 13 metrics agree across API, both databases and the pages', async ({ page, request }, testInfo) => {
  test.setTimeout(600_000);
  const violations: string[] = [];
  page.on('console', (message: ConsoleMessage) => {
    if (message.text().includes('Content Security Policy')) {
      violations.push(message.text());
    }
  });

  const rows = (await (await request.get(`${GATEWAY}/api/environmental/map`)).json()) as MapRow[];
  expect(rows, 'c1 regions').toHaveLength(28);
  const decimals = new Map(((await (await request.get(`${GATEWAY}/api/environmental/metrics`)).json()) as { metrics: Array<{ metric: string; decimals: number }> }).metrics.map(m => [m.metric, m.decimals]));

  // Chu ky moi co the chen giua hai lan doc: doc lai toi khi hai database va API cung mot moc.
  let compared = { api: 0, alert: 0 };
  await expect
    .poll(
      async () => {
        const env = new Map((await dbAsync('environmental_db', `select region_id, metric, value, recorded_at from readings r where recorded_at = (select max(recorded_at) from readings where region_id=r.region_id and metric=r.metric)`)).map(line => {
          const [region, metric, value, at] = line.split('|');
          return [`${region}/${metric}`, { value: Number(value), at: epoch(at!) }] as const;
        }));
        const alert = (await dbAsync('alert_db', 'select region_id, metric, value, recorded_at from region_readings')).map(line => line.split('|'));
        let alertOk = 0;
        for (const [region, metric, value, at] of alert) {
          const row = env.get(`${region}/${metric}`);
          if (row && row.value === Number(value) && row.at === epoch(at!)) {
            alertOk++;
          }
        }

        let apiOk = 0;
        for (const row of rows) {
          const metrics = ((await (await request.get(`${GATEWAY}/api/environmental/regions/${row.slug}/current`)).json()) as { metrics: Current[] }).metrics;
          for (const m of metrics) {
            const db = env.get(`${row.id}/${m.metric}`);
            const tolerance = 0.51 * 10 ** -(decimals.get(m.metric) ?? 0);
            if (db && m.value !== null && m.stale === false && m.source === 'simulated' && Math.abs(db.value - m.value) <= tolerance && db.at === new Date(m.recordedAt!).getTime()) {
              apiOk++;
            }
          }
        }

        compared = { api: apiOk, alert: alertOk };
        return apiOk + alertOk;
      },
      { timeout: 120_000, intervals: [2000], message: 'c1 + c2: 364 / 364 on both sides' },
    )
    .toBe(728);
  await testInfo.attach('compared', { contentType: 'application/json', body: JSON.stringify(compared) });

  await page.goto('/');
  await expect.soft(page.locator('.marker-aqi'), 'c3 markers').toHaveCount(28, { timeout: 30_000 });
  await expect.soft(page.getByRole('table').getByRole('link'), 'c3 links').toHaveCount(28);

  const roundingDiffs: string[] = [];
  for (const row of rows) {
    const response = page.waitForResponse(r => r.url().endsWith(`/regions/${row.slug}/current`));
    await page.goto(`/regions/${row.slug}`);
    const metrics = ((await (await response).json()) as { metrics: Current[] }).metrics;
    const cards = page.locator('article.card');
    await expect.soft(cards, `c4 ${row.slug} cards`).toHaveCount(13);
    const shown = await cards.evaluateAll(list => list.map(card => [card.querySelector('h3')!.textContent!.trim(), card.querySelector('.value')!.textContent!.replace(/\s+/g, '')] as const));
    expect.soft(shown.length, `c4 ${row.slug}`).toBe(metrics.length);
    for (const m of metrics) {
      const expected = `${m.display}${m.unit}`.replace(/\s+/g, '');
      expect.soft(shown.some(([, text]) => text === expected), `c4 ${row.slug} ${m.metric} shows ${expected}`).toBe(true);
      // Tieu chi §3c la so chu so le. Chieu lam tron o diem giua (.NET "F1" khac toFixed cua JS) ghi rieng vao ket qua, xem plan §5.12.
      const places = decimals.get(m.metric) ?? 0;
      expect.soft(m.display, `c4 ${row.slug} ${m.metric} decimals`).toMatch(places === 0 ? /^-?\d+$/ : new RegExp(`^-?\\d+\\.\\d{${places}}$`));
      if (m.display !== m.value!.toFixed(places)) {
        roundingDiffs.push(`${row.slug}/${m.metric}: value=${m.value} display=${m.display} toFixed=${m.value!.toFixed(places)}`);
      }
    }
  }

  await testInfo.attach('roundingDiffs', { contentType: 'application/json', body: JSON.stringify(roundingDiffs) });

  const history = (await (await request.get(`${GATEWAY}/api/environmental/regions/hanoi/history?metric=aqi&hours=1`)).json()) as { points: Array<{ count: number }> };
  expect.soft(history.points.reduce((sum, p) => sum + p.count, 0), 'c5 samples from at least two cycles').toBeGreaterThanOrEqual(2);
  await page.goto('/regions/hanoi');
  await expect.soft(page.locator('.chart .uplot'), 'c5 chart drawn').toBeVisible({ timeout: 15_000 });

  expect.soft(violations, 'c6 no CSP violation').toEqual([]);
});
