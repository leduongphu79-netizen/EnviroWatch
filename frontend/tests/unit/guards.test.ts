import { describe, expect, it } from 'vitest';
import { defineComponent } from 'vue';
import { createMemoryHistory, type RouteRecordRaw } from 'vue-router';
import type { Role } from '../../src/api/types';
import { decideNavigation } from '../../src/router/guards';
import { appRoutes, createAppRouter } from '../../src/router';

const blank = defineComponent({ template: '<div />' });
const as = (role: Role) => ({ user: { role } });

describe('decideNavigation', () => {
  const to = (meta: Parameters<typeof decideNavigation>[0]['meta'], fullPath = '/x?a=1') => ({ fullPath, meta });

  it('lets anyone through a public route', () => {
    expect(decideNavigation(to({}), null)).toBe(true);
    expect(decideNavigation(to({}), as('user'))).toBe(true);
  });

  it('sends an anonymous visitor to login, remembering the full path', () => {
    expect(decideNavigation(to({ requiresAuth: true }), null)).toEqual({ name: 'login', query: { redirect: '/x?a=1' } });
  });

  it('lets a signed-in user through requiresAuth', () => {
    expect(decideNavigation(to({ requiresAuth: true }), as('user'))).toBe(true);
  });

  it('sends an anonymous visitor to login when only roles is set', () => {
    expect(decideNavigation(to({ roles: ['admin'] }), null)).toEqual({ name: 'login', query: { redirect: '/x?a=1' } });
  });

  it('sends the wrong role to the forbidden page', () => {
    expect(decideNavigation(to({ requiresAuth: true, roles: ['admin'] }), as('user'))).toEqual({ name: 'forbidden' });
    expect(decideNavigation(to({ requiresAuth: true, roles: ['admin'] }), as('developer'))).toEqual({ name: 'forbidden' });
  });

  it.each<[Role, Role[]]>([
    ['admin', ['admin']],
    ['developer', ['developer', 'admin']],
    ['admin', ['developer', 'admin']],
  ])('lets role %s through %j', (role, roles) => {
    expect(decideNavigation(to({ requiresAuth: true, roles }), as(role))).toBe(true);
  });
});

describe('router', () => {
  const extra: RouteRecordRaw[] = [
    { path: '/secret', name: 'secret', component: blank, meta: { requiresAuth: true } },
    { path: '/admin', name: 'admin', component: blank, meta: { requiresAuth: true, roles: ['admin'] } },
    { path: '/login', name: 'login', component: blank },
  ];

  function routerFor(session: ReturnType<typeof as> | null) {
    const routes = [...extra, ...appRoutes];
    return createAppRouter(createMemoryHistory(), () => session, routes);
  }

  it('redirects an anonymous visit to login with redirect=', async () => {
    const router = routerFor(null);

    await router.push('/secret?tab=1');

    expect(router.currentRoute.value.name).toBe('login');
    expect(router.currentRoute.value.query['redirect']).toBe('/secret?tab=1');
  });

  it('redirects a wrong role to forbidden', async () => {
    const router = routerFor(as('user'));

    await router.push('/admin');

    expect(router.currentRoute.value.name).toBe('forbidden');
  });

  it('lets the right role in', async () => {
    const router = routerFor(as('admin'));

    await router.push('/admin');

    expect(router.currentRoute.value.name).toBe('admin');
  });

  it('reads the session on every navigation', async () => {
    let session: ReturnType<typeof as> | null = as('user');
    const router = createAppRouter(createMemoryHistory(), () => session, [...extra, ...appRoutes]);
    await router.push('/secret');
    expect(router.currentRoute.value.name).toBe('secret');

    session = null;
    await router.push('/forbidden');
    await router.push('/secret');

    expect(router.currentRoute.value.name).toBe('login');
  });

  it('shows not-found for an unknown path', async () => {
    const router = routerFor(null);

    await router.push('/no/such/page');

    expect(router.currentRoute.value.name).toBe('not-found');
  });

  it('goes to the error page when a route chunk fails to load', async () => {
    const failing: RouteRecordRaw = { path: '/broken', name: 'broken', component: () => Promise.reject(new Error('chunk')) };
    const router = createAppRouter(createMemoryHistory(), () => null, [failing, ...appRoutes]);

    await router.push('/broken').catch(() => undefined);
    await router.isReady().catch(() => undefined);
    await new Promise(resolve => setTimeout(resolve, 0));

    expect(router.currentRoute.value.name).toBe('error');
  });

  it('gives every application route a title', () => {
    for (const route of appRoutes) {
      expect(route.meta?.title, String(route.name)).toBeTruthy();
    }
  });
});
