// B11. Tham do so chua doc voi 3 tab.
// Tieu chi dat: trong 130 s chi mot tab goi (toi da 3 yeu cau); an tab dai dien thi tab khac nhan vai tro; an het thi khong con yeu cau.
// Du lieu: mot tai khoan e2e-b11-*@test.invalid. Don: e2e/README.md.
// `setHidden` chi mo phong: Playwright khong an duoc tab that.
import { expect, test } from '@playwright/test';
import { countRequests, newSignedInUser, setHidden } from './support';

const isCount = (url: string) => url.endsWith('/api/notifications/unread-count');

test('only one of three tabs polls, and hidden tabs stop', async ({ context, request }, testInfo) => {
  test.setTimeout(420_000);
  const first = await context.newPage();
  await newSignedInUser(first, request, 'b11');
  const pages = [first, await context.newPage(), await context.newPage()];
  await Promise.all(pages.slice(1).map(page => page.goto('/')));

  const polls = countRequests(context, url => isCount(url));
  await first.waitForTimeout(130_000);
  const visible = polls();
  expect(polls()).toBeLessThanOrEqual(3);
  expect(polls()).toBeGreaterThanOrEqual(2);

  for (const page of pages) {
    await setHidden(page, true);
  }

  const atHide = polls();
  await first.waitForTimeout(130_000);
  expect(polls()).toBe(atHide);

  await setHidden(pages[1]!, false);
  await expect.poll(polls, { timeout: 70_000 }).toBeGreaterThan(atHide);
  await testInfo.attach('polls', { contentType: 'application/json', body: JSON.stringify({ visible130s: visible, atHide, afterShow: polls() }) });
});
