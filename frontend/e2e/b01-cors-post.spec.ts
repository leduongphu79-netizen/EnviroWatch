// B1. CORS preflight cho POST + Authorization + JSON (read-all, /me/password).
// Tieu chi dat: preflight 204 co Access-Control-Allow-Origin dung origin; request that chay; JS doc duoc than phan hoi.
// Du lieu: mot tai khoan e2e-b1-*@test.invalid. Don: e2e/README.md.
import { expect, test } from '@playwright/test';
import { GATEWAY, PASSWORD, newSignedInUser, readSession } from './support';

test('POST with Authorization and JSON passes a real CORS preflight', async ({ page, request, context }) => {
  await newSignedInUser(page, request, 'b1');
  const session = (await readSession(page))!;

  const cdp = await context.newCDPSession(page);
  await cdp.send('Network.enable');
  const preflights: string[] = [];
  cdp.on('Network.requestWillBeSent', event => {
    if (event.request.method === 'OPTIONS') {
      preflights.push(event.request.url);
    }
  });

  const call = (path: string, body: unknown) =>
    page.evaluate(
      async ({ url, token, payload }) => {
        const response = await fetch(url, { method: 'POST', headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' }, body: JSON.stringify(payload) });
        return { status: response.status, text: await response.text() };
      },
      { url: `${GATEWAY}${path}`, token: session.accessToken, payload: body },
    );

  // Id la: tra 404 ProblemDetails, nhung da di qua preflight va JS doc duoc.
  const readAll = await call('/api/notifications/read-all', { upTo: '00000000-0000-4000-8000-000000000000' });
  expect(readAll.status).toBe(404);
  expect(readAll.text).toContain('notification-not-found');

  const password = await call('/api/identity/me/password', { currentPassword: `${PASSWORD}-wrong`, newPassword: `${PASSWORD}-next-value` });
  expect(password.status).toBe(400);
  expect(password.text).toContain('invalid-current-password');

  expect(preflights.some(url => url.endsWith('/api/notifications/read-all'))).toBe(true);
  expect(preflights.some(url => url.endsWith('/api/identity/me/password'))).toBe(true);
});
