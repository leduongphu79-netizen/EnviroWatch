// @vitest-environment jsdom
import { flushPromises, mount } from '@vue/test-utils';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { defineComponent, nextTick } from 'vue';
import { createMemoryHistory, type RouteRecordRaw } from 'vue-router';
import App from '../../src/App.vue';
import { installRouteAnnouncer, setPageTitle } from '../../src/app/routeAnnouncer';
import { ServicesKey } from '../../src/app/services';
import { wireSessionNavigation } from '../../src/app/sessionNavigation';
import { SessionNoticeKey } from '../../src/app/sessionNotice';
import { createAppRouter } from '../../src/router';
import SessionEndedView from '../../src/views/SessionEndedView.vue';
import { makeServices } from '../helpers/services';
import { flush } from '../fakes';

const page = (heading: string) => defineComponent({ template: `<h1>${heading}</h1>` });

const routes: RouteRecordRaw[] = [
  { path: '/', name: 'map', component: page('Map'), meta: { title: 'Air quality map' } },
  { path: '/other', name: 'other', component: page('Other'), meta: { title: 'Other page' } },
  { path: '/secret', name: 'secret', component: page('Secret'), meta: { title: 'Secret', requiresAuth: true } },
  { path: '/login', name: 'login', component: page('Login'), meta: { title: 'Sign in' } },
  { path: '/register', name: 'register', component: page('Register'), meta: { title: 'Register' } },
  { path: '/session-ended', name: 'session-ended', component: SessionEndedView, meta: { title: 'Session ended' } },
  { path: '/subscriptions', name: 'subscriptions', component: page('Subscriptions'), meta: { title: 'Subscriptions' } },
  { path: '/notifications', name: 'notifications', component: page('Notifications'), meta: { title: 'Notifications' } },
  { path: '/account', name: 'account', component: page('Account'), meta: { title: 'Account' } },
  { path: '/admin/users', name: 'admin-users', component: page('Admin'), meta: { title: 'Admin' } },
];

async function mountApp(reload = vi.fn()) {
  const t = makeServices();
  const router = createAppRouter(createMemoryHistory(), () => t.services.store.read(), routes);
  installRouteAnnouncer(router);
  const { notice } = wireSessionNavigation(t.services, router, reload);
  await router.push('/');
  await router.isReady();
  const wrapper = mount(App, {
    attachTo: document.body,
    global: { plugins: [router], provide: { [ServicesKey as symbol]: t.services, [SessionNoticeKey as symbol]: notice } },
  });
  await flushPromises();
  return { ...t, router, wrapper, notice, reload };
}

afterEach(() => {
  document.body.innerHTML = '';
});

describe('App shell', () => {
  it('has a skip link as the first focusable thing, pointing at main', async () => {
    const { wrapper } = await mountApp();

    const first = wrapper.find('a');
    expect(first.text()).toBe('Skip to content');
    expect(first.attributes('href')).toBe('#main');
    expect(wrapper.find('main#main').attributes('tabindex')).toBe('-1');
    wrapper.unmount();
  });

  it('moves focus to main when the skip link is used', async () => {
    const { wrapper } = await mountApp();

    await wrapper.find('.skip-link').trigger('click');

    expect(document.activeElement?.id).toBe('main');
    wrapper.unmount();
  });

  it('shows the data-source footer after main on every page, signed in or not', async () => {
    const { wrapper, router, signIn } = await mountApp();

    const footer = () => wrapper.find('footer[aria-label="Data sources"]');
    expect(footer().exists()).toBe(true);
    expect(wrapper.find('main + footer').exists()).toBe(true);

    signIn();
    await router.push('/other');
    await flushPromises();

    expect(footer().text()).toContain('CC BY 4.0');
    wrapper.unmount();
  });

  it('shows sign-in links when signed out and the name when signed in', async () => {
    const { wrapper, signIn } = await mountApp();
    expect(wrapper.text()).toContain('Sign in');

    signIn();
    await nextTick();

    expect(wrapper.text()).toContain('Sign out');
    expect(wrapper.text()).not.toContain('Register');
    wrapper.unmount();
  });

  it('signs out through the coordinator', async () => {
    const { wrapper, signIn, services, world } = await mountApp();
    signIn();
    await nextTick();
    const token = services.store.read()!.refreshToken;

    await wrapper.find('button.link-button').trigger('click');
    await flushPromises();
    await flush();

    expect(services.store.read()).toBeNull();
    expect(world.identity.logoutCalls).toEqual([token]);
    wrapper.unmount();
  });
});

describe('route announcer', () => {
  it('sets the document title from the route', async () => {
    const { router, wrapper } = await mountApp();

    await router.push('/other');

    expect(document.title).toBe('Other page · EnviroWatch');
    wrapper.unmount();
  });

  it('moves focus to the new h1 after navigating', async () => {
    const { router, wrapper } = await mountApp();

    await router.push('/other');
    await flushPromises();
    await nextTick();

    expect(document.activeElement?.tagName).toBe('H1');
    expect(document.activeElement?.textContent).toBe('Other');
    wrapper.unmount();
  });

  it('does not steal focus on the first load', async () => {
    const { wrapper } = await mountApp();
    await nextTick();

    expect(document.activeElement?.tagName).not.toBe('H1');
    wrapper.unmount();
  });

  it('does not steal focus when the first navigation finishes after mounting, as in the real app', async () => {
    const t = makeServices();
    // Trang dau khac "/": vi tri khoi tao cua router la "/", nen vao thang "/" thi khong kiem duoc gi.
    const history = createMemoryHistory();
    history.replace('/other');
    const router = createAppRouter(history, () => t.services.store.read(), routes);
    installRouteAnnouncer(router);
    const { notice } = wireSessionNavigation(t.services, router, vi.fn());

    const wrapper = mount(App, {
      attachTo: document.body,
      global: { plugins: [router], provide: { [ServicesKey as symbol]: t.services, [SessionNoticeKey as symbol]: notice } },
    });
    await router.isReady();
    await flushPromises();
    await nextTick();

    expect(wrapper.find('h1').exists()).toBe(true);
    expect(document.activeElement?.tagName).not.toBe('H1');
    wrapper.unmount();
  });

  it('does not move focus when only the query changes', async () => {
    const { router, wrapper } = await mountApp();
    await router.push('/other');
    await flushPromises();
    await nextTick();
    (document.activeElement as HTMLElement).blur();

    await router.push('/other?x=1');
    await flushPromises();
    await nextTick();

    expect(document.activeElement?.tagName).not.toBe('H1');
    wrapper.unmount();
  });

  it('uses the bare app name without a title', () => {
    setPageTitle(undefined);

    expect(document.title).toBe('EnviroWatch');
  });
});

