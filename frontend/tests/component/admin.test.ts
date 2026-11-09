// @vitest-environment jsdom
import { flushPromises, mount } from '@vue/test-utils';
import { afterEach, describe, expect, it } from 'vitest';
import { createMemoryHistory } from 'vue-router';
import type { AdminUser } from '../../src/api/types';
import { ServicesKey } from '../../src/app/services';
import { createAppRouter } from '../../src/router';
import AdminUsersView from '../../src/views/AdminUsersView.vue';
import { adminUser } from '../fixtures/handoff';
import { jsonResponse, makeServices, type Call, type Handler } from '../helpers/services';

const problem = (code: string, status: number, headers: Record<string, string> = {}) => jsonResponse({ type: `https://envirowatch.local/problems/${code}`, title: code, status, detail: 'd', traceId: 't' }, status, headers);
const user = (n: number, over: Partial<AdminUser> = {}): AdminUser => ({ ...adminUser, id: `00000000-0000-4000-8000-${String(n).padStart(12, '0')}`, email: `u${n}@test.invalid`, status: 'active', role: 'user', disabledAt: null, disabledBy: null, disabledReason: null, ...over });

interface Api {
  rows?: () => AdminUser[];
  total?: number;
  mutate?: (path: string, init: RequestInit) => Response;
}

function api(over: Api = {}): Handler {
  return (path, init) => {
    if (init.method === 'POST' || init.method === 'PUT') {
      return over.mutate ? over.mutate(path, init) : jsonResponse(user(1, { status: path.endsWith('/disable') ? 'disabled' : 'active', role: 'developer' }));
    }

    const rows = over.rows ? over.rows() : [user(1)];
    return jsonResponse({ items: rows, page: 1, pageSize: 50, total: over.total ?? rows.length });
  };
}

async function mountView(handler: Handler) {
  const t = makeServices(handler);
  t.signIn('admin');
  const router = createAppRouter(createMemoryHistory(), () => t.services.store.read());
  const wrapper = mount(AdminUsersView, { attachTo: document.body, global: { plugins: [router], provide: { [ServicesKey as symbol]: t.services } } });
  await flushPromises();
  return { ...t, wrapper };
}

const lists = (calls: Call[]) => calls.filter(c => c.path.startsWith('/api/identity/admin/users?'));
const mutations = (calls: Call[]) => calls.filter(c => c.init.method === 'POST' || c.init.method === 'PUT');

afterEach(() => {
  document.body.innerHTML = '';
});

describe('AdminUsersView list', () => {
  it('asks for the first page and shows the users', async () => {
    const { wrapper, calls } = await mountView(api());

    expect(lists(calls)[0]!.path).toBe('/api/identity/admin/users?page=1&pageSize=50');
    expect(wrapper.find('tbody').text()).toContain('u1@test.invalid');
    wrapper.unmount();
  });

  it('filters by role and status, restarting at page one', async () => {
    const { wrapper, calls } = await mountView(api({ total: 200 }));
    await wrapper.findAll('button').find(b => b.text() === 'Next')!.trigger('click');
    await flushPromises();

    await wrapper.findAll('.filters select')[0]!.setValue('developer');
    await flushPromises();
    await wrapper.findAll('.filters select')[1]!.setValue('disabled');
    await flushPromises();

    expect(lists(calls).at(-1)!.path).toBe('/api/identity/admin/users?page=1&pageSize=50&role=developer&status=disabled');
    wrapper.unmount();
  });

  it('pages forward and back within the total', async () => {
    const { wrapper, calls } = await mountView(api({ total: 60 }));
    const button = (text: string) => wrapper.findAll('button').find(b => b.text() === text)!;
    expect(button('Previous').attributes('disabled')).toBeDefined();
    expect(button('Next').attributes('disabled')).toBeUndefined();

    await button('Next').trigger('click');
    await flushPromises();

    expect(lists(calls).at(-1)!.path).toContain('page=2');
    expect(button('Next').attributes('disabled')).toBeDefined();
    expect(button('Previous').attributes('disabled')).toBeUndefined();
    wrapper.unmount();
  });

  it('renders hostile text as text', async () => {
    const xss = '<img src=x onerror=alert(1)>';
    const { wrapper } = await mountView(api({ rows: () => [user(1, { displayName: xss, disabledReason: xss, status: 'disabled' })] }));

    expect(wrapper.find('tbody img').exists()).toBe(false);
    expect(wrapper.find('tbody').text()).toContain(xss);
    wrapper.unmount();
  });

  it('shows a load error', async () => {
    const { wrapper } = await mountView(() => problem('upstream-unavailable', 502));

    expect(wrapper.find('[role="alert"]').text()).toContain('not reachable');
    wrapper.unmount();
  });
});

