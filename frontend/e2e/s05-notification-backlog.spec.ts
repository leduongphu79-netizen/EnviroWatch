// Kiem toan d2 (docs/system-test-plan.md §3d): dung notification-worker, canh bao tich trong queue, bat lai xu ly dung mot lan.
// Du lieu: tai khoan e2e-s5-*@test.invalid, vung Da Lat. Chay sau s04 (kich ban doi sang vung nay).
import { expect, test } from '@playwright/test';
import { activeAlerts, alertEvents, dbCount, firstSeen, mailCount, newSubscriber, notificationCount, queues, requireSystemTest, setScenario, stack, waitCycles, waitHealthy } from './st-support';

requireSystemTest();

const backlog = async () => (await queues()).find(q => q.name === 'notification-alerts')?.messages ?? -1;
const readingCount = () => dbCount('environmental_db', 'select count(*) from readings');

test('d2: alerts wait in the queue while Notification is down and are delivered once', async ({ request }, testInfo) => {
  test.setTimeout(600_000);
  const results: Record<string, unknown> = {};
  try {
    const user = await newSubscriber(request, 's5', ['dalat']);
    const userId = user.user.id;
    const eventsBefore = await alertEvents('dalat');

    await stack(['stop', 'notification-worker']);
    const readingsBefore = await readingCount();
    await setScenario('dalat');
    await expect.poll(() => activeAlerts('dalat'), { timeout: 90_000 }).toBe(2);
    await expect.poll(backlog, { timeout: 30_000, message: 'd2.1 two messages held' }).toBe(2);
    await waitCycles('dalat', 1);
    results['readingsGrown'] = (await readingCount()) - readingsBefore;
    expect.soft(await readingCount() - readingsBefore, 'd2.3 ingestion, environmental keep working').toBeGreaterThanOrEqual(364);

    await stack(['start', 'notification-worker']);
    const startedAt = Date.now();
    await waitHealthy('notification-worker');
    const drained = await firstSeen(async () => (await backlog()) === 0 && (await notificationCount(userId)) === 2, 60_000);
    results['drainMs'] = drained === -1 ? -1 : drained - startedAt;
    expect.soft(drained !== -1 && drained - startedAt <= 30_000, 'd2.2 backlog drained <= 30 s').toBe(true);

    await expect.poll(() => mailCount(request, user.email), { timeout: 30_000 }).toBe(2);
    await waitCycles('dalat', 3);
    const after = await alertEvents('dalat');
    expect.soft(after.raised - eventsBefore.raised, 'd2.2 two raised').toBe(2);
    expect.soft(await notificationCount(userId), 'd2.2 notifications').toBe(2);
    expect.soft(await mailCount(request, user.email), 'd2.2 mails').toBe(2);
  } finally {
    await testInfo.attach('backlog', { contentType: 'application/json', body: JSON.stringify(results) });
  }
});
