// Tien ich cho kiem toan he thong (docs/system-test-plan.md). Moi spec s*.spec.ts chi chay voi project envirowatch-st.
// Lenh compose di qua .tmp/st.sh, de khong the danh nham vao project chinh.
import { expect, test, type APIRequestContext } from '@playwright/test';
import { execFile } from 'node:child_process';
import { GATEWAY, PG_CONTAINER, login, register, uniqueEmail, type Tokens } from './support';

function run(file: string, args: string[], env?: Record<string, string | undefined>): Promise<{ stdout: string }> {
  return new Promise((resolve, reject) => {
    execFile(file, args, env ? { env } : {}, (error, stdout) => (error ? reject(error) : resolve({ stdout })));
  });
}

const ST_PG = 'envirowatch-st-postgres';
export const ST_RABBIT = 'envirowatch-st-rabbitmq';
export const TWO_RULES = ['aqi-unhealthy', 'respiratory-risk'];
export const ALL_QUEUES = ['alert-measurement-recorded', 'environmental-measurement-recorded', 'notification-alerts', 'notification-user-subscriptions'];
export const REGION_ID = {
  hanoi: 'b0000001-0000-4000-8000-000000000001',
  danang: 'b0000001-0000-4000-8000-000000000003',
  nhatrang: 'b0000001-0000-4000-8000-000000000007',
  dalat: 'b0000001-0000-4000-8000-000000000008',
} as const;
export type Slug = keyof typeof REGION_ID;

const SCENARIO_KEYS = ['Ingestion__Scenario__Region', 'Ingestion__Scenario__Values__aqi', 'Ingestion__Scenario__Values__humidity'];

/** Goi o dau moi spec s*: bo qua khi khong tro vao project kiem toan. */
export function requireSystemTest(): void {
  test.skip(PG_CONTAINER !== ST_PG, 'chi chay voi E2E_PG_CONTAINER=envirowatch-st-postgres');
}

export async function stack(args: string[], extra: Record<string, string> = {}): Promise<string> {
  const env: Record<string, string | undefined> = { ...process.env };
  for (const key of SCENARIO_KEYS) {
    delete env[key];
  }

  const { stdout } = await run('bash', ['../.tmp/st.sh', ...args], { ...env, ...extra });
  return stdout;
}

const recreateIngestion = (extra: Record<string, string>) => stack(['up', '-d', '--no-deps', '--no-build', '--force-recreate', 'ingestion-worker'], extra);

/** Ep aqi=162, humidity=92 cho mot vung; worker chay chu ky ngay khi khoi dong. */
export const setScenario = (region: Slug) => recreateIngestion({ Ingestion__Scenario__Region: region, Ingestion__Scenario__Values__aqi: '162', Ingestion__Scenario__Values__humidity: '92' });
export const clearScenario = () => recreateIngestion({});

export async function dbAsync(database: string, sql: string): Promise<string[]> {
  const { stdout } = await run('docker', ['exec', ST_PG, 'sh', '-c', 'psql -U "$POSTGRES_USER" -d "$0" -At -F "|" -c "$1"', database, sql]);
  return stdout.split(/\r?\n/).filter(line => line !== '');
}

export async function dbCount(database: string, sql: string): Promise<number> {
  return Number((await dbAsync(database, sql))[0]);
}

export interface QueueInfo {
  name: string;
  messages: number;
  consumers: number;
}

export async function queues(): Promise<QueueInfo[]> {
  const { stdout } = await run('docker', ['exec', ST_RABBIT, 'rabbitmqctl', '-q', 'list_queues', 'name', 'messages', 'consumers']);
  return stdout
    .split(/\r?\n/)
    .filter(line => line !== '' && !line.startsWith('name'))
    .map(line => {
      const [name, messages, consumers] = line.split(/\s+/);
      return { name: name!, messages: Number(messages), consumers: Number(consumers) };
    });
}

export const errorQueueTotal = async (): Promise<number> => (await queues()).filter(q => q.name.endsWith('_error')).reduce((sum, q) => sum + q.messages, 0);

export async function consumersBound(): Promise<boolean> {
  const list = await queues();
  return ALL_QUEUES.every(name => (list.find(q => q.name === name)?.consumers ?? 0) >= 1);
}

export interface ContainerState {
  status: string;
  health: string;
  exitCode: number;
  startedAt: string;
  oom: boolean;
  restarts: number;
}

export async function containerState(service: string): Promise<ContainerState> {
  const { stdout } = await run('docker', ['inspect', '--format', '{{.State.Status}}|{{if .State.Health}}{{.State.Health.Status}}{{end}}|{{.State.ExitCode}}|{{.State.StartedAt}}|{{.State.OOMKilled}}|{{.RestartCount}}', `envirowatch-st-${service}`]);
  const [status, health, exitCode, startedAt, oom, restarts] = stdout.trim().split('|');
  return { status: status!, health: health!, exitCode: Number(exitCode), startedAt: startedAt!, oom: oom === 'true', restarts: Number(restarts) };
}