describe('errors from loading the list', () => {
  const alerts = (wrapper: ReturnType<typeof mount>) => wrapper.findAll('[role="alert"]');
  const page = (...rows: AdminUser[]): Response => jsonResponse({ items: rows, page: 1, pageSize: 50, total: rows.length });
  const down = () => problem('upstream-unavailable', 502);
  const slow = () => problem('upstream-timeout', 504);
  const roleFilter = (wrapper: ReturnType<typeof mount>, value: string) => wrapper.findAll('.filters select')[0]!.setValue(value);

  /** Moi lan tai danh sach lay mot phan hoi theo thu tu; `null` thi cho test tu tra loi. */
  function scripted(script: Array<(() => Response) | null>, mutate?: Api['mutate']) {
    const held: Array<(r: Response) => void> = [];
    let n = 0;
    const handler: Handler = (path, init) => {
      if (init.method === 'POST' || init.method === 'PUT') {
        return mutate ? mutate(path, init) : jsonResponse(user(1));
      }

      const next = script[n++] ?? null;
      return next === null ? new Promise<Response>(resolve => held.push(resolve)) : next();
    };
    return { held, handler };
  }

  it('disappears once the list loads again', async () => {
    const { handler } = scripted([() => page(user(1)), down, () => page(user(2))]);
    const { wrapper } = await mountView(handler);
    await roleFilter(wrapper, 'developer');
    await flushPromises();
    expect(alerts(wrapper)).toHaveLength(1);

    await roleFilter(wrapper, 'user');
    await flushPromises();

    expect(alerts(wrapper)).toHaveLength(0);
    expect(wrapper.find('tbody').text()).toContain('u2@test.invalid');
    wrapper.unmount();
  });

  it('stays visible while the next load is running, without flickering', async () => {
    const { held, handler } = scripted([() => page(user(1)), down, null]);
    const { wrapper } = await mountView(handler);
    await roleFilter(wrapper, 'developer');
    await flushPromises();

    await roleFilter(wrapper, 'user');
    await flushPromises();
    expect(alerts(wrapper)).toHaveLength(1);

    held[0]!(page(user(2)));
    await flushPromises();
    expect(alerts(wrapper)).toHaveLength(0);
    wrapper.unmount();
  });

  it('a new failure replaces the old message directly', async () => {
    const { handler } = scripted([() => page(user(1)), down, slow]);
    const { wrapper } = await mountView(handler);
    await roleFilter(wrapper, 'developer');
    await flushPromises();
    expect(alerts(wrapper)[0]!.text()).toContain('not reachable');

    await roleFilter(wrapper, 'user');
    await flushPromises();

    expect(alerts(wrapper)).toHaveLength(1);
    expect(alerts(wrapper)[0]!.text()).toContain('took too long');
    wrapper.unmount();
  });

  it('a failed role change stays when the list loads again', async () => {
    const { handler } = scripted([() => page(user(1)), () => page(user(1))], () => problem('cannot-modify-admin', 409));
    const { wrapper } = await mountView(handler);
    await wrapper.find('tbody select').setValue('developer');
    await flushPromises();
    expect(alerts(wrapper)[0]!.text()).toContain('server command line');

    await roleFilter(wrapper, 'developer');
    await flushPromises();

    expect(alerts(wrapper)).toHaveLength(1);
    expect(alerts(wrapper)[0]!.text()).toContain('server command line');
    wrapper.unmount();
  });
});

describe('changing a role', () => {
  it('sends the new role and updates the row', async () => {
    const { wrapper, calls } = await mountView(api());

    await wrapper.find('tbody select').setValue('developer');
    await flushPromises();

    expect(mutations(calls)[0]!.path).toBe(`/api/identity/admin/users/${user(1).id}/role`);
    expect(JSON.parse(String(mutations(calls)[0]!.init.body))).toEqual({ role: 'developer' });
    wrapper.unmount();
  });

  it('never offers admin as a role', async () => {
    const { wrapper } = await mountView(api());

    expect(wrapper.find('tbody select').findAll('option').map(o => o.attributes('value'))).toEqual(['user', 'developer']);
    wrapper.unmount();
  });

  it('puts the select back when the server refuses', async () => {
    const { wrapper } = await mountView(api({ mutate: () => problem('cannot-modify-admin', 409) }));
    const select = wrapper.find('tbody select');

    await select.setValue('developer');
    await flushPromises();

    expect((select.element as HTMLSelectElement).value).toBe('user');
    expect(wrapper.find('[role="alert"]').text()).toContain('server command line');
    wrapper.unmount();
  });
});

