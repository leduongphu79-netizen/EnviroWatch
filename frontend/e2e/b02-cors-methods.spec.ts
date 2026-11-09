// B2. CORS preflight cho GET + Authorization, va PUT, PATCH, DELETE.
// Tieu chi dat: moi lenh duoc trinh duyet cho qua; JS doc duoc ma trang thai mong doi.
// Du lieu: mot tai khoan e2e-b2-*@test.invalid, mot subscription tam (xoa ngay trong spec). Don: e2e/README.md.
import { expect, test } from '@playwright/test';
import { GATEWAY, newSignedInUser, readSession } from './support';

test('GET, PUT, PATCH and DELETE with Authorization pass CORS', async ({ page, request }) => {
  await newSignedInUser(page, request, 'b2');
  const { accessToken } = (await readSession(page))!;

  const call = (method: string, path: string, body?: unknown) =>
    page.evaluate(
      async ({ m, url, token, payload }) => {
        const response = await fetch(url, {
          method: m,
          headers: { Authorization: `Bearer ${token}`, ...(payload === undefined ? {} : { 'Content-Type': 'application/json' }) },
          ...(payload === undefined ? {} : { body: JSON.stringify(payload) }),
        });
        return response.status;
      },
      { m: method, url: `${GATEWAY}${path}`, token: accessToken, payload: body },
    );

  expect(await call('GET', '/api/identity/me')).toBe(200);
  expect(await call('PATCH', '/api/identity/me', { displayName: 'E2E Renamed' })).toBe(200);
  expect(await call('PUT', '/api/identity/me/subscriptions/danang', {})).toBe(201);
  expect(await call('DELETE', '/api/identity/me/subscriptions/danang')).toBe(204);
});
