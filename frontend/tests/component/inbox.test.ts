// @vitest-environment jsdom
import { flushPromises, mount } from '@vue/test-utils';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { defineComponent, nextTick } from 'vue';
import { createMemoryHistory, type RouteRecordRaw } from 'vue-router';
import type { NotificationItem, NotificationPage } from '../../src/api/types';
import { ServicesKey } from '../../src/app/services';
import { wireUnreadPolling } from '../../src/app/unreadWiring';
import UnreadBadge from '../../src/components/UnreadBadge.vue';
import { useInbox } from '../../src/composables/useInbox';
import { createAppRouter } from '../../src/router';
import NotificationsView from '../../src/views/NotificationsView.vue';
import notificationsViewSource from '../../src/views/NotificationsView.vue?raw';
import { notification } from '../fixtures/handoff';
import { FakeBroadcastHub, flush } from '../fakes';
import { jsonResponse, makeServices, type Call, type Handler, type TestServices } from '../helpers/services';

const blank = defineComponent({ template: '<div />' });
const routes: RouteRecordRaw[] = [
  { path: '/', name: 'map', component: blank },
  { path: '/notifications', name: 'notifications', component: blank },
];

const item = (n: number, over: Partial<NotificationItem> = {}): NotificationItem => ({ ...notification, id: `00000000-0000-4000-8000-${String(n).padStart(12, '0')}`, title: `Alert ${n}`, ...over });
const problem = (code: string, status: number, headers: Record<string, string> = {}) => jsonResponse({ type: `https://envirowatch.local/problems/${code}`, title: code, status, detail: 'd', traceId: 't' }, status, headers);

interface Api {
  pages?: (path: string) => NotificationPage;
  read?: (path: string) => Response;
  readAll?: (init: RequestInit) => Response;
  unread?: () => number;
}

function api(over: Api = {}): Handler {
  return (path, init) => {
    if (path.includes('/read-all')) {
      return over.readAll ? over.readAll(init) : jsonResponse({ marked: 1 });
    }

    if (path.endsWith('/read')) {
      return over.read ? over.read(path) : jsonResponse({ ...notification, readAt: '2026-11-08T16:42:27Z' });
    }

    if (path.includes('/unread-count')) {
      return jsonResponse({ unread: over.unread ? over.unread() : 0, capped: false });
    }

    return jsonResponse(over.pages ? over.pages(path) : { items: [item(1)], nextCursor: null });
  };
}

async function mountView(handler: Handler, attachTo: Element = document.body) {
  const t = makeServices(handler);
  t.signIn();
  const router = createAppRouter(createMemoryHistory(), () => t.services.store.read(), routes);
  const wrapper = mount(NotificationsView, { attachTo, global: { plugins: [router], provide: { [ServicesKey as symbol]: t.services } } });
  await flushPromises();
  return { ...t, wrapper };
}

const lists = (calls: Call[]) => calls.filter(c => c.path.startsWith('/api/notifications?'));
const button = (wrapper: ReturnType<typeof mount>, text: string) => wrapper.findAll('button').find(b => b.text() === text);

afterEach(() => {
  document.body.innerHTML = '';
});

describe('NotificationsView list', () => {
  it('asks for the first page with limit 20', async () => {
    const { wrapper, calls } = await mountView(api());

    expect(lists(calls)[0]!.path).toBe('/api/notifications?limit=20');
    wrapper.unmount();
  });

  it('shows title, region and the body as text', async () => {
    const { wrapper } = await mountView(api());

    expect(wrapper.find('h2').text()).toBe('Alert 1');
    expect(wrapper.text()).toContain('Da Nang');
    expect(wrapper.find('.body').text()).toContain('Unhealthy air quality has been detected');
    wrapper.unmount();
  });

  it('keeps the line breaks of the plain-text body', () => {
    expect(notificationsViewSource).toMatch(/\.body \{[^}]*white-space: pre-wrap;/);
    expect(notificationsViewSource).toContain('<p class="body">{{ item.body }}</p>');
  });

  it('never parses server text as HTML', async () => {
    const xss = '<img src=x onerror=alert(1)>';
    const { wrapper } = await mountView(api({ pages: () => ({ items: [item(1, { title: xss, body: xss, region: { slug: 'a', name: xss, country: xss } })], nextCursor: null }) }));

    expect(wrapper.find('img').exists()).toBe(false);
    expect(wrapper.find('.body').text()).toBe(xss);
    wrapper.unmount();
  });

  it('says so when empty, and disables mark-all', async () => {
    const { wrapper } = await mountView(api({ pages: () => ({ items: [], nextCursor: null }) }));

    expect(wrapper.text()).toContain('No notifications.');
    expect(button(wrapper, 'Mark all as read')!.attributes('disabled')).toBeDefined();
    wrapper.unmount();
  });

  it('has no Load more on the last page', async () => {
    const { wrapper } = await mountView(api());

    expect(button(wrapper, 'Load more')).toBeUndefined();
    wrapper.unmount();
  });

  it('loads the next page with the opaque cursor, and appends', async () => {
    const { wrapper, calls } = await mountView(api({ pages: path => (path.includes('cursor=') ? { items: [item(2)], nextCursor: null } : { items: [item(1)], nextCursor: 'opaque/+cursor' }) }));

    await button(wrapper, 'Load more')!.trigger('click');
    await flushPromises();

    expect(new URL(lists(calls)[1]!.path, 'http://x').searchParams.get('cursor')).toBe('opaque/+cursor');
    expect(wrapper.findAll('h2').map(h => h.text())).toEqual(['Alert 1', 'Alert 2']);
    expect(button(wrapper, 'Load more')).toBeUndefined();
    wrapper.unmount();
  });

  it('reloads from the start on invalid-cursor', async () => {
    let n = 0;
    const { wrapper, calls } = await mountView((path, init) => {
      if (path.startsWith('/api/notifications?')) {
        n++;
        return n === 2 ? problem('invalid-cursor', 400) : jsonResponse({ items: [item(1)], nextCursor: 'c' });
      }

      return api()(path, init);
    });

    await button(wrapper, 'Load more')!.trigger('click');
    await flushPromises();

    expect(lists(calls)).toHaveLength(3);
    expect(lists(calls)[2]!.path).not.toContain('cursor=');
    expect(wrapper.find('[role="alert"]').exists()).toBe(false);
    wrapper.unmount();
  });

  it('filters by unread, restarting from the first page', async () => {
    const { wrapper, calls } = await mountView(api());

    await wrapper.find('input[type="checkbox"]').setValue(true);
    await flushPromises();

    expect(lists(calls).at(-1)!.path).toBe('/api/notifications?limit=20&unread=true');
    wrapper.unmount();
  });

  it('keeps the unread filter while loading more', async () => {
    const { wrapper, calls } = await mountView(api({ pages: path => (path.includes('cursor=') ? { items: [], nextCursor: null } : { items: [item(1)], nextCursor: 'c' }) }));
    await wrapper.find('input[type="checkbox"]').setValue(true);
    await flushPromises();

    await button(wrapper, 'Load more')!.trigger('click');
    await flushPromises();

    expect(lists(calls).at(-1)!.path).toContain('unread=true');
    expect(lists(calls).at(-1)!.path).toContain('cursor=c');
    wrapper.unmount();
  });

  it('aborts the list request when leaving', async () => {
    const t = await mountView(() => new Promise(() => undefined));
    const signal = lists(t.calls)[0]!.init.signal as AbortSignal;

    t.wrapper.unmount();

    expect(signal.aborted).toBe(true);
  });

  it('shows errors with a reference', async () => {
    const { wrapper } = await mountView(() => problem('upstream-unavailable', 502));

    expect(wrapper.find('[role="alert"]').text()).toContain('not reachable');
    wrapper.unmount();
  });

  it('counts down on 429 and locks actions', async () => {
    const { wrapper } = await mountView(api({ readAll: () => problem('too-many-requests', 429, { 'Retry-After': '60' }) }));

    await button(wrapper, 'Mark all as read')!.trigger('click');
    await flushPromises();

    expect(wrapper.find('[role="alert"]').text()).toContain('Try again in 60 s.');
    expect(button(wrapper, 'Mark all as read')!.attributes('disabled')).toBeDefined();
    expect(button(wrapper, 'Mark as read')!.attributes('disabled')).toBeDefined();
    wrapper.unmount();
  });
});

