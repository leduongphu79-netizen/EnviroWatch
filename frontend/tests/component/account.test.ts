// @vitest-environment jsdom
import { flushPromises, mount, type VueWrapper } from '@vue/test-utils';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { nextTick } from 'vue';
import { createWebHistory } from 'vue-router';
import type { ApiKeyInfo, Profile } from '../../src/api/types';
import { ServicesKey } from '../../src/app/services';
import ApiKeysSection from '../../src/components/ApiKeysSection.vue';
import { createAppRouter } from '../../src/router';
import AccountView from '../../src/views/AccountView.vue';
import { apiKey, createdApiKey, profile } from '../fixtures/handoff';
import { flush } from '../fakes';
import { jsonResponse, makeServices, type Call, type Handler } from '../helpers/services';

const GOOD = 'correct-horse-battery';
const SECRET = 'ewk_abc123.SUPER-SECRET-VALUE';
const problem = (code: string, status: number, headers: Record<string, string> = {}) => jsonResponse({ type: `https://envirowatch.local/problems/${code}`, title: code, status, detail: 'd', traceId: 't' }, status, headers);

interface Api {
  me?: () => Profile;
  patch?: () => Response;
  password?: () => Response;
  keys?: () => ApiKeyInfo[];
  create?: () => Response;
  revoke?: () => Response;
}

function api(over: Api = {}): Handler {
  return (path, init) => {
    if (path.endsWith('/me/password')) {
      return over.password ? over.password() : jsonResponse(null, 204);
    }

    if (path.includes('/me/api-keys')) {
      if (init.method === 'POST') {
        return over.create ? over.create() : jsonResponse({ ...createdApiKey, key: SECRET }, 201);
      }

      if (init.method === 'DELETE') {
        return over.revoke ? over.revoke() : jsonResponse(null, 204);
      }

      return jsonResponse(over.keys ? over.keys() : [apiKey]);
    }

    if (path.endsWith('/identity/me') && init.method === 'PATCH') {
      return over.patch ? over.patch() : jsonResponse({ ...profile, displayName: 'New Name' });
    }

    return jsonResponse(over.me ? over.me() : profile);
  };
}

async function mountAccount(handler: Handler, role: 'user' | 'developer' | 'admin' = 'user') {
  const t = makeServices(handler);
  t.signIn(role);
  const router = createAppRouter(createWebHistory(), () => t.services.store.read());
  await router.push('/account');
  await router.isReady();
  const wrapper = mount(AccountView, { attachTo: document.body, global: { plugins: [router], provide: { [ServicesKey as symbol]: t.services } } });
  await flushPromises();
  return { ...t, router, wrapper };
}

async function changePassword(wrapper: VueWrapper, current: string, next: string) {
  await wrapper.find('#account-current').setValue(current);
  await wrapper.find('#account-new').setValue(next);
  await wrapper.findAll('form')[1]!.trigger('submit');
  await flushPromises();
}

function describedText(wrapper: VueWrapper, selector: string): string {
  const ids = wrapper.find(selector).attributes('aria-describedby') ?? '';
  return ids.split(' ').map(id => document.getElementById(id)?.textContent ?? '').join(' ');
}

beforeEach(() => {
  window.history.replaceState({}, '', '/');
});

afterEach(() => {
  document.body.innerHTML = '';
  vi.restoreAllMocks();
});

describe('AccountView profile', () => {
  it('loads the profile from R12', async () => {
    const { wrapper, calls } = await mountAccount(api({ me: () => ({ ...profile, email: 'from-api@test.invalid' }) }));

    expect(calls[0]!.path).toBe('/api/identity/me');
    expect(wrapper.find('dl').text()).toContain('from-api@test.invalid');
    wrapper.unmount();
  });

  it('saves the display name and updates the stored session', async () => {
    const { wrapper, calls, services } = await mountAccount(api());
    await wrapper.find('#account-name').setValue('New Name');

    await wrapper.findAll('form')[0]!.trigger('submit');
    await flushPromises();

    const patch = calls.find(c => c.init.method === 'PATCH')!;
    expect(JSON.parse(String(patch.init.body))).toEqual({ displayName: 'New Name' });
    expect(services.store.read()?.user.displayName).toBe('New Name');
    expect(wrapper.find('.saved').text()).toBe('Saved.');
    wrapper.unmount();
  });

  it('refuses an empty name without calling the server', async () => {
    const { wrapper, calls } = await mountAccount(api());
    await wrapper.find('#account-name').setValue('  ');

    await wrapper.findAll('form')[0]!.trigger('submit');
    await flushPromises();

    expect(calls.some(c => c.init.method === 'PATCH')).toBe(false);
    expect(wrapper.find('#account-name').attributes('aria-invalid')).toBe('true');
    wrapper.unmount();
  });

  it('shows invalid-display-name beside the field', async () => {
    const { wrapper } = await mountAccount(api({ patch: () => problem('invalid-display-name', 400) }));
    await wrapper.find('#account-name').setValue('x');

    await wrapper.findAll('form')[0]!.trigger('submit');
    await flushPromises();

    expect(describedText(wrapper, '#account-name')).toContain('display name');
    wrapper.unmount();
  });

  it('aborts the profile load when leaving', async () => {
    const t = await mountAccount(() => new Promise(() => undefined));
    const signal = t.calls[0]!.init.signal as AbortSignal;

    t.wrapper.unmount();

    expect(signal.aborted).toBe(true);
  });
});