describe('session navigation', () => {
  it('goes to session-ended with redirect when the session ends on a protected page', async () => {
    const { router, wrapper, signIn, world, services } = await mountApp();
    signIn();
    await router.push('/secret?a=1');
    world.identity.nextRefresh = () => new Response(JSON.stringify({ type: 'x/problems/invalid-refresh-token' }), { status: 401 });
    await world.clock.advance(900_000);

    await services.client.request('/api/x', { auth: 'required', scope: 'account' }).catch(() => undefined);
    await flushPromises();

    expect(router.currentRoute.value.name).toBe('session-ended');
    expect(router.currentRoute.value.query['redirect']).toBe('/secret?a=1');
    wrapper.unmount();
  });

  it('only shows a banner when the session ends on a public page', async () => {
    const { router, wrapper, signIn, world, services, notice } = await mountApp();
    signIn();
    world.identity.nextRefresh = () => new Response(JSON.stringify({ type: 'x/problems/invalid-refresh-token' }), { status: 401 });
    await world.clock.advance(900_000);

    await services.client.request('/api/x', { auth: 'optional', scope: 'data' }).catch(() => undefined);
    await flushPromises();

    expect(router.currentRoute.value.name).toBe('map');
    expect(notice.value).toBe(true);
    expect(wrapper.find('.banner').text()).toContain('session has ended');
    wrapper.unmount();
  });

  it('clears the banner when signing in again', async () => {
    const { wrapper, signIn, notice } = await mountApp();
    notice.value = true;
    await nextTick();

    signIn();
    await nextTick();

    expect(wrapper.find('.banner').exists()).toBe(false);
    wrapper.unmount();
  });

  it('leaves a protected page when another tab signs out', async () => {
    const { router, wrapper, signIn, world } = await mountApp();
    signIn();
    await router.push('/secret');

    world.storage.tab().removeItem('ew.session');
    await flush();
    await flushPromises();

    expect(router.currentRoute.value.name).toBe('login');
    expect(router.currentRoute.value.query['redirect']).toBe('/secret');
    wrapper.unmount();
  });

  it('does not navigate for a sign-out made by this tab', async () => {
    const { router, wrapper, signIn, services } = await mountApp();
    signIn();
    await router.push('/secret');

    services.store.clear();
    await flush();
    await flushPromises();

    expect(router.currentRoute.value.name).toBe('secret');
    wrapper.unmount();
  });

  it('does not reload for a different user signing in from this tab', async () => {
    const { wrapper, signIn, services, reload } = await mountApp();
    signIn();

    services.store.write({ ...services.store.read()!, user: { ...services.store.read()!.user, id: 'someone-else' } });
    await flush();

    expect(reload).not.toHaveBeenCalled();
    wrapper.unmount();
  });

  it('stays on a public page when another tab signs out', async () => {
    const { router, wrapper, signIn, world } = await mountApp();
    signIn();

    world.storage.tab().removeItem('ew.session');
    await flush();
    await flushPromises();

    expect(router.currentRoute.value.name).toBe('map');
    wrapper.unmount();
  });

  it('reloads when a different user signs in from another tab', async () => {
    const { wrapper, signIn, world, reload, services } = await mountApp();
    signIn();
    const other = { ...services.store.read()!, user: { ...services.store.read()!.user, id: 'someone-else' } };

    world.storage.tab().setItem('ew.session', JSON.stringify(other));
    await flush();

    expect(reload).toHaveBeenCalledTimes(1);
    wrapper.unmount();
  });

  it('does not reload for a token refresh in another tab', async () => {
    const { wrapper, signIn, world, reload, services } = await mountApp();
    signIn();

    world.storage.tab().setItem('ew.session', JSON.stringify({ ...services.store.read()!, accessToken: 'newer' }));
    await flush();

    expect(reload).not.toHaveBeenCalled();
    wrapper.unmount();
  });
});

describe('SessionEndedView', () => {
  async function mountEnded(path: string) {
    const t = makeServices();
    const router = createAppRouter(createMemoryHistory(), () => null, routes);
    await router.push(path);
    await router.isReady();
    const wrapper = mount(SessionEndedView, { global: { plugins: [router], provide: { [ServicesKey as symbol]: t.services } } });
    return wrapper;
  }

  it('keeps a safe redirect on the sign-in link', async () => {
    const wrapper = await mountEnded('/session-ended?redirect=/secret');

    expect(wrapper.find('a').attributes('href')).toBe('/login?redirect=/secret');
  });

  it('drops an unsafe redirect', async () => {
    const wrapper = await mountEnded('/session-ended?redirect=//evil.example');

    expect(wrapper.find('a').attributes('href')).toBe('/login');
  });
});