describe('Load more while the list is loading', () => {
  const more = (wrapper: ReturnType<typeof mount>) => button(wrapper, 'Load more')!;
  const cursorCalls = (calls: Call[]) => lists(calls).filter(c => c.path.includes('cursor='));
  const page = (next: string | null, ...ids: number[]): Response => jsonResponse({ items: ids.map(id => item(id)), nextCursor: next });

  /** Lan tai dau tra loi ngay va con trang sau; moi lan tai danh sach ve sau cho test tu tra loi. */
  function heldAfterFirst() {
    const held: Array<(r: Response) => void> = [];
    let n = 0;
    const handler: Handler = (path, init) => {
      if (!path.startsWith('/api/notifications?')) {
        return api()(path, init);
      }

      return ++n === 1 ? page('c', 1) : new Promise<Response>(resolve => held.push(resolve));
    };
    return { held, handler };
  }

  const reloadBy = {
    'the unread filter': (wrapper: ReturnType<typeof mount>) => wrapper.find('input[type="checkbox"]').setValue(true),
    'mark all as read': (wrapper: ReturnType<typeof mount>) => button(wrapper, 'Mark all as read')!.trigger('click'),
  };

  it('is unlocked and not busy when nothing is loading', async () => {
    const { handler } = heldAfterFirst();
    const { wrapper } = await mountView(handler);

    expect(more(wrapper).attributes('disabled')).toBeUndefined();
    expect(more(wrapper).attributes('aria-busy')).toBe('false');
    wrapper.unmount();
  });

  it.each(Object.keys(reloadBy) as Array<keyof typeof reloadBy>)('is locked and busy during a reload caused by %s, then unlocks', async cause => {
    const { held, handler } = heldAfterFirst();
    const { wrapper } = await mountView(handler);

    await reloadBy[cause](wrapper);
    await flushPromises();

    expect(more(wrapper).attributes('disabled')).toBeDefined();
    expect(more(wrapper).attributes('aria-busy')).toBe('true');

    held[0]!(page('d', 3));
    await flushPromises();

    expect(more(wrapper).attributes('disabled')).toBeUndefined();
    expect(more(wrapper).attributes('aria-busy')).toBe('false');
    wrapper.unmount();
  });

  it.each(Object.keys(reloadBy) as Array<keyof typeof reloadBy>)('a click during a reload caused by %s does not cancel that reload', async cause => {
    const { held, handler } = heldAfterFirst();
    const { wrapper, calls } = await mountView(handler);
    await reloadBy[cause](wrapper);
    await flushPromises();
    const reload = lists(calls).at(-1)!;

    await more(wrapper).trigger('click');
    await flushPromises();

    expect(cursorCalls(calls)).toHaveLength(0);
    expect((reload.init.signal as AbortSignal).aborted).toBe(false);

    held[0]!(page(null, 7, 8));
    await flushPromises();

    expect(wrapper.findAll('h2').map(h => h.text())).toEqual(['Alert 7', 'Alert 8']);
    expect(wrapper.find('[role="status"]').exists()).toBe(false);
    wrapper.unmount();
  });

  it('ignores loadMore itself during a reload, for a click that was already on its way', async () => {
    const { held, handler } = heldAfterFirst();
    const t = makeServices(handler);
    t.signIn();
    let inbox!: ReturnType<typeof useInbox>;
    const harness = defineComponent({
      setup() {
        inbox = useInbox(() => undefined);
        return () => null;
      },
    });
    const wrapper = mount(harness, { global: { provide: { [ServicesKey as symbol]: t.services } } });
    await inbox.loadFirst();
    const reload = inbox.loadFirst();
    await flushPromises();
    const running = lists(t.calls).at(-1)!;

    await inbox.loadMore();

    expect(cursorCalls(t.calls)).toHaveLength(0);
    expect((running.init.signal as AbortSignal).aborted).toBe(false);
    expect(inbox.loadingMore.value).toBe(false);
    expect(inbox.loading.value).toBe(true);

    held[0]!(page(null, 7));
    await reload;

    expect(inbox.items.value.map(i => i.title)).toEqual(['Alert 7']);
    expect(inbox.loading.value).toBe(false);
    wrapper.unmount();
  });

  it('unlocks after a reload fails, and the next page still loads', async () => {
    const { held, handler } = heldAfterFirst();
    const { wrapper, calls } = await mountView(handler);
    await wrapper.find('input[type="checkbox"]').setValue(true);
    await flushPromises();

    held[0]!(problem('upstream-unavailable', 502));
    await flushPromises();

    expect(wrapper.find('[role="alert"]').exists()).toBe(true);
    expect(more(wrapper).attributes('disabled')).toBeUndefined();
    expect(more(wrapper).attributes('aria-busy')).toBe('false');

    await more(wrapper).trigger('click');
    await flushPromises();
    expect(cursorCalls(calls)).toHaveLength(1);

    held[1]!(page(null, 2));
    await flushPromises();

    expect(wrapper.findAll('h2').map(h => h.text())).toEqual(['Alert 1', 'Alert 2']);
    wrapper.unmount();
  });

  it('unlocks after the latest of two overlapping reloads answers', async () => {
    const { held, handler } = heldAfterFirst();
    const { wrapper } = await mountView(handler);
    await wrapper.find('input[type="checkbox"]').setValue(true);
    await flushPromises();
    await wrapper.find('input[type="checkbox"]').setValue(false);
    await flushPromises();
    expect(more(wrapper).attributes('disabled')).toBeDefined();

    held[1]!(page('d', 4));
    await flushPromises();

    expect(more(wrapper).attributes('disabled')).toBeUndefined();
    expect(more(wrapper).attributes('aria-busy')).toBe('false');
    wrapper.unmount();
  });

  it('is locked and busy while its own page loads, then unlocks', async () => {
    const { held, handler } = heldAfterFirst();
    const { wrapper } = await mountView(handler);

    await more(wrapper).trigger('click');
    await flushPromises();

    expect(more(wrapper).attributes('disabled')).toBeDefined();
    expect(more(wrapper).attributes('aria-busy')).toBe('true');

    held[0]!(page('d', 2));
    await flushPromises();

    expect(more(wrapper).attributes('disabled')).toBeUndefined();
    expect(more(wrapper).attributes('aria-busy')).toBe('false');
    wrapper.unmount();
  });

  it('a 429 block locks it without calling it busy', async () => {
    const { wrapper } = await mountView(api({ pages: () => ({ items: [item(1)], nextCursor: 'c' }), readAll: () => problem('too-many-requests', 429, { 'Retry-After': '60' }) }));

    await button(wrapper, 'Mark all as read')!.trigger('click');
    await flushPromises();

    expect(more(wrapper).attributes('disabled')).toBeDefined();
    expect(more(wrapper).attributes('aria-busy')).toBe('false');
    wrapper.unmount();
  });
});