describe('AccountView change password', () => {
  it('has the right autocomplete values', async () => {
    const { wrapper } = await mountAccount(api());

    expect(wrapper.find('#account-current').attributes('autocomplete')).toBe('current-password');
    expect(wrapper.find('#account-new').attributes('autocomplete')).toBe('new-password');
    wrapper.unmount();
  });

  it('on success clears the session and goes to login', async () => {
    const { wrapper, calls, services, router, world } = await mountAccount(api());

    await changePassword(wrapper, 'old-password-old', GOOD);
    await vi.waitFor(() => expect(router.currentRoute.value.name).toBe('login'));

    expect(JSON.parse(String(calls.find(c => c.path.endsWith('/me/password'))!.init.body))).toEqual({ currentPassword: 'old-password-old', newPassword: GOOD });
    expect(services.store.read()).toBeNull();
    expect(world.storage.data.has('ew.session')).toBe(false);
    expect(router.options.history.state['passwordChanged']).toBe(true);
    wrapper.unmount();
  });

  it('keeps the session on a failure', async () => {
    const { wrapper, services } = await mountAccount(api({ password: () => problem('invalid-current-password', 400) }));

    await changePassword(wrapper, 'wrong', GOOD);

    expect(services.store.read()).not.toBeNull();
    expect(describedText(wrapper, '#account-current')).toContain('current password is incorrect');
    wrapper.unmount();
  });

  it('shows invalid-password beside the new password', async () => {
    const { wrapper } = await mountAccount(api({ password: () => problem('invalid-password', 400) }));

    await changePassword(wrapper, 'old', GOOD);

    expect(describedText(wrapper, '#account-new')).toContain('15 to 128');
    wrapper.unmount();
  });

  it('does not spend a request on an obviously short password', async () => {
    const { wrapper, calls } = await mountAccount(api());

    await changePassword(wrapper, 'old', 'short');

    expect(calls.some(c => c.path.endsWith('/me/password'))).toBe(false);
    expect(wrapper.find('#account-new').attributes('aria-invalid')).toBe('true');
    wrapper.unmount();
  });

  it('counts down on 429 under auth-strict', async () => {
    const { wrapper, services } = await mountAccount(api({ password: () => problem('too-many-requests', 429, { 'Retry-After': '60' }) }));

    await changePassword(wrapper, 'old', GOOD);

    expect(wrapper.find('[role="alert"]').text()).toContain('Try again in 60 s.');
    expect(services.blocks.remainingMs('auth-strict')).toBe(60_000);
    wrapper.unmount();
  });
});

describe('AccountView sign out', () => {
  it('signs out through the coordinator and goes to login', async () => {
    const { wrapper, services, world, router } = await mountAccount(api());
    const token = services.store.read()!.refreshToken;

    await wrapper.findAll('button').find(b => b.text() === 'Sign out')!.trigger('click');
    await flushPromises();
    await flush();
    await vi.waitFor(() => expect(router.currentRoute.value.name).toBe('login'));

    expect(services.store.read()).toBeNull();
    expect(world.identity.logoutCalls).toEqual([token]);
    wrapper.unmount();
  });
});