describe('disabling and enabling', () => {
  it('asks for an optional reason and sends it', async () => {
    const { wrapper, calls } = await mountView(api());

    await wrapper.find(`button[aria-label="Disable ${user(1).email}"]`).trigger('click');
    await wrapper.find('#disable-reason').setValue('  spam  ');
    await wrapper.find('.disable-form').trigger('submit');
    await flushPromises();

    expect(mutations(calls)[0]!.path).toBe(`/api/identity/admin/users/${user(1).id}/disable`);
    expect(JSON.parse(String(mutations(calls)[0]!.init.body))).toEqual({ reason: 'spam' });
    expect(wrapper.find('.disable-form').exists()).toBe(false);
    wrapper.unmount();
  });

  it('sends no body without a reason', async () => {
    const { wrapper, calls } = await mountView(api());

    await wrapper.find(`button[aria-label="Disable ${user(1).email}"]`).trigger('click');
    await wrapper.find('.disable-form').trigger('submit');
    await flushPromises();

    expect(mutations(calls)[0]!.init.body).toBeUndefined();
    wrapper.unmount();
  });

  it('can be cancelled', async () => {
    const { wrapper, calls } = await mountView(api());

    await wrapper.find(`button[aria-label="Disable ${user(1).email}"]`).trigger('click');
    await wrapper.findAll('.disable-form button').find(b => b.text() === 'Cancel')!.trigger('click');

    expect(mutations(calls)).toEqual([]);
    expect(wrapper.find('.disable-form').exists()).toBe(false);
    wrapper.unmount();
  });

  it('shows invalid-reason beside the field and keeps the form', async () => {
    const { wrapper } = await mountView(api({ mutate: () => problem('invalid-reason', 400) }));

    await wrapper.find(`button[aria-label="Disable ${user(1).email}"]`).trigger('click');
    await wrapper.find('.disable-form').trigger('submit');
    await flushPromises();

    expect(wrapper.find('#disable-reason-error').text()).toContain('200 characters');
    expect(wrapper.find('#disable-reason').attributes('aria-describedby')).toBe('disable-reason-error');
    wrapper.unmount();
  });

  it('enables a disabled user and updates the row', async () => {
    const { wrapper, calls } = await mountView(api({ rows: () => [user(1, { status: 'disabled' })], mutate: () => jsonResponse(user(1)) }));

    await wrapper.find(`button[aria-label="Enable ${user(1).email}"]`).trigger('click');
    await flushPromises();

    expect(mutations(calls)[0]!.path).toBe(`/api/identity/admin/users/${user(1).id}/enable`);
    expect(wrapper.find(`button[aria-label="Disable ${user(1).email}"]`).exists()).toBe(true);
    wrapper.unmount();
  });

  it('reloads on user-not-found', async () => {
    const { wrapper, calls } = await mountView(api({ mutate: () => problem('user-not-found', 404) }));

    await wrapper.find('tbody select').setValue('developer');
    await flushPromises();

    expect(lists(calls)).toHaveLength(2);
    expect(wrapper.find('[role="alert"]').exists()).toBe(false);
    wrapper.unmount();
  });

  it('counts down on 429 and locks the row actions', async () => {
    const { wrapper } = await mountView(api({ mutate: () => problem('too-many-requests', 429, { 'Retry-After': '60' }) }));

    await wrapper.find('tbody select').setValue('developer');
    await flushPromises();

    expect(wrapper.find('[role="alert"]').text()).toContain('Try again in 60 s.');
    expect(wrapper.find('tbody select').attributes('disabled')).toBeDefined();
    wrapper.unmount();
  });
});

describe('protecting against self-harm is only a hint', () => {
  it('disables the controls on the signed-in admin\'s own row', async () => {
    const t = makeServices(api());
    t.signIn('admin');
    const selfId = t.services.store.read()!.user.id;
    t.setHandler(api({ rows: () => [user(1, { id: selfId, role: 'developer' })] }));
    const router = createAppRouter(createMemoryHistory(), () => t.services.store.read());
    const wrapper = mount(AdminUsersView, { global: { plugins: [router], provide: { [ServicesKey as symbol]: t.services } } });
    await flushPromises();

    expect(wrapper.find('tbody select').attributes('disabled')).toBeDefined();
    expect(wrapper.find('tbody').text()).toContain('Server only');
    wrapper.unmount();
  });

  it('shows no role control or disable on another admin', async () => {
    const { wrapper } = await mountView(api({ rows: () => [user(1, { role: 'admin' })] }));

    expect(wrapper.find('tbody select').exists()).toBe(false);
    expect(wrapper.find(`button[aria-label="Disable ${user(1).email}"]`).exists()).toBe(false);
    wrapper.unmount();
  });

  it('still reports what the server says when the UI allowed the action', async () => {
    const { wrapper } = await mountView(api({ mutate: () => problem('cannot-modify-self', 409) }));

    await wrapper.find(`button[aria-label="Disable ${user(1).email}"]`).trigger('click');
    await wrapper.find('.disable-form').trigger('submit');
    await flushPromises();

    expect(wrapper.find('[role="alert"]').text()).toContain('your own account');
    wrapper.unmount();
  });
});