describe('errors from loading the list', () => {
  const alerts = (wrapper: ReturnType<typeof mount>) => wrapper.findAll('[role="alert"]');
  const page = (next: string | null, ...ids: number[]): Response => jsonResponse({ items: ids.map(id => item(id)), nextCursor: next });
  const down = () => problem('upstream-unavailable', 502);
  const slow = () => problem('upstream-timeout', 504);
  const filter = (wrapper: ReturnType<typeof mount>, on: boolean) => wrapper.find('input[type="checkbox"]').setValue(on);

  /** Moi lan tai danh sach lay mot phan hoi theo thu tu; `null` thi cho test tu tra loi. */
  function scripted(script: Array<(() => Response) | null>, over: Api = {}) {
    const held: Array<(r: Response) => void> = [];
    let n = 0;
    const others = api(over);
    const handler: Handler = (path, init) => {
      if (!path.startsWith('/api/notifications?')) {
        return others(path, init);
      }

      const next = script[n++] ?? null;
      return next === null ? new Promise<Response>(resolve => held.push(resolve)) : next();
    };
    return { held, handler };
  }

  it('disappears once the list loads again', async () => {
    const { handler } = scripted([() => page(null, 1), down, () => page(null, 2)]);
    const { wrapper } = await mountView(handler);
    await filter(wrapper, true);
    await flushPromises();
    expect(alerts(wrapper)).toHaveLength(1);

    await filter(wrapper, false);
    await flushPromises();

    expect(alerts(wrapper)).toHaveLength(0);
    expect(wrapper.find('h2').text()).toBe('Alert 2');
    wrapper.unmount();
  });

  it('a failed Load more also disappears after the list loads again', async () => {
    const { handler } = scripted([() => page('c', 1), down, () => page(null, 2)]);
    const { wrapper } = await mountView(handler);
    await button(wrapper, 'Load more')!.trigger('click');
    await flushPromises();
    expect(alerts(wrapper)).toHaveLength(1);

    await filter(wrapper, true);
    await flushPromises();

    expect(alerts(wrapper)).toHaveLength(0);
    wrapper.unmount();
  });

  it('a successful Load more clears an earlier load error', async () => {
    const { handler } = scripted([() => page('c', 1), down, () => page(null, 2)]);
    const { wrapper } = await mountView(handler);
    await button(wrapper, 'Load more')!.trigger('click');
    await flushPromises();
    expect(alerts(wrapper)).toHaveLength(1);

    await button(wrapper, 'Load more')!.trigger('click');
    await flushPromises();

    expect(alerts(wrapper)).toHaveLength(0);
    wrapper.unmount();
  });

  it('stays visible while the next load is running, without flickering', async () => {
    const { held, handler } = scripted([() => page(null, 1), down, null]);
    const { wrapper } = await mountView(handler);
    await filter(wrapper, true);
    await flushPromises();

    await filter(wrapper, false);
    await flushPromises();
    expect(alerts(wrapper)).toHaveLength(1);

    held[0]!(page(null, 2));
    await flushPromises();
    expect(alerts(wrapper)).toHaveLength(0);
    wrapper.unmount();
  });

  it('a new failure replaces the old message directly', async () => {
    const { handler } = scripted([() => page(null, 1), down, slow]);
    const { wrapper } = await mountView(handler);
    await filter(wrapper, true);
    await flushPromises();
    expect(alerts(wrapper)[0]!.text()).toContain('not reachable');

    await filter(wrapper, false);
    await flushPromises();

    expect(alerts(wrapper)).toHaveLength(1);
    expect(alerts(wrapper)[0]!.text()).toContain('took too long');
    wrapper.unmount();
  });

  it('the success of a replaced load does not clear it', async () => {
    const { held, handler } = scripted([() => page(null, 1), down, null, null]);
    const { wrapper } = await mountView(handler);
    await filter(wrapper, true);
    await flushPromises();
    await filter(wrapper, false);
    await flushPromises();
    await filter(wrapper, true);
    await flushPromises();

    held[0]!(page(null, 2));
    await flushPromises();
    expect(alerts(wrapper)).toHaveLength(1);

    held[1]!(page(null, 3));
    await flushPromises();
    expect(alerts(wrapper)).toHaveLength(0);
    wrapper.unmount();
  });

  it('a failed mark as read stays when the list loads again', async () => {
    const { handler } = scripted([() => page(null, 1), () => page(null, 1)], { read: slow });
    const { wrapper } = await mountView(handler);
    await button(wrapper, 'Mark as read')!.trigger('click');
    await flushPromises();
    expect(alerts(wrapper)[0]!.text()).toContain('took too long');

    await filter(wrapper, true);
    await flushPromises();

    expect(alerts(wrapper)).toHaveLength(1);
    expect(alerts(wrapper)[0]!.text()).toContain('took too long');
    wrapper.unmount();
  });

  it('a failed mark all as read stays when the list loads again', async () => {
    const { handler } = scripted([() => page(null, 1), () => page(null, 1)], { readAll: slow });
    const { wrapper } = await mountView(handler);
    await button(wrapper, 'Mark all as read')!.trigger('click');
    await flushPromises();
    expect(alerts(wrapper)).toHaveLength(1);

    await filter(wrapper, true);
    await flushPromises();

    expect(alerts(wrapper)[0]!.text()).toContain('took too long');
    wrapper.unmount();
  });

  it('a failed action stays when the unread poll succeeds', async () => {
    const counts = (calls: Call[]) => calls.filter(c => c.path.includes('/unread-count'));
    const t = makeServices(api({ read: slow, unread: () => 1 }));
    t.signIn();
    t.world.storage.tab().setItem('ew.unread.lastPollAt', String(t.world.clock.now()));
    wireUnreadPolling(t.services);
    await flush();
    await flushPromises();
    const router = createAppRouter(createMemoryHistory(), () => t.services.store.read(), routes);
    const wrapper = mount(NotificationsView, { attachTo: document.body, global: { plugins: [router], provide: { [ServicesKey as symbol]: t.services } } });
    await flushPromises();
    await button(wrapper, 'Mark as read')!.trigger('click');
    await flushPromises();
    expect(alerts(wrapper)).toHaveLength(1);
    const before = counts(t.calls).length;

    await t.world.clock.advance(60_000);
    await flushPromises();

    expect(counts(t.calls).length).toBeGreaterThan(before);
    expect(alerts(wrapper)).toHaveLength(1);
    t.services.poller.stop();
    wrapper.unmount();
  });

  it('a list error that replaced an action error goes on the next success', async () => {
    const { handler } = scripted([() => page(null, 1), down, () => page(null, 1)], { read: slow });
    const { wrapper } = await mountView(handler);
    await button(wrapper, 'Mark as read')!.trigger('click');
    await flushPromises();

    await filter(wrapper, true);
    await flushPromises();
    expect(alerts(wrapper)[0]!.text()).toContain('not reachable');

    await filter(wrapper, false);
    await flushPromises();

    expect(alerts(wrapper)).toHaveLength(0);
    wrapper.unmount();
  });

  it('a rate limit notice stays when the list loads', async () => {
    const { handler } = scripted([() => page(null, 1), () => page(null, 1)], { readAll: () => problem('too-many-requests', 429, { 'Retry-After': '60' }) });
    const { wrapper } = await mountView(handler);
    await button(wrapper, 'Mark all as read')!.trigger('click');
    await flushPromises();
    expect(wrapper.text()).toContain('Try again in 60 s.');

    await filter(wrapper, true);
    await flushPromises();

    expect(wrapper.text()).toContain('Try again in 60 s.');
    wrapper.unmount();
  });
});