describe('API keys visibility', () => {
  it.each(['developer', 'admin'] as const)('shows the section to %s', async role => {
    const { wrapper } = await mountAccount(api({ me: () => ({ ...profile, role }) }), role);

    expect(wrapper.find('#keys-heading').exists()).toBe(true);
    wrapper.unmount();
  });

  it('hides the section from a plain user and never calls R16', async () => {
    const { wrapper, calls } = await mountAccount(api());

    expect(wrapper.find('#keys-heading').exists()).toBe(false);
    expect(calls.some(c => c.path.includes('api-keys'))).toBe(false);
    wrapper.unmount();
  });
});

describe('API key secrecy', () => {
  async function withKey(handler: Handler = api({ me: () => ({ ...profile, role: 'developer' }) })) {
    const t = await mountAccount(handler, 'developer');
    await t.wrapper.find('#key-name').setValue('ci');
    await t.wrapper.findAll('form').at(-1)!.trigger('submit');
    await flushPromises();
    return t;
  }

  function assertNoSecretAnywhere(t: Awaited<ReturnType<typeof withKey>>): void {
    expect(document.body.innerHTML).not.toContain(SECRET);
    for (const [key, value] of t.world.storage.data) {
      expect(`${key}=${value}`).not.toContain(SECRET);
    }

    expect(JSON.stringify(window.localStorage)).not.toContain(SECRET);
    expect(JSON.stringify(window.sessionStorage)).not.toContain(SECRET);
    expect(window.location.href).not.toContain(SECRET);
    expect(t.router.currentRoute.value.fullPath).not.toContain(SECRET);
    expect(JSON.stringify(window.history.state)).not.toContain(SECRET);
  }

  it('shows the key once, with a warning', async () => {
    const t = await withKey();

    expect(t.wrapper.find('.new-key code').text()).toBe(SECRET);
    expect(t.wrapper.find('.new-key').text()).toContain('will not be shown again');
    t.wrapper.unmount();
  });

  it('never puts the key in storage, the URL or history state while shown', async () => {
    const t = await withKey();

    expect(JSON.stringify(window.localStorage)).not.toContain(SECRET);
    expect(JSON.stringify(window.sessionStorage)).not.toContain(SECRET);

    for (const [key, value] of t.world.storage.data) {
      expect(`${key}=${value}`).not.toContain(SECRET);
    }

    expect(window.location.href).not.toContain(SECRET);
    expect(JSON.stringify(window.history.state)).not.toContain(SECRET);
    t.wrapper.unmount();
  });

  it('never logs the key', async () => {
    const spies = (['log', 'info', 'warn', 'error', 'debug'] as const).map(level => vi.spyOn(console, level));

    const t = await withKey();

    for (const spy of spies) {
      expect(JSON.stringify(spy.mock.calls)).not.toContain(SECRET);
    }

    t.wrapper.unmount();
  });

  it('is gone from the DOM and storage after leaving the page', async () => {
    const t = await withKey();

    t.wrapper.unmount();
    await nextTick();

    assertNoSecretAnywhere(t);
  });

  it('clears the variable holding the key when leaving', async () => {
    const t = await withKey();
    const section = t.wrapper.findComponent(ApiKeysSection);
    const vm = section.vm as unknown as { created: unknown };
    expect(vm.created).not.toBeNull();

    t.wrapper.unmount();

    expect(vm.created).toBeNull();
  });

  it('does not come back when returning to the page', async () => {
    const t = await withKey();
    t.wrapper.unmount();

    const again = mount(AccountView, { attachTo: document.body, global: { plugins: [t.router], provide: { [ServicesKey as symbol]: t.services } } });
    await flushPromises();

    expect(again.text()).not.toContain(SECRET);
    again.unmount();
  });

  it('is removed from the page by Done', async () => {
    const t = await withKey();

    await t.wrapper.findAll('button').find(b => b.text() === 'Done')!.trigger('click');

    expect(document.body.innerHTML).not.toContain(SECRET);
    t.wrapper.unmount();
  });

  it('copies to the clipboard on request', async () => {
    const writeText = vi.fn(async () => undefined);
    Object.defineProperty(navigator, 'clipboard', { configurable: true, value: { writeText } });
    const t = await withKey();

    await t.wrapper.findAll('button').find(b => b.text() === 'Copy')!.trigger('click');
    await flushPromises();

    expect(writeText).toHaveBeenCalledWith(SECRET);
    expect(t.wrapper.findAll('button').some(b => b.text() === 'Copied')).toBe(true);
    t.wrapper.unmount();
  });

  it('lists only the public prefix afterwards', async () => {
    const t = await withKey();

    expect(t.wrapper.find('table').text()).toContain(apiKey.prefix);
    expect(t.wrapper.find('table').text()).not.toContain(SECRET);
    t.wrapper.unmount();
  });

  it('forgets an earlier key when another is requested', async () => {
    const t = await withKey();
    t.setHandler(api({ me: () => ({ ...profile, role: 'developer' }), create: () => problem('api-key-limit-reached', 409) }));
    await t.wrapper.find('#key-name').setValue('second');

    await t.wrapper.findAll('form').at(-1)!.trigger('submit');
    await flushPromises();

    expect(document.body.innerHTML).not.toContain(SECRET);
    expect(t.wrapper.find('[role="alert"]').text()).toContain('limit of 5');
    t.wrapper.unmount();
  });
});

