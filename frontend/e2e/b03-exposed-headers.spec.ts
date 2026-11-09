// B3. JS doc duoc Retry-After va X-Request-Id o 401 va 429.
// Tieu chi dat: ca hai header co gia tri khi doc bang response.headers.get.
// Du lieu: khong tao tai khoan, chi gui than rac toi /auth/login.
// Chay rieng: dung het han muc auth-strict 20 / phut, sau do doi 60 s. Don: khong co gi.
import { expect, test } from '@playwright/test';
import { GATEWAY } from './support';

test('Retry-After and X-Request-Id are readable from JavaScript', async ({ page }) => {
  await page.goto('/');

  const result = await page.evaluate(async url => {
    const headers = { 'Content-Type': 'application/json' };
    const unauthorized = await fetch(`${url}/api/identity/me`, { headers: { Authorization: 'Bearer garbage' } });
    const first = unauthorized.headers.get('X-Request-Id');

    let limited: Response | null = null;
    for (let i = 0; i < 40 && limited === null; i++) {
      const response = await fetch(`${url}/api/identity/auth/login`, { method: 'POST', headers, body: 'x' });
      if (response.status === 429) {
        limited = response;
      }
    }

    return { unauthorizedStatus: unauthorized.status, unauthorizedRequestId: first, limitedStatus: limited?.status, retryAfter: limited?.headers.get('Retry-After'), limitedRequestId: limited?.headers.get('X-Request-Id') };
  }, GATEWAY);

  expect(result.unauthorizedStatus).toBe(401);
  expect(result.unauthorizedRequestId).toBeTruthy();
  expect(result.limitedStatus).toBe(429);
  expect(result.retryAfter).toBe('60');
  expect(result.limitedRequestId).toBeTruthy();
});