describe('marking as read', () => {
  it('marks one by id, updates it in place and lowers the count', async () => {
    const { wrapper, calls, services } = await mountView(api({ pages: () => ({ items: [item(1, { id: notification.id })], nextCursor: null }) }));
    services.unread.apply({ unread: 3, capped: false }, 'poll');

    await button(wrapper, 'Mark as read')!.trigger('click');
    await flushPromises();

    expect(calls.find(c => c.path.endsWith('/read'))!.path).toBe(`/api/notifications/${notification.id}/read`);
    expect(button(wrapper, 'Mark as read')).toBeUndefined();
    expect(wrapper.find('.state').exists()).toBe(false);
    expect(services.unread.current.unread).toBe(2);
    wrapper.unmount();
  });

  it('offers no button on one already read', async () => {
    const { wrapper } = await mountView(api({ pages: () => ({ items: [item(1, { readAt: '2026-11-08T00:00:00Z' })], nextCursor: null }) }));

    expect(button(wrapper, 'Mark as read')).toBeUndefined();
    wrapper.unmount();
  });

  it('reloads the list on notification-not-found', async () => {
    const { wrapper, calls } = await mountView(api({ read: () => problem('notification-not-found', 404) }));

    await button(wrapper, 'Mark as read')!.trigger('click');
    await flushPromises();

    expect(lists(calls)).toHaveLength(2);
    expect(wrapper.find('[role="alert"]').exists()).toBe(false);
    wrapper.unmount();
  });

  it('uses the newest DISPLAYED notification as upTo', async () => {
    const { wrapper, calls } = await mountView(api({ pages: () => ({ items: [item(9), item(8), item(7)], nextCursor: 'more' }) }));

    await button(wrapper, 'Mark all as read')!.trigger('click');
    await flushPromises();

    const call = calls.find(c => c.path.endsWith('/read-all'))!;
    expect(JSON.parse(String(call.init.body))).toEqual({ upTo: item(9).id });
    expect(new Headers(call.init.headers).get('Content-Type')).toBe('application/json');
    wrapper.unmount();
  });

  it('does not chase a notification that arrived after the list was shown', async () => {
    let newest = 5;
    const { wrapper, calls, services } = await mountView(api({ pages: () => ({ items: [item(newest)], nextCursor: null }) }));
    newest = 6; // da den tren server, nhung danh sach chua tai lai

    await button(wrapper, 'Mark all as read')!.trigger('click');
    await flushPromises();

    expect(JSON.parse(String(calls.find(c => c.path.endsWith('/read-all'))!.init.body))).toEqual({ upTo: item(5).id });
    expect(services.unread.current.unread).toBe(0);
    wrapper.unmount();
  });

  it('lowers the count by the number marked and reloads', async () => {
    let onServer = 5;
    const { wrapper, services, calls } = await mountView(
      api({
        unread: () => onServer,
        readAll: () => {
          onServer = 3;
          return jsonResponse({ marked: 2 });
        },
      }),
    );
    await flushPromises();
    const before = lists(calls).length;

    await button(wrapper, 'Mark all as read')!.trigger('click');
    await flushPromises();

    expect(services.unread.current.unread).toBe(3);
    expect(lists(calls)).toHaveLength(before + 1);
    wrapper.unmount();
  });

  it('reloads on notification-not-found from read-all', async () => {
    const { wrapper, calls } = await mountView(api({ readAll: () => problem('notification-not-found', 404) }));

    await button(wrapper, 'Mark all as read')!.trigger('click');
    await flushPromises();

    expect(lists(calls)).toHaveLength(2);
    expect(wrapper.find('[role="alert"]').exists()).toBe(false);
    wrapper.unmount();
  });
});

