// Kiem toan b (docs/system-test-plan.md §3b): luong that Ingestion -> Environmental -> Alert -> Notification -> MailHog -> giao dien. KHONG dung publish-event.
// Kich hoat bang Ingestion:Scenario (Ha Noi aqi=162, humidity=92) qua bien shell, tao lai worker bang .tmp/st.sh.
// Dang ky dung 2 luat: uv-very-high tu kich hoat ban ngay (plan §3b). Du lieu: mot tai khoan e2e-s2-*@test.invalid moi lan chay.
import { expect, test } from '@playwright/test';
import { GATEWAY, signIn } from './support';
import { REGION_ID, activeAlerts, alertEvents, clearScenario, dbAsync, dbCount, errorQueueTotal, firstSeen, mailCount, newSubscriber, notificationCount, queues, requireSystemTest, scenarioReadings, setScenario, waitCycles } from './st-support';

requireSystemTest();

interface Metric {
  metric: string;
  value: number | null;
  source: string | null;
}

test('b: an Ingestion scenario reaches the mailbox and the browser exactly once', async ({ page, request }, testInfo) => {
  test.setTimeout(1_200_000);
  const results: Record<string, unknown> = {};
  try {
    const user = await newSubscriber(request, 's2', ['hanoi']);
    expect(await activeAlerts('hanoi'), 'precondition: no active alert for the two rules').toBe(0);
    const eventsBefore = await alertEvents('hanoi');
    const scenarioBefore = await scenarioReadings('hanoi');
    const errorsBefore = await errorQueueTotal();
    const userId = user.user.id;

    await signIn(page, user.email);
    await page.goto('/notifications');
    await expect(page.locator('main h1')).toHaveText('Notifications');

    // Moi chang tham do rieng, cung dong ho client. Bat dau truoc khi tao lai worker.
    const legs = {
      L1_environmental: firstSeen(async () => (await scenarioReadings('hanoi')) >= scenarioBefore + 2, 120_000),
      L2_alert: firstSeen(async () => (await activeAlerts('hanoi')) === 2, 120_000),
      L3_notification: firstSeen(async () => (await notificationCount(userId)) === 2, 120_000),
      L4_mail: firstSeen(async () => (await mailCount(request, user.email)) === 2, 120_000),
    };
    await setScenario('hanoi');
    const seen = { L1: await legs.L1_environmental, L2: await legs.L2_alert, L3: await legs.L3_notification, L4: await legs.L4_mail };
    const recordedAt = new Date((await dbAsync('environmental_db', `select max(recorded_at) from readings where region_id='${REGION_ID.hanoi}' and source='scenario'`))[0]!.replace(' ', 'T').replace(/\+00$/, 'Z')).getTime();
    results['legs'] = { ...seen, recordedAtEpoch: recordedAt, L1ms: seen.L1 - recordedAt, L2ms: seen.L2 - seen.L1, L3ms: seen.L3 - seen.L2, L4ms: seen.L4 - seen.L3, totalMs: seen.L4 - recordedAt };

    // b4: huy hieu trong <= 75 s ke tu khi co dong notifications.
    await expect(page.locator('span.badge[role="img"]')).toHaveText('2', { timeout: 75_000 });
    results['L5ms'] = Date.now() - seen.L3;

    const current = await request.get(`${GATEWAY}/api/environmental/regions/hanoi/current`);
    const metrics = ((await current.json()) as { metrics: Metric[] }).metrics;
    const of = (name: string) => metrics.find(m => m.metric === name)!;
    expect.soft(of('aqi').value, 'b1 aqi').toBe(162);
    expect.soft(of('humidity').value, 'b1 humidity').toBe(92);
    expect.soft(of('aqi').source, 'b1 source').toBe('scenario');

    const after = await alertEvents('hanoi');
    expect.soft(after.raised - eventsBefore.raised, 'b2 two raised').toBe(2);

    expect.soft(await notificationCount(userId), 'b3 notifications').toBe(2);
    expect.soft(await mailCount(request, user.email), 'b3 mails').toBe(2);
    const inbox = await request.get(`${GATEWAY}/api/notifications?limit=20`, { headers: { Authorization: `Bearer ${user.accessToken}` } });
    const items = ((await inbox.json()) as { items: Array<{ rule: { code: string }; region: { slug: string }; conditions: Array<{ metric: string; value: number }> }> }).items;
    expect.soft(items.map(i => i.rule.code).sort(), 'b3 rules').toEqual(['aqi-unhealthy', 'respiratory-risk']);
    expect.soft(items.every(i => i.region.slug === 'hanoi'), 'b3 region').toBe(true);
    expect.soft(items.every(i => i.conditions.some(c => c.metric === 'aqi' && c.value === 162)), 'b3 value').toBe(true);

    await page.reload();
    await expect.soft(page.locator('ul.inbox > li'), 'b3 UI rows').toHaveCount(2);

    // b7 duoc danh gia tren so do, b5 tren chu ky Ingestion that.
    expect.soft((results['legs'] as { totalMs: number }).totalMs, 'b7 L1-L4 <= 15 s').toBeLessThanOrEqual(15_000);
    const lastSeen = () => dbAsync('alert_db', `select max(last_seen) from active_alerts where region_id='${REGION_ID.hanoi}'`);
    const seenBefore = await lastSeen();
    await waitCycles('hanoi', 5);
    const later = await alertEvents('hanoi');
    expect.soft(later.raised - eventsBefore.raised, 'b5 still two raised').toBe(2);
    expect.soft(await notificationCount(userId), 'b5 notifications').toBe(2);
    expect.soft(await mailCount(request, user.email), 'b5 mails').toBe(2);
    expect.soft(await lastSeen(), 'b5 Alert keeps receiving').not.toEqual(seenBefore);

    await expect.poll(async () => (await queues()).filter(q => !q.name.endsWith('_error')).every(q => q.messages === 0), { timeout: 30_000, message: 'b6 queues drain' }).toBe(true);
    expect.soft(await errorQueueTotal(), 'b6 no new _error').toBe(errorsBefore);

    // b8: tat kich ban, resolve khong gui gi.
    await clearScenario();
    await expect.poll(() => activeAlerts('hanoi'), { timeout: 60_000 }).toBe(0);
    const end = await alertEvents('hanoi');
    expect.soft(end.resolved - eventsBefore.resolved, 'b8 two resolved').toBe(2);
    await waitCycles('hanoi', 1);
    expect.soft(await mailCount(request, user.email), 'b8 no new mail').toBe(2);
    expect.soft(await dbCount('notification_db', `select count(*) from notifications where user_id='${userId}'`), 'b8 no new notification').toBe(2);
  } finally {
    await testInfo.attach('flow', { contentType: 'application/json', body: JSON.stringify(results) });
  }
});
