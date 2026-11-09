// Buoc 3c, muc 1-3: dang ky -> dang nhap -> dang ky vung -> canh bao that -> huy hieu hai tab -> mail -> hop thu, doi chieu voi DB.
// Tieu chi: xem docs/frontend-design.md Buoc 3c. So do duoc dinh kem ket qua, test dung expect.soft de cac buoc doc lap van chay tiep.
// Du lieu: mot tai khoan e2e-c1-*@test.invalid, cac canh bao Ha Noi qua publish-event (alert, composite; khong measurement). Don: e2e/README.md.
import { expect, test, type Locator, type Page } from '@playwright/test';
import { PASSWORD, db, publishAlert, publishComposite, readSession, setHidden, uniqueEmail } from './support';

const badge = async (page: Page): Promise<string> => {
  const element = page.locator('span.badge[role="img"]');
  return (await element.count()) > 0 ? (await element.first().textContent())!.trim() : '0';
};

async function countPolls(page: Page): Promise<{ n: number }> {
  const box = { n: 0 };
  await page.route('**/api/notifications/unread-count', route => {
    if (route.request().method() === 'GET') {
      box.n++;
    }

    return route.continue();
  });
  return box;
}

interface Row {
  id: string;
  readAt: string;
}

test('a new user subscribes, receives real alerts and works through the inbox', async ({ context, request }, testInfo) => {
  test.setTimeout(600_000);
  const results: Record<string, unknown> = {};
  try {
    // 1. Dang ky, /login dien san email, dang nhap, dang ky Ha Noi.
    const a = await context.newPage();
    const email = uniqueEmail('c1');
    await a.goto('/register');
    await a.getByLabel('Email').fill(email);
    await a.getByLabel('Display name').fill('C1 Person');
    await a.getByLabel('Password').fill(PASSWORD);
    await a.getByRole('button', { name: 'Create account' }).click();
    await expect(a).toHaveURL(/\/login/);
    await expect.soft(a.getByText('Account created. Sign in to continue.')).toBeVisible();
    await expect.soft(a.getByLabel('Email')).toHaveValue(email);
    await a.getByLabel('Password').fill(PASSWORD);
    await a.getByRole('button', { name: 'Sign in' }).click();
    await expect(a.getByRole('button', { name: 'Sign out' })).toBeVisible();

    await a.goto('/subscriptions');
    await a.getByLabel('Region', { exact: true }).selectOption({ label: 'Hanoi, Vietnam' });
    await a.getByRole('button', { name: 'Save', exact: true }).click();
    await expect(a.getByText('Saved. Changes take effect within a few seconds.')).toBeVisible();
    await expect.soft(a.getByRole('rowheader', { name: 'Hanoi' })).toBeVisible();
    const userId = ((await readSession(a)) as unknown as { user: { id: string } }).user.id;
    const savedAt = Date.now();
    await expect.poll(() => db('notification_db', `select count(*) from subscriptions where user_id='${userId}' and enabled`)[0], { timeout: 30_000, intervals: [200] }).toBe('1');
    results['syncMs'] = Date.now() - savedAt;

    // 2. Canh bao that, hai tab.
    const b = await context.newPage();
    await b.goto('/');
    await expect(b.getByRole('button', { name: 'Sign out' })).toBeVisible();
    const pollsA = await countPolls(a);
    const pollsB = await countPolls(b);

    const measure = async (expected: string, publish: () => void) => {
      const before = { a: pollsA.n, b: pollsB.n };
      const t0 = Date.now();
      publish();
      const until = async (page: Page) => {
        await expect.poll(() => badge(page), { timeout: 150_000, intervals: [200] }).toBe(expected);
        return Date.now() - t0;
      };
      const [tabA, tabB] = await Promise.all([until(a), until(b)]);
      return { expected, tabAms: tabA, tabBms: tabB, pollsA: pollsA.n - before.a, pollsB: pollsB.n - before.b };
    };

    results['alert'] = await measure('1', () => publishAlert('hanoi', new Date().toISOString()));
    results['composite'] = await measure('2', () => publishComposite('hanoi', new Date().toISOString()));
    results['pollsTotal'] = { a: pollsA.n, b: pollsB.n };
    expect.soft(Math.min(pollsA.n, pollsB.n), 'only one tab polls').toBe(0);

    const leaderIsA = pollsA.n >= pollsB.n;
    const leader = leaderIsA ? a : b;
    const follower = leaderIsA ? b : a;
    const leaderPolls = leaderIsA ? pollsA : pollsB;
    const followerPolls = leaderIsA ? pollsB : pollsA;

    await setHidden(leader, true);
    let startLeader = leaderPolls.n;
    let startFollower = followerPolls.n;
    await a.waitForTimeout(75_000);
    results['leaderHidden75s'] = { leader: leaderPolls.n - startLeader, follower: followerPolls.n - startFollower };
    expect.soft(leaderPolls.n - startLeader, 'a hidden tab stops polling').toBe(0);
    expect.soft(followerPolls.n - startFollower, 'the other tab takes over').toBeGreaterThan(0);

    await setHidden(follower, true);
    startLeader = leaderPolls.n;
    startFollower = followerPolls.n;
    await a.waitForTimeout(75_000);
    results['allHidden75s'] = { leader: leaderPolls.n - startLeader, follower: followerPolls.n - startFollower };
    expect.soft(leaderPolls.n - startLeader + followerPolls.n - startFollower, 'all hidden, nobody polls').toBe(0);
    await setHidden(a, false);
    await setHidden(b, false);

    let subjects: string[] = [];
    await expect
      .poll(
        async () => {
          const response = await request.get(`http://localhost:8025/api/v2/search?kind=to&query=${encodeURIComponent(email)}&limit=50`);
          const body = (await response.json()) as { items: Array<{ Content: { Headers: { Subject: string[] } } }> };
          subjects = body.items.map(item => item.Content.Headers.Subject[0]!);
          return subjects.length;
        },
        { timeout: 20_000 },
      )
      .toBeGreaterThanOrEqual(2);
    results['mails'] = subjects;
    results['deliveriesAfterStep2'] = db('notification_db', `select status, count(*) from notification_deliveries d join notifications n on n.id=d.notification_id where n.user_id='${userId}' group by 1 order by 1`);
    await b.close();

    // 3. Hop thu.
    const rows = (): Row[] =>
      db('notification_db', `select id, coalesce(read_at::text,'') from notifications where user_id='${userId}' order by created_at desc, id desc`).map(line => {
        const [id, readAt] = line.split('|');
        return { id: id!, readAt: readAt ?? '' };
      });
    const list: Locator = a.locator('ul.inbox > li');
    const loadMore = a.getByRole('button', { name: 'Load more' });
    const unreadOf = () => list.evaluateAll(items => items.map(item => item.querySelector('.state') !== null));
    const loadEverything = async () => {
      while ((await loadMore.count()) > 0) {
        const before = await list.count();
        await loadMore.click();
        await expect.poll(() => list.count()).toBeGreaterThan(before);
      }
    };
    const compareAll = async (label: string) => {
      await loadEverything();
      const ui = await unreadOf();
      const database = rows();
      const mismatches = database.filter((row, i) => (row.readAt === '') !== ui[i]).length;
      results[`compare:${label}`] = { ui: ui.length, db: database.length, unreadUi: ui.filter(Boolean).length, unreadDb: database.filter(row => row.readAt === '').length, mismatches };
      expect.soft(ui.length, `${label}: same row count`).toBe(database.length);
      expect.soft(mismatches, `${label}: read state per row`).toBe(0);
    };

    const base = Date.now();
    for (let i = 1; i <= 25; i++) {
      publishAlert('hanoi', new Date(base - i * 60_000).toISOString(), 160 + (i % 20));
    }

    await expect.poll(() => rows().length, { timeout: 30_000 }).toBe(27);
    results['deliveriesAfterBurst'] = db('notification_db', `select status, count(*) from notification_deliveries d join notifications n on n.id=d.notification_id where n.user_id='${userId}' group by 1 order by 1`);

    const pollsAtLoad = pollsA.n;
    await a.goto('/notifications');
    await expect(list).toHaveCount(20);
    await expect.soft(loadMore).toBeVisible();
    await compareAll('initial');
    results['afterLoadMore'] = await list.count();

    await list.first().getByRole('button', { name: 'Mark as read' }).click();
    await expect.soft(list.first().locator('.state')).toHaveCount(0);
    await expect.poll(() => rows()[0]!.readAt !== '').toBe(true);
    await compareAll('after mark one');

    await a.getByLabel('Unread only').check();
    await expect(list).toHaveCount(20);
    await loadEverything();
    results['unreadFilter'] = { rows: await list.count(), allUnread: (await unreadOf()).every(Boolean) };
    expect.soft(await list.count()).toBe(26);
    await a.getByLabel('Unread only').uncheck();
    await expect(list).toHaveCount(20);

    // Lan tham do dau sau khi tai trang chi lam moc, khong tinh la tang (ca nay rieng o c03): doi no xong moi phat.
    await expect.poll(() => pollsA.n, { timeout: 75_000 }).toBeGreaterThan(pollsAtLoad);
    await a.waitForTimeout(500);
    const firstBefore = await list.first().textContent();
    const publishedAt = Date.now();
    publishAlert('hanoi', new Date().toISOString(), 171);
    await expect.poll(() => rows().length, { timeout: 30_000 }).toBe(28);
    const refresh = a.locator('.new-items[aria-live="polite"]').getByRole('button', { name: /new notification/ });
    await expect(refresh).toBeVisible({ timeout: 90_000 });
    results['newButton'] = { afterMs: Date.now() - publishedAt, text: await refresh.textContent() };
    await expect.soft(refresh).toHaveText('1 new notification — Refresh');
    await expect.soft(list).toHaveCount(20);
    expect.soft(await list.first().textContent(), 'the list must not refresh itself').toBe(firstBefore);

    await refresh.click();
    await expect.poll(() => list.first().textContent()).not.toBe(firstBefore);
    await expect.soft(a.locator('main h1')).toBeFocused();
    await expect.soft(refresh).toHaveCount(0);

    const bodies: string[] = [];
    await a.route('**/api/notifications/read-all', route => {
      if (route.request().method() === 'POST') {
        bodies.push(route.request().postData() ?? '');
      }

      return route.continue();
    });
    const newestShown = rows()[0]!.id;
    publishAlert('hanoi', new Date().toISOString(), 172);
    await expect.poll(() => rows().length, { timeout: 30_000 }).toBe(29);
    const late = rows()[0]!.id;
    await a.getByRole('button', { name: 'Mark all as read' }).click();
    await expect.poll(() => bodies.length).toBe(1);
    expect.soft(JSON.parse(bodies[0]!)).toEqual({ upTo: newestShown });
    await expect.poll(() => rows().filter(row => row.readAt === '').map(row => row.id), { timeout: 15_000 }).toEqual([late]);
    await expect.poll(() => list.first().locator('.state').count()).toBe(1);
    await compareAll('after read-all');
    results['readAll'] = { upToIsNewestShown: JSON.parse(bodies[0]!).upTo === newestShown, lateStaysUnread: rows().find(row => row.id === late)!.readAt === '' };
    await expect.poll(() => badge(a), { timeout: 80_000 }).toBe('1');
    results['badgeAfterReadAll'] = await badge(a);
    results['deliveriesFinal'] = db('notification_db', `select status, count(*) from notification_deliveries d join notifications n on n.id=d.notification_id where n.user_id='${userId}' group by 1 order by 1`);
  } finally {
    await testInfo.attach('journey', { contentType: 'application/json', body: JSON.stringify(results) });
  }
});