describe('new notifications while the inbox is open', () => {
  const liveRegion = (wrapper: ReturnType<typeof mount>) => wrapper.find('[aria-live="polite"]');
  const refreshButton = (wrapper: ReturnType<typeof mount>) => wrapper.findAll('button').find(b => b.text().includes('Refresh'));
  const twoPages = api({ unread: () => 1, pages: path => (path.includes('cursor=') ? { items: [item(2)], nextCursor: null } : { items: [item(1)], nextCursor: 'c' }) });

  it('has the live region ready before anything arrives, with no button', async () => {
    const { wrapper } = await mountView(api({ unread: () => 1 }));

    expect(liveRegion(wrapper).exists()).toBe(true);
    expect(refreshButton(wrapper)).toBeUndefined();
    wrapper.unmount();
  });

  it('does not reload the list when the count goes up', async () => {
    const { wrapper, services, calls } = await mountView(api({ unread: () => 1 }));
    services.unread.apply({ unread: 1, capped: false }, 'poll');
    await flushPromises();
    const before = lists(calls).length;

    services.unread.apply({ unread: 2, capped: false }, 'remote');
    await flushPromises();

    expect(lists(calls)).toHaveLength(before);
    wrapper.unmount();
  });

  it('keeps pages loaded with Load more when the count goes up', async () => {
    const { wrapper, services } = await mountView(twoPages);
    services.unread.apply({ unread: 1, capped: false }, 'poll');
    await button(wrapper, 'Load more')!.trigger('click');
    await flushPromises();
    expect(wrapper.findAll('h2')).toHaveLength(2);

    services.unread.apply({ unread: 2, capped: false }, 'poll');
    await flushPromises();

    expect(wrapper.findAll('h2').map(h => h.text())).toEqual(['Alert 1', 'Alert 2']);
    wrapper.unmount();
  });

  it('keeps focus where it was when the count goes up', async () => {
    const { wrapper, services } = await mountView(api({ unread: () => 1 }));
    services.unread.apply({ unread: 1, capped: false }, 'poll');
    const check = wrapper.find('input[type="checkbox"]').element as HTMLInputElement;
    check.focus();

    services.unread.apply({ unread: 2, capped: false }, 'poll');
    await flushPromises();

    expect(document.activeElement).toBe(check);
    wrapper.unmount();
  });

  it('offers a refresh button inside the live region, in the singular', async () => {
    const { wrapper, services } = await mountView(api({ unread: () => 1 }));
    services.unread.apply({ unread: 1, capped: false }, 'poll');

    services.unread.apply({ unread: 2, capped: false }, 'poll');
    await flushPromises();

    expect(liveRegion(wrapper).find('button').text()).toBe('1 new notification — Refresh');
    wrapper.unmount();
  });

  it('counts how many arrived, in the plural', async () => {
    const { wrapper, services } = await mountView(api({ unread: () => 1 }));
    services.unread.apply({ unread: 1, capped: false }, 'poll');

    services.unread.apply({ unread: 4, capped: false }, 'poll');
    await flushPromises();

    expect(liveRegion(wrapper).find('button').text()).toBe('3 new notifications — Refresh');
    wrapper.unmount();
  });

  it('adds up successive arrivals', async () => {
    const { wrapper, services } = await mountView(api({ unread: () => 1 }));
    services.unread.apply({ unread: 1, capped: false }, 'poll');

    services.unread.apply({ unread: 3, capped: false }, 'poll');
    services.unread.apply({ unread: 4, capped: false }, 'remote');
    await flushPromises();

    expect(refreshButton(wrapper)!.text()).toBe('3 new notifications — Refresh');
    wrapper.unmount();
  });

  it('measures each arrival from the latest count, including after a decrease', async () => {
    const { wrapper, services } = await mountView(api({ unread: () => 5 }));

    services.unread.apply({ unread: 2, capped: false }, 'poll');
    services.unread.apply({ unread: 3, capped: false }, 'poll');
    await flushPromises();

    expect(refreshButton(wrapper)!.text()).toBe('1 new notification — Refresh');
    wrapper.unmount();
  });

  it('counts reaching the cap as at least one new notification', async () => {
    const { wrapper, services } = await mountView(api({ unread: () => 1000 }));

    services.unread.apply({ unread: 1000, capped: true }, 'poll');
    await flushPromises();

    expect(refreshButton(wrapper)!.text()).toBe('1 new notification — Refresh');
    wrapper.unmount();
  });

  it('shows no button when the count goes down or stays', async () => {
    const { wrapper, services } = await mountView(api({ unread: () => 5 }));

    services.unread.apply({ unread: 5, capped: false }, 'poll');
    services.unread.apply({ unread: 4, capped: false }, 'poll');
    await flushPromises();

    expect(refreshButton(wrapper)).toBeUndefined();
    wrapper.unmount();
  });

  it('reloads the first page only when pressed, then removes the button', async () => {
    const { wrapper, services, calls } = await mountView(twoPages);
    services.unread.apply({ unread: 1, capped: false }, 'poll');
    await button(wrapper, 'Load more')!.trigger('click');
    await flushPromises();
    services.unread.apply({ unread: 2, capped: false }, 'poll');
    await flushPromises();
    const before = lists(calls).length;

    await refreshButton(wrapper)!.trigger('click');
    await flushPromises();

    expect(lists(calls)).toHaveLength(before + 1);
    expect(lists(calls).at(-1)!.path).toBe('/api/notifications?limit=20');
    expect(refreshButton(wrapper)).toBeUndefined();
    expect(wrapper.findAll('h2').map(h => h.text())).toEqual(['Alert 1']);
    wrapper.unmount();
  });

  it('moves focus to the heading after refreshing, since the button is gone', async () => {
    const main = document.createElement('main');
    document.body.append(main);
    const { wrapper, services } = await mountView(api({ unread: () => 1 }), main);
    services.unread.apply({ unread: 1, capped: false }, 'poll');
    services.unread.apply({ unread: 2, capped: false }, 'poll');
    await flushPromises();

    await refreshButton(wrapper)!.trigger('click');
    await flushPromises();
    await nextTick();

    expect(document.activeElement?.tagName).toBe('H1');
  });

  it('starts counting again after a refresh', async () => {
    let onServer = 1;
    const { wrapper, services } = await mountView(api({ unread: () => onServer }));
    onServer = 3;
    services.unread.apply({ unread: 3, capped: false }, 'poll');
    await flushPromises();
    await refreshButton(wrapper)!.trigger('click');
    await flushPromises();

    services.unread.apply({ unread: 4, capped: false }, 'poll');
    await flushPromises();

    expect(refreshButton(wrapper)!.text()).toBe('1 new notification — Refresh');
    wrapper.unmount();
  });

  it('clears the button when the filter reloads the list', async () => {
    const { wrapper, services } = await mountView(api({ unread: () => 1 }));
    services.unread.apply({ unread: 1, capped: false }, 'poll');
    services.unread.apply({ unread: 2, capped: false }, 'poll');
    await flushPromises();

    await wrapper.find('input[type="checkbox"]').setValue(true);
    await flushPromises();

    expect(refreshButton(wrapper)).toBeUndefined();
    wrapper.unmount();
  });

  it('stops listening after leaving', async () => {
    const { wrapper, services, calls } = await mountView(api({ unread: () => 1 }));
    services.unread.apply({ unread: 1, capped: false }, 'poll');
    await flushPromises();
    const before = lists(calls).length;
    wrapper.unmount();

    services.unread.apply({ unread: 9, capped: false }, 'poll');
    await flushPromises();

    expect(lists(calls)).toHaveLength(before);
  });
});

