// B12. CSP tren moi man hinh. Dieu kien cua Q9: phai dat.
// Tieu chi dat: 0 su kien securitypolicyviolation tren moi man hinh, ke ca ban do (bat ca hai lop) va bieu do.
// Neu Leaflet / uPlot bi CSP lam hong: DUNG va bao, KHONG tu noi style-src / script-src (§6.1).
// Du lieu: mot tai khoan e2e-b12-*@test.invalid. Can container nginx o 5173, Vite dev khong dat CSP. Don: e2e/README.md.
import { expect, test } from '@playwright/test';
import { newSignedInUser } from './support';

test('no screen violates the Content-Security-Policy', async ({ context, request }) => {
  await context.addInitScript(() => {
    const seen: string[] = [];
    (window as unknown as { __csp: string[] }).__csp = seen;
    document.addEventListener('securitypolicyviolation', event => seen.push(`${event.violatedDirective} ${event.blockedURI}`));
  });
  const page = await context.newPage();
  const violations = async (where: string) => {
    expect(await page.evaluate(() => (window as unknown as { __csp: string[] }).__csp), where).toEqual([]);
  };

  const headers = (await page.goto('/'))!.headers();
  expect(headers['content-security-policy']).toContain("style-src 'self'");
  await newSignedInUser(page, request, 'b12');

  await page.goto('/');
  await expect(page.locator('.marker-aqi').first()).toBeVisible({ timeout: 15_000 });
  await page.getByRole('button', { name: 'Fires (simulated)' }).click();
  await page.getByRole('button', { name: 'Wind direction (simulated)' }).click();
  await page.getByRole('button', { name: /^Show .* on the map$/ }).first().click();
  await expect(page.locator('.map-popup').first()).toBeVisible();
  await violations('map');

  await page.goto('/regions/hanoi');
  await expect(page.getByRole('heading', { name: 'Hanoi', level: 1 })).toBeVisible();
  await page.waitForTimeout(2_000);
  await violations('region');

  for (const path of ['/subscriptions', '/notifications', '/account', '/no/such/page']) {
    await page.goto(path);
    await page.waitForTimeout(1_000);
    await violations(path);
  }
});
