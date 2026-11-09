// B12. CSP tren MOI man hinh. Dieu kien cua Q9: phai dat.
// Tieu chi dat: 0 su kien securitypolicyviolation va 0 thong bao CSP o console, tren: /, /regions/:slug, /login, /register, /subscriptions, /notifications, /account, /admin/users, 404.
// O man hinh /: tai, keo ban do, zoom vao / ra nhieu muc, doi kich thuoc cua so, bat / tat tung lop.
// Khong rong: phai thay Leaflet that su gan anh data: (duong da vi pham truoc khi sua), va mot vi pham co y o cuoi phai bat duoc.
// Neu co vi pham khac: DUNG va bao, KHONG tu noi them (§6.1).
// Du lieu: mot tai khoan e2e-b12-*@test.invalid duoc cap admin tam, thu hoi cuoi spec. Can container nginx o 5173, Vite dev khong dat CSP. Don: e2e/README.md.
import { expect, test } from '@playwright/test';
import { grantAdmin, register, revokeAdmin, signIn, uniqueEmail } from './support';

interface Probe {
  __csp: string[];
  __dataImages: number;
}

test('no screen violates the Content-Security-Policy', async ({ context, request }, testInfo) => {
  test.setTimeout(240_000);
  await context.addInitScript(() => {
    const probe = window as unknown as Probe;
    probe.__csp = [];
    probe.__dataImages = 0;
    document.addEventListener('securitypolicyviolation', event => probe.__csp.push(`${event.violatedDirective} ${event.blockedURI} ${event.sourceFile}:${event.lineNumber}`));

    const descriptor = Object.getOwnPropertyDescriptor(HTMLImageElement.prototype, 'src')!;
    Object.defineProperty(HTMLImageElement.prototype, 'src', {
      configurable: true,
      get(this: HTMLImageElement) {
        return descriptor.get!.call(this) as string;
      },
      set(this: HTMLImageElement, value: string) {
        probe.__dataImages += String(value).startsWith('data:') ? 1 : 0;
        descriptor.set!.call(this, value);
      },
    });
    const setAttribute = Element.prototype.setAttribute;
    Element.prototype.setAttribute = function (name: string, value: string) {
      if (this instanceof HTMLImageElement && name === 'src' && String(value).startsWith('data:')) {
        probe.__dataImages++;
      }

      setAttribute.call(this, name, value);
    };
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
    report[where] = await page.evaluate(() => (window as unknown as Probe).__csp);
  };

  const response = await page.goto('/');
  const policy = response!.headers()['content-security-policy']!;
  expect(policy).toContain("img-src 'self' data: https://tile.openstreetmap.org;");
  await expect(page.locator('.marker-aqi').first()).toBeVisible({ timeout: 15_000 });
  await page.waitForTimeout(2_000);

  const map = (await page.locator('.region-map').boundingBox())!;
  const centre = { x: map.x + map.width / 2, y: map.y + map.height / 2 };
  const actions: string[] = [];
  for (const [dx, dy] of [[-200, -80], [260, 120], [-120, 180]] as const) {
    await page.mouse.move(centre.x, centre.y);
    await page.mouse.down();
    await page.mouse.move(centre.x + dx, centre.y + dy, { steps: 12 });
    await page.mouse.up();
    await page.waitForTimeout(600);
    actions.push(`drag ${dx},${dy}`);
  }

  const zoomIn = page.locator('.leaflet-control-zoom-in');
  const zoomOut = page.locator('.leaflet-control-zoom-out');
  for (let i = 0; i < 4; i++) {
    await zoomIn.click();
    await page.waitForTimeout(350);
    actions.push('zoom in');
  }

  for (let i = 0; i < 6; i++) {
    await zoomOut.click();
    await page.waitForTimeout(350);
    actions.push('zoom out');
  }

  await page.mouse.move(centre.x, centre.y);
  for (const delta of [-300, -300, 300, 300]) {
    await page.mouse.wheel(0, delta);
    await page.waitForTimeout(500);
    actions.push(`wheel ${delta}`);
  }

  for (const [width, height] of [[820, 600], [1500, 900], [1280, 720]] as const) {
    await page.setViewportSize({ width, height });
    await page.waitForTimeout(900);
    actions.push(`resize ${width}x${height}`);
  }

  for (const name of ['Fires (simulated)', 'Wind direction (simulated)']) {
    const layer = page.getByRole('button', { name });
    await layer.click();
    await expect(layer).toHaveAttribute('aria-pressed', 'true');
    await page.waitForTimeout(500);
    await layer.click();
    await expect(layer).toHaveAttribute('aria-pressed', 'false');
    await layer.click();
    await page.waitForTimeout(500);
    actions.push(`toggle ${name}`);
  }

  await page.getByRole('button', { name: /^Show .* on the map$/ }).first().click();
  await expect(page.locator('.map-popup').first()).toBeVisible();
  await page.waitForTimeout(2_000);
  await check('/ (load, drag, zoom, resize, layers, popup)');
  const dataImages = await page.evaluate(() => (window as unknown as Probe).__dataImages);
  const tiles = await page.evaluate(() => {
    const all = [...document.querySelectorAll<HTMLImageElement>('img.leaflet-tile')];
    return { tiles: all.length, loaded: all.filter(tile => tile.complete && tile.naturalWidth > 0).length };
  });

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
  const otherConsole = consoleErrors.filter(text => !/content security policy/i.test(text));

  // Doi chung duong: anh tu nguon khong duoc phep phai bi chan va bi dem.
  await page.evaluate(() => {
    new Image().src = 'https://blocked.invalid/control.png';
  });
  await expect.poll(() => page.evaluate(() => (window as unknown as Probe).__csp.length), { timeout: 5_000 }).toBe(1);
  const control = await page.evaluate(() => (window as unknown as Probe).__csp[0]);

  await testInfo.attach('b12-report', { contentType: 'application/json', body: JSON.stringify({ policy, actions: actions.length, dataImages, tiles, counts: Object.fromEntries(Object.entries(report).map(([k, v]) => [k, v.length])), violations: Object.values(report).flat(), cspConsole, otherConsole, control }) });

  expect(Object.keys(report)).toHaveLength(9);
  expect(dataImages, 'the Leaflet data: path must actually have run').toBeGreaterThan(0);
  expect(Object.values(report).flat()).toEqual([]);
  expect(cspConsole).toEqual([]);
  expect(control).toContain('img-src');
});
