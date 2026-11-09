// B12. CSP tren MOI man hinh. Dieu kien cua Q9: phai dat.
// Tieu chi dat: 0 su kien securitypolicyviolation va 0 thong bao CSP o console, tren: /, /regions/:slug, /login, /register, /subscriptions, /notifications, /account, /admin/users, 404.
// Neu Leaflet / uPlot bi CSP lam hong: DUNG va bao, KHONG tu noi style-src / script-src (§6.1).
// Du lieu: mot tai khoan e2e-b12-*@test.invalid duoc cap admin tam, thu hoi cuoi spec. Can container nginx o 5173, Vite dev khong dat CSP. Don: e2e/README.md.
import { expect, test } from '@playwright/test';
import { grantAdmin, register, revokeAdmin, signIn, uniqueEmail } from './support';

test('no screen violates the Content-Security-Policy', async ({ context, request }, testInfo) => {
  await context.addInitScript(() => {
    const seen: string[] = [];
    (window as unknown as { __csp: string[] }).__csp = seen;
    document.addEventListener('securitypolicyviolation', event => seen.push(`${event.violatedDirective} ${event.blockedURI} ${event.sourceFile}:${event.lineNumber}`));
  });
  const page = await context.newPage();
  const consoleErrors: string[] = [];
  page.on('console', message => {
    if (message.type() === 'error') {
      consoleErrors.push(message.text());
    }
  });

  const report: Record<string, string[]> = {};
  const check = async (where: string) => {
    await page.waitForTimeout(1_500);
    report[where] = await page.evaluate(() => (window as unknown as { __csp: string[] }).__csp);
  };

  const response = await page.goto('/');
  expect(response!.headers()['content-security-policy']).toContain("style-src 'self'");
  await expect(page.locator('.marker-aqi').first()).toBeVisible({ timeout: 15_000 });
  await page.getByRole('button', { name: 'Fires (simulated)' }).click();
  await page.getByRole('button', { name: 'Wind direction (simulated)' }).click();
  await page.getByRole('button', { name: /^Show .* on the map$/ }).first().click();
  await expect(page.locator('.map-popup').first()).toBeVisible();
  await check('/ (map, both layers, popup)');

  await page.goto('/regions/hanoi');
  await expect(page.getByRole('heading', { name: 'Hanoi', level: 1 })).toBeVisible();
  await page.getByLabel('Period').selectOption('168');
  await expect(page.locator('.trend-chart canvas').first()).toBeVisible({ timeout: 15_000 });
  await check('/regions/hanoi (chart)');

  await page.goto('/login');
  await check('/login');
  await page.goto('/register');
  await check('/register');
  await page.goto('/no/such/page');
  await expect(page.getByRole('heading', { name: 'Page not found' })).toBeVisible();
  await check('404');

  const email = uniqueEmail('b12');
  await register(request, email);
  grantAdmin(email);
  try {
    await signIn(page, email);
    for (const path of ['/subscriptions', '/notifications', '/account', '/admin/users']) {
      await page.goto(path);
      await expect(page.locator('main h1')).toBeVisible();
      await check(path);
    }
  } finally {
    revokeAdmin(email);
  }

  const cspConsole = consoleErrors.filter(text => /content security policy/i.test(text));
  await testInfo.attach('b12-report', { contentType: 'application/json', body: JSON.stringify({ report, cspConsole, otherConsoleErrors: consoleErrors.filter(text => !/content security policy/i.test(text)) }, null, 2) });

  expect(Object.keys(report)).toHaveLength(9);
  expect(Object.values(report).flat()).toEqual([]);
  expect(cspConsole).toEqual([]);
});