describe('the baseline taken when the inbox loads', () => {
  const MINUTE = 60_000;
  const LAST_POLL = 'ew.unread.lastPollAt';
  const counts = (calls: Call[]) => calls.filter(c => c.path.includes('/unread-count'));
  const refreshButton = (wrapper: ReturnType<typeof mount>) => wrapper.findAll('button').find(b => b.text().includes('Refresh'));

  /** Nhu mot lan tai day du trang: da co phien, va mot lan tham do vua xay ra nen lan dau phai cho 60 s. */
  async function liveServices(server: { unread: number }, over: Api = {}, hub?: FakeBroadcastHub) {
    const t = makeServices(api({ ...over, unread: () => server.unread }), hub);
    t.signIn();
    t.world.storage.tab().setItem(LAST_POLL, String(t.world.clock.now()));
    wireUnreadPolling(t.services);
    await flush();
    await flushPromises();
    return t;
  }

  function openInbox(t: TestServices) {
    const router = createAppRouter(createMemoryHistory(), () => t.services.store.read(), routes);
    return mount(NotificationsView, { attachTo: document.body, global: { plugins: [router], provide: { [ServicesKey as symbol]: t.services } } });
  }

  async function mountLive(server: { unread: number }, over: Api = {}, hub?: FakeBroadcastHub) {
    const t = await liveServices(server, over, hub);
    const wrapper = openInbox(t);
    await flushPromises();
    return { ...t, wrapper };
  }

  async function nextPoll(t: TestServices) {
    await t.world.clock.advance(MINUTE);
    await flushPromises();
  }

  /** Cho tung yeu cau tra loi theo thu tu minh chon. */
  function gated() {
    const open = { list: [] as Array<(r: Response) => void>, count: [] as Array<(r: Response) => void> };
    const handler: Handler = path => new Promise<Response>(resolve => open[path.includes('/unread-count') ? 'count' : 'list'].push(resolve));
    return { open, handler };
  }

  const page = (...ids: number[]): Response => jsonResponse({ items: ids.map(id => item(id)), nextCursor: null });
  const unreadResponse = (unread: number): Response => jsonResponse({ unread, capped: false });

  it('offers Refresh for a notification arriving between the page load and the first poll', async () => {
    const server = { unread: 1 };
    const { wrapper, services, world, calls } = await mountLive(server);
    expect(counts(calls)).toHaveLength(1);

    server.unread = 2;
    await world.clock.advance(MINUTE);
    await flushPromises();

    expect(counts(calls)).toHaveLength(2);
    expect(services.unread.current.unread).toBe(2);
    expect(refreshButton(wrapper)!.text()).toBe('1 new notification — Refresh');
    wrapper.unmount();
  });

  it('counts every arrival since the load, not just the last', async () => {
    const server = { unread: 1 };
    const t = await mountLive(server);

    server.unread = 4;
    await nextPoll(t);

    expect(refreshButton(t.wrapper)!.text()).toBe('3 new notifications — Refresh');
    t.wrapper.unmount();
  });

  it('shows no button when nothing arrived before the first poll', async () => {
    const server = { unread: 3 };
    const t = await mountLive(server);

    await nextPoll(t);

    expect(refreshButton(t.wrapper)).toBeUndefined();
    t.wrapper.unmount();
  });

  it('asks for the list and the count at the same time', async () => {
    const { handler } = gated();
    const t = await mountView(handler);

    expect(lists(t.calls)).toHaveLength(1);
    expect(counts(t.calls)).toHaveLength(1);
    expect(t.services.unread.known).toBe(false);
    t.wrapper.unmount();
  });

  it.each(['list', 'count'] as const)('waits for both answers, whichever comes first (%s first)', async first => {
    const { open, handler } = gated();
    const t = await mountView(handler);
    const answers = { list: () => open.list[0]!(page(1)), count: () => open.count[0]!(unreadResponse(5)) };

    answers[first]();
    await flushPromises();
    expect(t.services.unread.known).toBe(false);
    expect(t.wrapper.find('h2').exists()).toBe(false);

    answers[first === 'list' ? 'count' : 'list']();
    await flushPromises();

    expect(t.services.unread.current.unread).toBe(5);
    expect(t.wrapper.find('h2').text()).toBe('Alert 1');
    t.wrapper.unmount();
  });

  it('a notification the list already contains but the count missed shows a harmless button at most', async () => {
    const { open, handler } = gated();
    const t = await mountView(handler);
    open.list[0]!(page(2, 1));
    open.count[0]!(unreadResponse(1));
    await flushPromises();
    expect(t.wrapper.findAll('h2')).toHaveLength(2);

    t.services.unread.apply({ unread: 2, capped: false }, 'poll');
    await flushPromises();

    expect(refreshButton(t.wrapper)!.text()).toBe('1 new notification — Refresh');
    expect(t.wrapper.findAll('h2')).toHaveLength(2);
    t.wrapper.unmount();
  });

  it('known limit: a notification landing between the two server reads, counted but not listed, shows no button', async () => {
    const { open, handler } = gated();
    const t = await mountView(handler);
    open.list[0]!(page(1));
    open.count[0]!(unreadResponse(2));
    await flushPromises();

    t.services.unread.apply({ unread: 2, capped: false }, 'poll');
    await flushPromises();

    expect(refreshButton(t.wrapper)).toBeUndefined();
    expect(t.services.unread.current.unread).toBe(2);
    t.wrapper.unmount();
  });

  it('ignores the count of a load that was replaced', async () => {
    const { open, handler } = gated();
    const t = await mountView(handler);
    await t.wrapper.find('input[type="checkbox"]').setValue(true);
    await flushPromises();

    open.list[0]!(page(1));
    open.count[0]!(unreadResponse(9));
    await flushPromises();
    expect(t.services.unread.known).toBe(false);

    open.list[1]!(page(1));
    open.count[1]!(unreadResponse(2));
    await flushPromises();

    expect(t.services.unread.current.unread).toBe(2);
    t.wrapper.unmount();
  });

  it('still shows the list when the count fails, and the first poll then only sets the mark', async () => {
    let failing = true;
    const healthy = api({ unread: () => 2 });
    const t = await liveServices({ unread: 0 });
    t.setHandler((path, init) => {
      if (failing && path.includes('/unread-count')) {
        failing = false;
        return problem('upstream-unavailable', 502);
      }

      return healthy(path, init);
    });
    const wrapper = openInbox(t);
    await flushPromises();

    expect(wrapper.find('h2').text()).toBe('Alert 1');
    expect(wrapper.find('[role="alert"]').exists()).toBe(false);
    expect(t.services.unread.known).toBe(false);

    await nextPoll(t);

    expect(t.services.unread.current.unread).toBe(2);
    expect(refreshButton(wrapper)).toBeUndefined();
    wrapper.unmount();
  });

  it('takes a new mark on Refresh', async () => {
    const server = { unread: 1 };
    const t = await mountLive(server);
    server.unread = 3;
    await nextPoll(t);
    expect(refreshButton(t.wrapper)!.text()).toBe('2 new notifications — Refresh');

    server.unread = 4; // den sau lan tham do, truoc khi bam
    await refreshButton(t.wrapper)!.trigger('click');
    await flushPromises();

    expect(refreshButton(t.wrapper)).toBeUndefined();
    expect(t.services.unread.current.unread).toBe(4);

    await nextPoll(t);
    expect(refreshButton(t.wrapper)).toBeUndefined();

    server.unread = 5;
    await nextPoll(t);
    expect(refreshButton(t.wrapper)!.text()).toBe('1 new notification — Refresh');
    t.wrapper.unmount();
  });

  it('takes a new mark after read-all', async () => {
    const server = { unread: 3 };
    const t = await mountLive(server, {
      readAll: () => {
        server.unread = 1; // mot thong bao den sau danh sach dang hien, nen van chua doc
        return jsonResponse({ marked: 3 });
      },
    });

    await button(t.wrapper, 'Mark all as read')!.trigger('click');
    await flushPromises();
    expect(t.services.unread.current.unread).toBe(1);

    await nextPoll(t);
    expect(refreshButton(t.wrapper)).toBeUndefined();

    server.unread = 2;
    await nextPoll(t);
    expect(refreshButton(t.wrapper)!.text()).toBe('1 new notification — Refresh');
    t.wrapper.unmount();
  });

  it('lowers the mark when this tab marks one as read', async () => {
    const server = { unread: 3 };
    const t = await mountLive(server, {
      read: () => {
        server.unread = 2;
        return jsonResponse({ ...notification, readAt: '2026-11-08T16:42:27Z' });
      },
    });

    await button(t.wrapper, 'Mark as read')!.trigger('click');
    await flushPromises();
    expect(t.services.unread.current.unread).toBe(2);

    await nextPoll(t);
    expect(refreshButton(t.wrapper)).toBeUndefined();

    server.unread = 3;
    await nextPoll(t);
    expect(refreshButton(t.wrapper)!.text()).toBe('1 new notification — Refresh');
    t.wrapper.unmount();
  });

  it('updates the shared badge straight away, without waiting for a poll', async () => {
    const server = { unread: 7 };
    const t = await liveServices(server);
    const router = createAppRouter(createMemoryHistory(), () => t.services.store.read(), routes);
    const badge = mount(UnreadBadge, { global: { plugins: [router], provide: { [ServicesKey as symbol]: t.services } } });
    expect(badge.find('.badge').exists()).toBe(false);

    const wrapper = openInbox(t);
    await flushPromises();

    expect(badge.find('.badge').text()).toBe('7');
    expect(counts(t.calls)).toHaveLength(1);
    wrapper.unmount();
  });

  it('tells the other tabs the new number', async () => {
    const hub = new FakeBroadcastHub();
    const other = hub.channel('ew-unread');
    const seen: unknown[] = [];
    other.onmessage = event => seen.push(event.data);

    const t = await mountLive({ unread: 4 }, {}, hub);
    await flush();

    expect(seen).toContainEqual({ type: 'count', userId: t.services.store.read()!.user.id, unread: 4, capped: false });
    t.wrapper.unmount();
  });

  describe('two tabs', () => {
    it('reaches the badge of a tab that has no inbox open', async () => {
      const hub = new FakeBroadcastHub();
      const server = { unread: 6 };
      const other = await liveServices(server, {}, hub);
      expect(other.services.unread.known).toBe(false);

      const t = await mountLive(server, {}, hub);
      await flush();

      expect(other.services.unread.current.unread).toBe(6);
      t.wrapper.unmount();
    });

    it('a read in one tab lowers the mark of the other, so the next arrival still shows', async () => {
      const hub = new FakeBroadcastHub();
      const server = { unread: 3 };
      const over: Api = {
        read: () => {
          server.unread = 2;
          return jsonResponse({ ...notification, readAt: '2026-11-08T16:42:27Z' });
        },
      };
      const a = await mountLive(server, over, hub);
      const b = await mountLive(server, over, hub);

      await button(a.wrapper, 'Mark as read')!.trigger('click');
      await flushPromises();
      await flush();
      expect(b.services.unread.current.unread).toBe(2);

      server.unread = 3;
      await nextPoll(b);

      expect(refreshButton(b.wrapper)!.text()).toBe('1 new notification — Refresh');
      a.wrapper.unmount();
      b.wrapper.unmount();
    });

    it('a mark taken in one tab shows as new in another whose list is older', async () => {
      const hub = new FakeBroadcastHub();
      const server = { unread: 1 };
      const a = await mountLive(server, {}, hub);

      server.unread = 2;
      const b = await mountLive(server, {}, hub);
      await flush();

      expect(refreshButton(a.wrapper)!.text()).toBe('1 new notification — Refresh');
      expect(refreshButton(b.wrapper)).toBeUndefined();
      a.wrapper.unmount();
      b.wrapper.unmount();
    });
  });
});