describe('API key management', () => {
  const dev = (over: Api = {}) => api({ me: () => ({ ...profile, role: 'developer' }), ...over });
  const keyCalls = (calls: Call[], method: string) => calls.filter(c => c.path.includes('api-keys') && c.init.method === method);

  it('sends the name', async () => {
    const t = await mountAccount(dev(), 'developer');
    await t.wrapper.find('#key-name').setValue('ci');

    await t.wrapper.findAll('form').at(-1)!.trigger('submit');
    await flushPromises();

    expect(JSON.parse(String(keyCalls(t.calls, 'POST')[0]!.init.body))).toEqual({ name: 'ci' });
    expect((t.wrapper.find('#key-name').element as HTMLInputElement).value).toBe('');
    t.wrapper.unmount();
  });

  it('refuses an empty name', async () => {
    const t = await mountAccount(dev(), 'developer');

    await t.wrapper.findAll('form').at(-1)!.trigger('submit');
    await flushPromises();

    expect(keyCalls(t.calls, 'POST')).toEqual([]);
    expect(t.wrapper.find('#key-name').attributes('aria-invalid')).toBe('true');
    t.wrapper.unmount();
  });

  it('shows invalid-api-key-name beside the field', async () => {
    const t = await mountAccount(dev({ create: () => problem('invalid-api-key-name', 400) }), 'developer');
    await t.wrapper.find('#key-name').setValue('x');

    await t.wrapper.findAll('form').at(-1)!.trigger('submit');
    await flushPromises();

    expect(describedText(t.wrapper, '#key-name')).toContain('key name');
    t.wrapper.unmount();
  });

  it('revokes after confirmation', async () => {
    vi.spyOn(window, 'confirm').mockReturnValue(true);
    const t = await mountAccount(dev(), 'developer');

    await t.wrapper.find(`button[aria-label="Revoke ${apiKey.name}"]`).trigger('click');
    await flushPromises();

    expect(keyCalls(t.calls, 'DELETE')[0]!.path).toBe(`/api/identity/me/api-keys/${apiKey.id}`);
    t.wrapper.unmount();
  });

  it('does nothing when the confirmation is declined', async () => {
    vi.spyOn(window, 'confirm').mockReturnValue(false);
    const t = await mountAccount(dev(), 'developer');

    await t.wrapper.find(`button[aria-label="Revoke ${apiKey.name}"]`).trigger('click');
    await flushPromises();

    expect(keyCalls(t.calls, 'DELETE')).toEqual([]);
    t.wrapper.unmount();
  });

  it('offers no revoke on a revoked key', async () => {
    const t = await mountAccount(dev({ keys: () => [{ ...apiKey, revokedAt: '2026-11-08T00:00:00Z' }] }), 'developer');

    expect(t.wrapper.find('table').text()).toContain('Revoked');
    expect(t.wrapper.find(`button[aria-label="Revoke ${apiKey.name}"]`).exists()).toBe(false);
    t.wrapper.unmount();
  });

  it('reloads on api-key-not-found', async () => {
    vi.spyOn(window, 'confirm').mockReturnValue(true);
    const t = await mountAccount(dev({ revoke: () => problem('api-key-not-found', 404) }), 'developer');
    const before = t.calls.filter(c => c.path.endsWith('/api-keys')).length;

    await t.wrapper.find(`button[aria-label="Revoke ${apiKey.name}"]`).trigger('click');
    await flushPromises();

    expect(t.calls.filter(c => c.path.endsWith('/api-keys')).length).toBe(before + 1);
    expect(t.wrapper.find('[role="alert"]').exists()).toBe(false);
    t.wrapper.unmount();
  });
});