/** `docker stop` that (khong qua compose); nhieu ten thi Docker dung song song. Chi nhan service cua project kiem toan. */
export async function dockerStop(services: string[]): Promise<void> {
  await run('docker', ['stop', ...services.map(service => `envirowatch-st-${service}`)]);
}

export const ALL_SERVICES = ['postgres', 'rabbitmq', 'mailhog', 'identity-api', 'environmental-api', 'ingestion-worker', 'alert-worker', 'notification-worker', 'gateway', 'frontend'];

export async function exitedServices(): Promise<string[]> {
  const states = await Promise.all(ALL_SERVICES.map(async service => [service, (await containerState(service)).status] as const));
  return states.filter(([, status]) => status !== 'running').map(([service]) => service);
}

export const HEALTH_PORT: Record<string, number> = { gateway: 5000, 'identity-api': 5001, 'environmental-api': 5002, 'notification-worker': 5003, frontend: 5173 };

export async function healthStatus(service: string): Promise<number> {
  try {
    return (await fetch(`http://localhost:${HEALTH_PORT[service]}/health`, { signal: AbortSignal.timeout(900) })).status;
  } catch {
    return 0;
  }
}

export async function waitHealthy(service: string, timeoutMs = 90_000): Promise<void> {
  await expect.poll(() => healthStatus(service), { timeout: timeoutMs, intervals: [250] }).toBe(200);
}

export async function waitBrokerHealthy(timeoutMs = 120_000): Promise<number> {
  const start = Date.now();
  await expect.poll(async () => (await containerState('rabbitmq')).health, { timeout: timeoutMs, intervals: [250] }).toBe('healthy');
  return Date.now() - start;
}

export const sleep = (ms: number) => new Promise<void>(resolve => setTimeout(resolve, ms));

/** Thoi diem client thay dieu kien dung lan dau, -1 neu qua han. */
export async function firstSeen(check: () => Promise<boolean>, timeoutMs: number): Promise<number> {
  const end = Date.now() + timeoutMs;
  while (Date.now() < end) {
    try {
      if (await check()) {
        return Date.now();
      }
    } catch {
      // docker exec loi tam thoi khong phai ket qua
    }

    await sleep(100);
  }

  return -1;
}

export interface Subscriber extends Tokens {
  email: string;
}

/** Tai khoan moi dang ky dung cac luat chi dinh; doi Notification nhan xong. */
export async function newSubscriber(request: APIRequestContext, tag: string, slugs: Slug[], rules: string[] = TWO_RULES): Promise<Subscriber> {
  const email = uniqueEmail(tag);
  await register(request, email);
  const tokens = await login(request, email);
  for (const slug of slugs) {
    await putSubscription(request, tokens.accessToken, slug, rules);
  }

  await expect.poll(() => dbCount('notification_db', `select count(*) from subscriptions where user_id='${tokens.user.id}' and enabled`), { timeout: 30_000, intervals: [200] }).toBe(slugs.length);
  return { ...tokens, email };
}

export async function putSubscription(request: APIRequestContext, accessToken: string, slug: string, rules: string[] = TWO_RULES): Promise<void> {
  const response = await request.put(`${GATEWAY}/api/identity/me/subscriptions/${slug}`, { headers: { Authorization: `Bearer ${accessToken}` }, data: { rules } });
  expect([200, 201], `subscribe ${slug}`).toContain(response.status());
}

export const ruleFilter = TWO_RULES.map(code => `'${code}'`).join(',');

export async function alertEvents(region: Slug): Promise<{ raised: number; resolved: number }> {
  const rows = await dbAsync('alert_db', `select type, count(*) from alert_events where region_id='${REGION_ID[region]}' and rule_code in (${ruleFilter}) group by 1`);
  const of = (type: string) => Number(rows.find(row => row.startsWith(`${type}|`))?.split('|')[1] ?? 0);
  return { raised: of('raised'), resolved: of('resolved') };
}

export const activeAlerts = (region: Slug) => dbCount('alert_db', `select count(*) from active_alerts where region_id='${REGION_ID[region]}' and rule_code in (${ruleFilter})`);
export const notificationCount = (userId: string) => dbCount('notification_db', `select count(*) from notifications where user_id='${userId}'`);

export async function mailCount(request: APIRequestContext, email: string): Promise<number> {
  const response = await request.get(`http://localhost:8025/api/v2/search?kind=to&query=${encodeURIComponent(email)}&limit=50`);
  return ((await response.json()) as { items: unknown[] }).items.length;
}

export const scenarioReadings = (region: Slug) => dbCount('environmental_db', `select count(*) from readings where region_id='${REGION_ID[region]}' and source='scenario'`);

/** Doi them `n` chu ky Ingestion that (dem moc thoi gian moi cua aqi vung do). */
export async function waitCycles(region: Slug, n: number): Promise<void> {
  const count = () => dbCount('environmental_db', `select count(distinct recorded_at) from readings where region_id='${REGION_ID[region]}' and metric='aqi'`);
  const before = await count();
  await expect.poll(count, { timeout: n * 75_000 + 30_000, intervals: [1000] }).toBeGreaterThanOrEqual(before + n);
}