describe('UnreadBadge', () => {
  async function mountBadge() {
    const t = makeServices(api());
    const router = createAppRouter(createMemoryHistory(), () => null, routes);
    const wrapper = mount(UnreadBadge, { global: { plugins: [router], provide: { [ServicesKey as symbol]: t.services } } });
    await flushPromises();
    return { ...t, wrapper };
  }

  const live = (wrapper: ReturnType<typeof mount>) => wrapper.find('[aria-live="polite"]').text();

  it('is hidden at zero', async () => {
    const { wrapper } = await mountBadge();

    expect(wrapper.find('.badge').exists()).toBe(false);
    expect(wrapper.find('a').attributes('href')).toBe('/notifications');
  });

  it('shows the number with an accessible label', async () => {
    const { wrapper, services } = await mountBadge();

    services.unread.apply({ unread: 3, capped: false }, 'poll');
    await nextTick();

    expect(wrapper.find('.badge').text()).toBe('3');
    expect(wrapper.find('.badge').attributes('aria-label')).toBe('3 unread notifications');
  });

  it('shows 1000+ when capped', async () => {
    const { wrapper, services } = await mountBadge();

    services.unread.apply({ unread: 1000, capped: true }, 'poll');
    await nextTick();

    expect(wrapper.find('.badge').text()).toBe('1000+');
  });

  it('stays silent on the first known count', async () => {
    const { wrapper, services } = await mountBadge();

    services.unread.apply({ unread: 3, capped: false }, 'poll');
    await nextTick();

    expect(live(wrapper)).toBe('');
  });

  it('announces when the count goes up', async () => {
    const { wrapper, services } = await mountBadge();
    services.unread.apply({ unread: 3, capped: false }, 'poll');

    services.unread.apply({ unread: 4, capped: false }, 'poll');
    await nextTick();

    expect(live(wrapper)).toBe('4 unread notifications');
  });

  it('does not announce when the count goes down', async () => {
    const { wrapper, services } = await mountBadge();
    services.unread.apply({ unread: 3, capped: false }, 'poll');
    services.unread.apply({ unread: 4, capped: false }, 'poll');
    await nextTick();

    services.unread.apply({ unread: 1, capped: false }, 'poll');
    await nextTick();

    expect(wrapper.find('.badge').text()).toBe('1');
    expect(live(wrapper)).toBe('4 unread notifications');
  });
});

