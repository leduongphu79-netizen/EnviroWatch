// @vitest-environment jsdom
import { flushPromises, mount } from '@vue/test-utils';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { defineComponent, nextTick } from 'vue';
import { createMemoryHistory, type RouteRecordRaw } from 'vue-router';
import type { NotificationItem, NotificationPage } from '../../src/api/types';
import { ServicesKey } from '../../src/app/services';
import { wireUnreadPolling } from '../../src/app/unreadWiring';
import UnreadBadge from '../../src/components/UnreadBadge.vue';
import { createAppRouter } from '../../src/router';
import NotificationsView from '../../src/views/NotificationsView.vue';
import notificationsViewSource from '../../src/views/NotificationsView.vue?raw';
import { notification } from '../fixtures/handoff';
import { flush } from '../fakes';
import { jsonResponse, makeServices, type Call, type Handler } from '../helpers/services';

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
      return jsonResponse({ unread: 0, capped: false });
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
    const { wrapper, services, calls } = await mountView(api({ readAll: () => jsonResponse({ marked: 2 }) }));
    services.unread.apply({ unread: 5, capped: false }, 'poll');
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
  const twoPages = api({ pages: path => (path.includes('cursor=') ? { items: [item(2)], nextCursor: null } : { items: [item(1)], nextCursor: 'c' }) });

  it('has the live region ready before anything arrives, with no button', async () => {
    const { wrapper } = await mountView(api());

    expect(liveRegion(wrapper).exists()).toBe(true);
    expect(refreshButton(wrapper)).toBeUndefined();
    wrapper.unmount();
  });

  it('does not reload the list when the count goes up', async () => {
    const { wrapper, services, calls } = await mountView(api());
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
    const { wrapper, services } = await mountView(api());
    services.unread.apply({ unread: 1, capped: false }, 'poll');
    const check = wrapper.find('input[type="checkbox"]').element as HTMLInputElement;
    check.focus();

    services.unread.apply({ unread: 2, capped: false }, 'poll');
    await flushPromises();

    expect(document.activeElement).toBe(check);
    wrapper.unmount();
  });

  it('offers a refresh button inside the live region, in the singular', async () => {
    const { wrapper, services } = await mountView(api());
    services.unread.apply({ unread: 1, capped: false }, 'poll');

    services.unread.apply({ unread: 2, capped: false }, 'poll');
    await flushPromises();

    expect(liveRegion(wrapper).find('button').text()).toBe('1 new notification — Refresh');
    wrapper.unmount();
  });

  it('counts how many arrived, in the plural', async () => {
    const { wrapper, services } = await mountView(api());
    services.unread.apply({ unread: 1, capped: false }, 'poll');

    services.unread.apply({ unread: 4, capped: false }, 'poll');
    await flushPromises();

    expect(liveRegion(wrapper).find('button').text()).toBe('3 new notifications — Refresh');
    wrapper.unmount();
  });

  it('adds up successive arrivals', async () => {
    const { wrapper, services } = await mountView(api());
    services.unread.apply({ unread: 1, capped: false }, 'poll');

    services.unread.apply({ unread: 3, capped: false }, 'poll');
    services.unread.apply({ unread: 4, capped: false }, 'remote');
    await flushPromises();

    expect(refreshButton(wrapper)!.text()).toBe('3 new notifications — Refresh');
    wrapper.unmount();
  });

  it('measures each arrival from the latest count, including after a decrease', async () => {
    const { wrapper, services } = await mountView(api());
    services.unread.apply({ unread: 5, capped: false }, 'poll');

    services.unread.apply({ unread: 2, capped: false }, 'poll');
    services.unread.apply({ unread: 3, capped: false }, 'poll');
    await flushPromises();

    expect(refreshButton(wrapper)!.text()).toBe('1 new notification — Refresh');
    wrapper.unmount();
  });

  it('counts reaching the cap as at least one new notification', async () => {
    const { wrapper, services } = await mountView(api());
    services.unread.apply({ unread: 1000, capped: false }, 'poll');

    services.unread.apply({ unread: 1000, capped: true }, 'poll');
    await flushPromises();

    expect(refreshButton(wrapper)!.text()).toBe('1 new notification — Refresh');
    wrapper.unmount();
  });

  it('shows no button when the count goes down or stays', async () => {
    const { wrapper, services } = await mountView(api());
    services.unread.apply({ unread: 5, capped: false }, 'poll');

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
    const { wrapper, services } = await mountView(api(), main);
    services.unread.apply({ unread: 1, capped: false }, 'poll');
    services.unread.apply({ unread: 2, capped: false }, 'poll');
    await flushPromises();

    await refreshButton(wrapper)!.trigger('click');
    await flushPromises();
    await nextTick();

    expect(document.activeElement?.tagName).toBe('H1');
  });

  it('starts counting again after a refresh', async () => {
    const { wrapper, services } = await mountView(api());
    services.unread.apply({ unread: 1, capped: false }, 'poll');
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
    const { wrapper, services } = await mountView(api());
    services.unread.apply({ unread: 1, capped: false }, 'poll');
    services.unread.apply({ unread: 2, capped: false }, 'poll');
    await flushPromises();

    await wrapper.find('input[type="checkbox"]').setValue(true);
    await flushPromises();

    expect(refreshButton(wrapper)).toBeUndefined();
    wrapper.unmount();
  });

  it('stops listening after leaving', async () => {
    const { wrapper, services, calls } = await mountView(api());
    services.unread.apply({ unread: 1, capped: false }, 'poll');
    await flushPromises();
    const before = lists(calls).length;
    wrapper.unmount();

    services.unread.apply({ unread: 9, capped: false }, 'poll');
    await flushPromises();

    expect(lists(calls)).toHaveLength(before);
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
