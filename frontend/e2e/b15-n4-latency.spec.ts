// B15. N4: khoang ~51 ms khi client ghi header va body thanh hai lan TCP. Xac nhan hoac bac bo tren trinh duyet that.
// Giao thuc (§8.3), dat TRUOC khi do:
//   - performance.now() quanh fetch trong trang, sau khi preflight da vao cache.
//   - POST /api/notifications/read-all co than, so voi GET /api/notifications/unread-count, xen ke.
//   - n = 150 moi nhom. Chay tren Edge va Chrome (E2E_CHANNEL=chrome).
//   - Chenh trung vi >= 30 ms: XAC NHAN. < 10 ms: BAC BO. O giua: KHONG KET LUAN.
// Spec nay khong co dung / sai: no ghi ket qua vao test report. Khong dung Resource Timing vi Gateway khong gui Timing-Allow-Origin.
// Du lieu: mot tai khoan e2e-b15-*@test.invalid, mot subscription, mot canh bao qua publish-event. Don: e2e/README.md.
// Can GATEWAY_RATE_ACCOUNT=6000 dat trong shell cua lenh docker compose up (300 yeu cau vuot 120 / phut).
import { expect, test } from '@playwright/test';
import { GATEWAY, login, publishAlert, register, signIn, subscribe, uniqueEmail } from './support';

const SAMPLES = 150;
const WARM_UP = 5;

function median(values: readonly number[]): number {
  const sorted = [...values].sort((a, b) => a - b);
  const mid = Math.floor(sorted.length / 2);
  return sorted.length % 2 === 0 ? (sorted[mid - 1]! + sorted[mid]!) / 2 : sorted[mid]!;
}

test('N4: POST with a body against a GET, in a real browser', async ({ page, request }, testInfo) => {
  test.setTimeout(420_000);
  const email = uniqueEmail('b15');
  await register(request, email);
  const tokens = await login(request, email);
  await subscribe(request, tokens.accessToken, 'danang');
  await page.waitForTimeout(10_000);
  publishAlert('danang', new Date().toISOString());

  await signIn(page, email);
  const listResponse = await request.get(`${GATEWAY}/api/notifications?limit=1`, { headers: { Authorization: `Bearer ${tokens.accessToken}` } });
  const list = (await listResponse.json()) as { items: Array<{ id: string }> };
  expect(list.items.length, 'needs one notification').toBe(1);

  const result = await page.evaluate(
    async ({ base, token, upTo, samples, warmUp }) => {
      const auth = { Authorization: `Bearer ${token}` };
      const post = () => fetch(`${base}/api/notifications/read-all`, { method: 'POST', headers: { ...auth, 'Content-Type': 'application/json' }, body: JSON.stringify({ upTo }) });
      const get = () => fetch(`${base}/api/notifications/unread-count`, { headers: auth });
      const timed = async (call: () => Promise<Response>) => {
        const start = performance.now();
        const response = await call();
        await response.arrayBuffer();
        return { ms: performance.now() - start, status: response.status };
      };

      for (let i = 0; i < warmUp; i++) {
        await timed(post);
        await timed(get);
      }

      const posts: number[] = [];
      const gets: number[] = [];
      let bad = 0;
      for (let i = 0; i < samples; i++) {
        const p = await timed(post);
        const g = await timed(get);
        posts.push(p.ms);
        gets.push(g.ms);
        bad += p.status === 200 && g.status === 200 ? 0 : 1;
      }

      return { posts, gets, bad };
    },
    { base: GATEWAY, token: tokens.accessToken, upTo: list.items[0]!.id, samples: SAMPLES, warmUp: WARM_UP },
  );

  expect(result.bad, 'every sample must be a 200').toBe(0);
  expect(result.posts).toHaveLength(SAMPLES);

  const postMedian = median(result.posts);
  const getMedian = median(result.gets);
  const difference = postMedian - getMedian;
  const verdict = difference >= 30 ? 'CONFIRMED' : difference < 10 ? 'REFUTED' : 'INCONCLUSIVE';
  await testInfo.attach('n4-result', { contentType: 'application/json', body: JSON.stringify({ channel: testInfo.project.use.channel, n: SAMPLES, postMedian, getMedian, difference, verdict }, null, 2) });
});
