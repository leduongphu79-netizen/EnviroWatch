// Tien ich chung cho e2e (xem README.md).
import { expect, type APIRequestContext, type BrowserContext, type Page } from '@playwright/test';
import { execFileSync } from 'node:child_process';

export const GATEWAY = 'http://localhost:5000';
/** Mat khau dung mot lan cho tai khoan @test.invalid vua tao; khong phai bi mat. */
export const PASSWORD = 'e2e-throwaway-passphrase';
export const SESSION_KEY = 'ew.session';
/** Container Postgres de doi chieu; dat E2E_PG_CONTAINER khi chay tren project kiem toan (docs/system-test-plan.md). */
export const PG_CONTAINER = process.env['E2E_PG_CONTAINER'] ?? 'envirowatch-postgres';

let counter = 0;

export function uniqueEmail(tag: string): string {
  counter++;
  return `e2e-${tag}-${Date.now()}-${counter}@test.invalid`;
}

export interface Tokens {
  accessToken: string;
  refreshToken: string;
  user: { id: string; email: string };
}

export async function register(request: APIRequestContext, email: string, displayName = 'E2E User'): Promise<void> {
  const response = await request.post(`${GATEWAY}/api/identity/auth/register`, { data: { email, password: PASSWORD, displayName } });
  expect(response.status(), 'register').toBe(201);
}

export async function login(request: APIRequestContext, email: string): Promise<Tokens> {
  const response = await request.post(`${GATEWAY}/api/identity/auth/login`, { data: { email, password: PASSWORD } });
  expect(response.status(), 'login').toBe(200);
  return response.json() as Promise<Tokens>;
}

/** Dang nhap qua giao dien that. */
export async function signIn(page: Page, email: string, password = PASSWORD): Promise<void> {
  await page.goto('/login');
  await page.getByLabel('Email').fill(email);
  await page.getByLabel('Password').fill(password);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.getByRole('button', { name: 'Sign out' })).toBeVisible();
}

export async function newSignedInUser(page: Page, request: APIRequestContext, tag: string): Promise<string> {
  const email = uniqueEmail(tag);
  await register(request, email);
  await signIn(page, email);
  return email;
}

export interface StoredSession {
  accessToken: string;
  refreshToken: string;
  accessExpiresAtLocal: number;
}

export function readSession(page: Page): Promise<StoredSession | null> {
  return page.evaluate(key => {
    const raw = localStorage.getItem(key);
    return raw === null ? null : (JSON.parse(raw) as StoredSession);
  }, SESSION_KEY);
}

/** Dua hieu luc token ve con `secondsLeft` giay theo dong ho cua client. */
export function setTokenLifetime(page: Page, secondsLeft: number): Promise<void> {
  return page.evaluate(
    ({ key, seconds }) => {
      const session = JSON.parse(localStorage.getItem(key)!) as StoredSession;
      session.accessExpiresAtLocal = Date.now() + seconds * 1000;
      localStorage.setItem(key, JSON.stringify(session));
    },
    { key: SESSION_KEY, seconds: secondsLeft },
  );
}

export function countRequests(context: BrowserContext, match: (url: string, method: string) => boolean): () => number {
  let count = 0;
  context.on('request', request => {
    if (match(request.url(), request.method())) {
      count++;
    }
  });
  return () => count;
}

export async function subscribe(request: APIRequestContext, accessToken: string, slug: string): Promise<void> {
  const response = await request.put(`${GATEWAY}/api/identity/me/subscriptions/${slug}`, { headers: { Authorization: `Bearer ${accessToken}` }, data: {} });
  expect([200, 201]).toContain(response.status());
}

/** Phat mot canh bao qua RabbitMQ bang cong cu cua repo. `timestamp` khac nhau de khong bi chong trung. */
export function publishAlert(slug: string, timestampIso: string, value = 162): void {
  execFileSync('node', ['../tools/publish-event.mjs', 'alert', '--region', slug, '--rule', 'aqi-unhealthy', '--value', String(value), '--threshold', '151', '--timestamp', timestampIso], { cwd: '.', stdio: 'pipe' });
}

export function publishComposite(slug: string, timestampIso: string): void {
  execFileSync('node', ['../tools/publish-event.mjs', 'composite', '--region', slug, '--rule', 'respiratory-risk', '--cond', 'aqi:162:101', '--cond', 'humidity:92:85', '--timestamp', timestampIso], { cwd: '.', stdio: 'pipe' });
}

/** Chi doc Postgres de doi chieu giao dien voi du lieu that. Tra ve tung dong, cot cach nhau boi "|". */
export function db(database: string, sql: string): string[] {
  const out = execFileSync('docker', ['exec', PG_CONTAINER, 'sh', '-c', 'psql -U "$POSTGRES_USER" -d "$0" -At -F "|" -c "$1"', database, sql], { stdio: 'pipe' });
  return String(out).split(/\r?\n/).filter(line => line !== '');
}

/** Cap / thu hoi quyen admin bang CLI cua Identity; chi dung cho tai khoan @test.invalid vua tao. */
export function grantAdmin(email: string): void {
  execFileSync('docker', ['compose', 'run', '--rm', '--no-deps', 'identity-api', '--grant-admin', email], { cwd: '..', stdio: 'pipe' });
}

export function revokeAdmin(email: string): void {
  execFileSync('docker', ['compose', 'run', '--rm', '--no-deps', 'identity-api', '--revoke-admin', email], { cwd: '..', stdio: 'pipe' });
}

/** Mo phong tab an: Playwright khong co cach an tab that khi chay nhieu trang. */
export function setHidden(page: Page, hidden: boolean): Promise<void> {
  return page.evaluate(value => {
    Object.defineProperty(document, 'hidden', { configurable: true, get: () => value });
    document.dispatchEvent(new Event('visibilitychange'));
  }, hidden);
}