describe('wireUnreadPolling', () => {
  const counts = (calls: Call[]) => calls.filter(c => c.path.includes('/unread-count'));

  it('polls only once signed in, and stops on sign-out', async () => {
    const t = makeServices(api());
    wireUnreadPolling(t.services);
    await t.world.clock.advance(2 * 60_000);
    expect(counts(t.calls)).toHaveLength(0);

    t.signIn();
    await flush();
    await flushPromises();
    expect(counts(t.calls)).toHaveLength(1);

    await t.services.coordinator.logout();
    await flush();
    await t.world.clock.advance(10 * 60_000);

    expect(counts(t.calls)).toHaveLength(1);
    expect(t.world.lockManager.isHeld('ew-poll-unread')).toBe(false);
  });

  it('starts at boot when a session already exists', async () => {
    const t = makeServices(api());
    t.signIn();

    wireUnreadPolling(t.services);
    await flush();
    await flushPromises();

    expect(counts(t.calls)).toHaveLength(1);
    t.services.poller.stop();
  });

  it('clears the badge, the shared rhythm and user blocks on sign-out', async () => {
    const t = makeServices(api());
    wireUnreadPolling(t.services);
    t.signIn();
    await flush();
    await flushPromises();
    t.services.unread.apply({ unread: 9, capped: false }, 'poll');
    t.services.blocks.block('account', 60);

    await t.services.coordinator.logout();
    await flush();

    expect(t.services.unread.current.unread).toBe(0);
    expect(t.services.blocks.remainingMs('account')).toBe(0);
    expect(t.world.storage.data.has('ew.unread.lastPollAt')).toBe(false);
  });

  it('restarts cleanly for another user signing in from this tab', async () => {
    const t = makeServices(api());
    wireUnreadPolling(t.services);
    t.signIn();
    await flush();
    await flushPromises();
    t.services.unread.apply({ unread: 9, capped: false }, 'poll');

    const session = t.services.store.read()!;
    t.services.store.write({ ...session, user: { ...session.user, id: 'someone-else' } });
    await flush();
    await flushPromises();

    expect(t.services.unread.current.unread).toBe(0);
    expect(counts(t.calls)).toHaveLength(2);
    t.services.poller.stop();
  });

  it('stops when another tab signs out', async () => {
    const t = makeServices(api());
    wireUnreadPolling(t.services);
    t.signIn();
    await flush();
    await flushPromises();

    t.world.storage.tab().removeItem('ew.session');
    await flush();
    await t.world.clock.advance(10 * 60_000);

    expect(counts(t.calls)).toHaveLength(1);
  });

  it('stops polling while the tab is hidden, through the real wiring', async () => {
    const t = makeServices(api());
    wireUnreadPolling(t.services);
    t.signIn();
    await flush();
    await flushPromises();

    t.visibility.set(true);
    await flush();
    await t.world.clock.advance(10 * 60_000);

    expect(counts(t.calls)).toHaveLength(1);
    t.services.poller.stop();
  });

  it('turns a real 429 with a garbage Retry-After into a 60 second block', async () => {
    const t = makeServices(path => (path.includes('/unread-count') ? problem('too-many-requests', 429, { 'Retry-After': 'soon' }) : jsonResponse({})));
    wireUnreadPolling(t.services);
    t.signIn();
    await flush();
    await flushPromises();

    expect(t.services.blocks.remainingMs('account')).toBe(60_000);
    t.services.poller.stop();
  });

  it('never leaves a stray timer after stop', async () => {
    const spy = vi.fn(() => jsonResponse({ unread: 1, capped: false }));
    const t = makeServices(spy);
    wireUnreadPolling(t.services);
    t.signIn();
    await flush();
    await flushPromises();

    t.services.poller.stop();
    await flush();

    expect(t.world.clock.pendingTimers).toBe(0);
  });
});
