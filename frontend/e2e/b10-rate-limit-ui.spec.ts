// B10. Hai loai 429 tren giao dien.
// Tieu chi dat: too-many-attempts (/login) va too-many-requests (route policy account) deu co so dem nguoc giam dung, nut bi khoa, khong co request nao gui truoc khi het han (dem o tang route).
// Du lieu: cac tai khoan e2e-b10-*@test.invalid. Chay rieng o han muc mac dinh vi dung het auth-strict va account; sau do doi 60 s. Don: e2e/README.md (ca login_throttle).
import { expect, test, type Page } from '@playwright/test';
import { GATEWAY, PASSWORD, readSession, register, signIn, uniqueEmail } from './support';

const COUNTDOWN = /^Try again in \d+ s\.$/;

async function shownSeconds(page: Page): Promise<number> {
  const text = await page.getByText(COUNTDOWN).textContent();
  return Number(/\d+/.exec(text!)![0]);
}

interface Sample {
  ms: number;
  shown: number;
}

/** Lay mau so dem bang dong ho rieng cua test, de doi chieu voi thoi gian troi qua that. */
async function sampleCountdown(page: Page): Promise<Sample[]> {
  const samples: Sample[] = [];
  const start = Date.now();
  for (const at of [0, 3_000, 6_000, 9_000]) {
    await page.waitForTimeout(Math.max(0, at - (Date.now() - start)));
    samples.push({ ms: Date.now() - start, shown: await shownSeconds(page) });
  }

  return samples;
}

function expectAccurate(samples: readonly Sample[]): void {
  for (const sample of samples.slice(1)) {
    const fell = samples[0]!.shown - sample.shown;
    expect(Math.abs(fell - sample.ms / 1000), `shown ${sample.shown} at ${sample.ms} ms`).toBeLessThanOrEqual(1.2);
  }
}

test('too-many-attempts at /login counts down, locks the button and sends nothing until it ends', async ({ page, context, request }, testInfo) => {
  test.setTimeout(150_000);
  const email = uniqueEmail('b10');
  await register(request, email);
  await page.goto('/login');
  await page.getByLabel('Email').fill(email);

  for (let i = 0; i < 5; i++) {
    await page.getByLabel('Password').fill(`${PASSWORD}-wrong`);
    await page.getByRole('button', { name: 'Sign in' }).click();
    await expect(page.getByText('Email or password is incorrect.')).toBeVisible();
  }

  let posts = 0;
  await context.route('**/api/identity/auth/login', route => {
    if (route.request().method() === 'POST') {
      posts++;
    }

    return route.continue();
  });
  let retryAfter = '';
  page.on('response', response => {
    if (response.url().endsWith('/auth/login') && response.status() === 429) {
      retryAfter = response.headers()['retry-after'] ?? '';
    }
  });

  const signInButton = page.getByRole('button', { name: 'Sign in' });
  await page.getByLabel('Password').fill(PASSWORD);
  await signInButton.click();

  await expect(page.getByText('Too many sign-in attempts for this account.')).toBeVisible();
  await expect(signInButton).toBeDisabled();
  expect(posts).toBe(1);

  const samples = await sampleCountdown(page);
  expectAccurate(samples);
  expect(Math.abs(samples[0]!.shown - Number(retryAfter))).toBeLessThanOrEqual(1);

  await page.getByLabel('Password').press('Enter');
  await page.waitForTimeout(500);
  await expect(signInButton).toBeDisabled();
  expect(posts, 'Enter must not submit while locked').toBe(1);

  await expect(page.getByText(COUNTDOWN)).toHaveCount(0, { timeout: (Number(retryAfter) + 5) * 1000 });
  await expect(signInButton).toBeEnabled();
  const postsAtEnd = posts;
  expect(postsAtEnd, 'no automatic retry').toBe(1);

  await signInButton.click();
  await expect(page.getByRole('button', { name: 'Sign out' })).toBeVisible();
  await testInfo.attach('attempts', { contentType: 'application/json', body: JSON.stringify({ retryAfter, samples, postsAtEnd, postsAfterRetry: posts }) });
  expect(posts).toBe(2);
});

test('too-many-requests on an account route counts down, locks the button and sends nothing until it ends', async ({ page, context, request }, testInfo) => {
  test.setTimeout(150_000);
  await page.waitForTimeout(2_000);
  const email = uniqueEmail('b10acct');
  await register(request, email);
  await signIn(page, email);
  await page.goto('/account');
  await expect(page.getByRole('heading', { name: 'Profile' })).toBeVisible();

  const session = (await readSession(page))!;
  let exhaustedAfter = 0;
  for (let i = 1; i <= 140 && exhaustedAfter === 0; i++) {
    const response = await request.get(`${GATEWAY}/api/identity/me`, { headers: { Authorization: `Bearer ${session.accessToken}` } });
    if (response.status() === 429) {
      exhaustedAfter = i;
    }
  }

  expect(exhaustedAfter, 'the account limit must be reached').toBeGreaterThan(0);

  let patches = 0;
  let accountCalls = 0;
  const counted = (route: Parameters<Parameters<typeof context.route>[1]>[0]) => {
    if (route.request().method() !== 'OPTIONS') {
      accountCalls++;
      patches += route.request().method() === 'PATCH' ? 1 : 0;
    }

    return route.continue();
  };
  await context.route('**/api/identity/me**', counted);
  await context.route('**/api/notifications**', counted);
  let retryAfter = '';
  page.on('response', response => {
    if (response.url().endsWith('/api/identity/me') && response.status() === 429) {
      retryAfter = response.headers()['retry-after'] ?? '';
    }
  });

  const save = page.getByRole('button', { name: 'Save name' });
  await page.getByLabel('Display name').fill('E2E During Limit');
  await save.click();

  await expect(page.getByText('Too many requests. Please wait before trying again.')).toBeVisible();
  await expect(save).toBeDisabled();
  expect(patches).toBe(1);
  const callsAtNotice = accountCalls;

  const samples = await sampleCountdown(page);
  expectAccurate(samples);
  expect(Math.abs(samples[0]!.shown - Number(retryAfter))).toBeLessThanOrEqual(1);

  await page.getByLabel('Display name').press('Enter');
  await page.waitForTimeout(500);
  await expect(save).toBeDisabled();

  await expect(page.getByText(COUNTDOWN)).toHaveCount(0, { timeout: (Number(retryAfter) + 5) * 1000 });
  const callsDuringBlock = accountCalls - callsAtNotice;
  await expect(save).toBeEnabled();

  await save.click();
  await expect(page.getByText('Saved.')).toBeVisible();
  await testInfo.attach('account', { contentType: 'application/json', body: JSON.stringify({ exhaustedAfter, retryAfter, samples, callsDuringBlock, patches }) });
  expect(callsDuringBlock, 'nothing may be sent on the account scope before the block ends').toBe(0);
  expect(patches).toBe(2);
});

test('too-many-requests at /login is worded differently from too-many-attempts', async ({ page, request }) => {
  await page.waitForTimeout(62_000);
  for (let i = 0; i < 20; i++) {
    await request.post(`${GATEWAY}/api/identity/auth/login`, { data: 'x' });
  }

  await page.goto('/login');
  await page.getByLabel('Email').fill(uniqueEmail('b10b'));
  await page.getByLabel('Password').fill(PASSWORD);
  await page.getByRole('button', { name: 'Sign in' }).click();

  await expect(page.getByText('Too many requests from your network.')).toBeVisible();
  await expect(page.getByText(COUNTDOWN)).toBeVisible();
  await expect(page.getByRole('button', { name: 'Sign in' })).toBeDisabled();
});
