// Kiem toan e (docs/system-test-plan.md §3e): dung sach theo thu tu, bat lai, roi doi chung dung dong loat.
// CHAY CUOI, sau khi da dem ro ri log (.tmp/leak.sh): spec nay dung ca stack va de stack o trang thai dung.
// MailHog chi giu mail trong bo nho nen sau khi bat lai phai la 0 mail, va delivery khong tang.
import { expect, test } from '@playwright/test';
import { ALL_SERVICES, HEALTH_PORT, consumersBound, containerState, dbCount, queues, requireSystemTest, sleep, stack, waitBrokerHealthy, waitHealthy } from './st-support';

requireSystemTest();

const ORDER = ['frontend', 'gateway', 'ingestion-worker', 'alert-worker', 'environmental-api', 'identity-api', 'notification-worker', 'mailhog', 'rabbitmq', 'postgres'];

const snapshot = async () => ({
  readings: await dbCount('environmental_db', 'select count(*) from readings'),
  raised: await dbCount('alert_db', 'select count(*) from alert_events'),
  notifications: await dbCount('notification_db', 'select count(*) from notifications'),
  deliveries: await dbCount('notification_db', 'select count(*) from notification_deliveries'),
  unpublished: await dbCount('identity_db', 'select count(*) from users where published_version < version'),
  queued: (await queues()).filter(q => !q.name.endsWith('_error')).reduce((sum, q) => sum + q.messages, 0),
  errors: (await queues()).filter(q => q.name.endsWith('_error')).reduce((sum, q) => sum + q.messages, 0),
});

test('e: stopping in order exits cleanly and keeps every record', async ({ request }, testInfo) => {
  test.setTimeout(600_000);
  const results: Record<string, unknown> = {};
  try {
    for (const service of Object.keys(HEALTH_PORT)) {
      await waitHealthy(service);
    }

    await expect.poll(async () => (await queues()).filter(q => !q.name.endsWith('_error')).every(q => q.messages === 0), { timeout: 60_000 }).toBe(true);

    const stops: Array<{ service: string; ms: number; exitCode: number }> = [];
    let before: Awaited<ReturnType<typeof snapshot>> | null = null;
    for (const service of ORDER) {
      if (service === 'notification-worker') {
        // Moi nguon du lieu da dung: day la anh chup de so sau khi bat lai.
        before = await snapshot();
      }

      const t0 = Date.now();
      await stack(['stop', service]);
      stops.push({ service, ms: Date.now() - t0, exitCode: (await containerState(service)).exitCode });
    }

    results['stops'] = stops;
    for (const stop of stops.filter(s => !['mailhog'].includes(s.service))) {
      expect.soft(stop.exitCode, `e1 ${stop.service} exit code`).toBe(0);
      expect.soft(stop.ms, `e1 ${stop.service} <= 10 s`).toBeLessThanOrEqual(10_000);
    }

    results['mailhogExit'] = stops.find(s => s.service === 'mailhog')!.exitCode;

    // Bat lai hang san va nguoi nhan, CHUA bat Ingestion, de so sanh khong bi chu ky moi lam lech.
    await stack(['start', 'postgres', 'rabbitmq', 'mailhog']);
    await waitBrokerHealthy();
    await expect.poll(async () => (await containerState('postgres')).health, { timeout: 60_000 }).toBe('healthy');
    await stack(['start', 'identity-api', 'environmental-api', 'notification-worker', 'alert-worker']);
    await expect.poll(consumersBound, { timeout: 60_000 }).toBe(true);
    await sleep(5_000);
    const afterRestart = await snapshot();
    results['snapshot'] = { before, afterRestart };
    expect.soft(afterRestart, 'e3 nothing lost or added').toEqual(before);
    const mail = (await (await request.get('http://localhost:8025/api/v2/messages?limit=1')).json()) as { total: number };
    expect.soft(mail.total, 'e3 no mail sent on restart').toBe(0);

    // e4: doi chung, chi bao. Ca stack dung cung luc.
    await stack(['start', 'ingestion-worker', 'gateway', 'frontend']);
    await sleep(20_000);
    await stack(['stop']);
    const control = await Promise.all(ALL_SERVICES.map(async service => [service, (await containerState(service)).exitCode] as const));
    results['controlExitCodes'] = Object.fromEntries(control);
    results['control137'] = control.filter(([, code]) => code === 137).length;
  } finally {
    await testInfo.attach('stop', { contentType: 'application/json', body: JSON.stringify(results) });
  }
});
