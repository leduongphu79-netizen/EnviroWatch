// Kiem toan d1 (docs/system-test-plan.md §3d): RabbitMQ dung 60 s. Du lieu: tai khoan e2e-s4-*@test.invalid, vung Da Nang.
// Cach chinh: tao lai ingestion-worker co kich ban TRONG LUC broker sap. Neu worker thoat thi ghi phat hien va chuyen cach da duyet:
// bat worker co kich ban SAU khi broker ve, chi doi subscription trong luc sap. Ket qua dinh kem ghi ro da dung cach nao.
import { expect, test } from '@playwright/test';
import { ALL_SERVICES, HEALTH_PORT, alertEvents, consumersBound, containerState, dbCount, errorQueueTotal, firstSeen, healthStatus, mailCount, newSubscriber, notificationCount, putSubscription, requireSystemTest, setScenario, sleep, stack, waitBrokerHealthy, waitCycles } from './st-support';

requireSystemTest();

test('d1: a 60 second broker outage loses and duplicates nothing', async ({ request }, testInfo) => {
  test.setTimeout(900_000);
  const results: Record<string, unknown> = {};
  try {
    const user = await newSubscriber(request, 's4', ['danang']);
    const userId = user.user.id;
    const eventsBefore = await alertEvents('danang');
    const errorsBefore = await errorQueueTotal();

    const samples: Array<[number, Record<string, number>]> = [];
    let sampling = true;
    const sampler = (async () => {
      const t0 = Date.now();
      while (sampling) {
        const entries = await Promise.all(Object.keys(HEALTH_PORT).map(async service => [service, await healthStatus(service)] as const));
        samples.push([Date.now() - t0, Object.fromEntries(entries)]);
        await sleep(1000);
      }
    })();

    const stoppedAt = Date.now();
    await stack(['stop', 'rabbitmq']);
    let method = 'worker started during the outage';
    await setScenario('danang');
    await sleep(25_000);
    const ingestion = await containerState('ingestion-worker');
    results['ingestionDuringOutage'] = ingestion;
    if (ingestion.status !== 'running') {
      results['finding'] = 'ingestion-worker exited when started during the outage';
      method = 'worker started after the broker returned';
    }

    await putSubscription(request, user.accessToken, 'quynhon');
    await sleep(Math.max(0, 60_000 - (Date.now() - stoppedAt)));
    await stack(['start', 'rabbitmq']);
    results['brokerHealthyAfterMs'] = await waitBrokerHealthy();
    const healthyAt = Date.now();
    if (method === 'worker started after the broker returned') {
      await setScenario('danang');
    }

    results['method'] = method;
    const bound = await firstSeen(consumersBound, 120_000);
    results['consumersBoundMs'] = bound === -1 ? -1 : bound - healthyAt;
    expect.soft(bound !== -1 && bound - healthyAt <= 60_000, 'd1.2 consumers back <= 60 s').toBe(true);

    const synced = await firstSeen(async () => (await dbCount('notification_db', `select count(*) from subscriptions where user_id='${userId}' and enabled`)) === 2, 120_000);
    results['subscriptionSyncedMs'] = synced === -1 ? -1 : synced - healthyAt;
    expect.soft(synced !== -1 && synced - healthyAt <= 90_000, 'd1.3 synced <= 90 s').toBe(true);

    await expect.poll(() => mailCount(request, user.email), { timeout: 180_000, intervals: [500] }).toBe(2);
    await waitCycles('danang', 3);
    const after = await alertEvents('danang');
    expect.soft(after.raised - eventsBefore.raised, 'd1.4 two raised').toBe(2);
    expect.soft(await notificationCount(userId), 'd1.4 notifications').toBe(2);
    expect.soft(await mailCount(request, user.email), 'd1.4 mails').toBe(2);

    expect.soft(await errorQueueTotal(), 'd1.5 no new _error').toBe(errorsBefore);
    expect.soft(await dbCount('identity_db', 'select count(*) from users where published_version < version'), 'd1.5 outbox drained').toBe(0);

    sampling = false;
    await sampler;
    results['healthSamples'] = samples.length;
    results['healthNon200'] = Object.fromEntries(Object.keys(HEALTH_PORT).map(service => [service, samples.filter(([, s]) => s[service] !== 200).length]));
    const states = await Promise.all(ALL_SERVICES.map(async service => [service, (await containerState(service)).status] as const));
    expect.soft(states.filter(([, status]) => status !== 'running'), 'd1.1 nothing exited').toEqual([]);
  } finally {
    await testInfo.attach('outage', { contentType: 'application/json', body: JSON.stringify(results) });
  }
});
