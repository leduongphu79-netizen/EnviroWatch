// @vitest-environment jsdom
import { flushPromises, mount, type VueWrapper } from '@vue/test-utils';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { nextTick } from 'vue';
import { createWebHistory } from 'vue-router';
import { ServicesKey } from '../../src/app/services';
import { createAppRouter } from '../../src/router';
import { classifyAuthProblem, passwordTooShort } from '../../src/views/authForm';
import LoginView from '../../src/views/LoginView.vue';
import RegisterView from '../../src/views/RegisterView.vue';
import { ApiError } from '../../src/api/problem';
import { problems, profile, tokenResponse } from '../fixtures/handoff';
import { jsonResponse, makeServices, type Handler } from '../helpers/services';

const GOOD_PASSWORD = 'correct-horse-battery';
const problemBase = 'https://envirowatch.local/problems/';
const err = (code: string, status: number, headers: Record<string, string> = {}) => jsonResponse({ type: problemBase + code, title: code, status, detail: 'server text', traceId: 't-1' }, status, headers);

async function mountView(view: typeof LoginView | typeof RegisterView, path: string, handler: Handler, state?: Record<string, unknown>) {
  const t = makeServices(handler);
  const router = createAppRouter(createWebHistory(), () => t.services.store.read());
  await router.push(state ? { path, state } as never : path);
  await router.isReady();
  const wrapper = mount(view, { attachTo: document.body, global: { plugins: [router], provide: { [ServicesKey as symbol]: t.services } } });
  await flushPromises();
  return { ...t, router, wrapper };
}

function bodyOf(init: RequestInit): unknown {
  return JSON.parse(String(init.body));
}

async function fillLogin(wrapper: VueWrapper, email = 'a@test.invalid', password = GOOD_PASSWORD) {
  await wrapper.find('#login-email').setValue(email);
  await wrapper.find('#login-password').setValue(password);
  await wrapper.find('form').trigger('submit');
  await flushPromises();
}

async function fillRegister(wrapper: VueWrapper, email = 'a@test.invalid', name = 'A', password = GOOD_PASSWORD) {
  await wrapper.find('#register-email').setValue(email);
  await wrapper.find('#register-name').setValue(name);
  await wrapper.find('#register-password').setValue(password);
  await wrapper.find('form').trigger('submit');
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
});

describe('classifyAuthProblem', () => {
  it.each([
    ['invalid-email', 'email'],
    ['email-taken', 'email'],
    ['invalid-password', 'password'],
    ['invalid-display-name', 'displayName'],
  ])('puts %s beside the %s field', (code, field) => {
    expect(classifyAuthProblem(new ApiError({ status: 400, code }))).toMatchObject({ kind: 'field', field });
  });

  it('gives the two 429 kinds different messages', () => {
    const attempts = classifyAuthProblem(new ApiError({ status: 429, code: 'too-many-attempts', retryAfter: 120 }));
    const requests = classifyAuthProblem(new ApiError({ status: 429, code: 'too-many-requests', retryAfter: 60 }));

    expect(attempts).toMatchObject({ kind: 'retry', seconds: 120 });
    expect(requests).toMatchObject({ kind: 'retry', seconds: 60 });
    expect((attempts as { message: string }).message).not.toBe((requests as { message: string }).message);
  });

  it('defaults a missing Retry-After to 60 seconds', () => {
    expect(classifyAuthProblem(new ApiError({ status: 429, code: 'too-many-requests' }))).toMatchObject({ seconds: 60 });
  });

  it('treats anything else as a form-level problem', () => {
    expect(classifyAuthProblem(new ApiError({ status: 401, code: 'invalid-credentials' }))).toMatchObject({ kind: 'form' });
    expect(classifyAuthProblem(new Error('boom'))).toMatchObject({ kind: 'form' });
  });

  it('is not fooled by a prototype key as a code', () => {
    expect(classifyAuthProblem(new ApiError({ status: 400, code: 'constructor' }))).toMatchObject({ kind: 'form' });
  });
});

describe('passwordTooShort', () => {
  it('counts characters rather than UTF-16 units', () => {
    expect(passwordTooShort('😀'.repeat(14))).toBe(true);
    expect(passwordTooShort('😀'.repeat(15))).toBe(false);
    expect(passwordTooShort('a'.repeat(14))).toBe(true);
    expect(passwordTooShort('a'.repeat(15))).toBe(false);
  });
});

describe('LoginView', () => {
  it('has real labels and the right autocomplete values', async () => {
    const { wrapper } = await mountView(LoginView, '/login', () => jsonResponse({}));

    for (const [id, autocomplete] of [['login-email', 'email'], ['login-password', 'current-password']] as const) {
      expect(wrapper.find(`label[for="${id}"]`).exists()).toBe(true);
      expect(wrapper.find(`#${id}`).attributes('autocomplete')).toBe(autocomplete);
    }

    expect(wrapper.find('h1').text()).toBe('Sign in');
    wrapper.unmount();
  });

  it('marks empty fields without calling the server, and focuses the first', async () => {
    const { wrapper, calls } = await mountView(LoginView, '/login', () => jsonResponse({}));

    await wrapper.find('form').trigger('submit');
    await nextTick();
    await nextTick();

    expect(calls).toEqual([]);
    expect(wrapper.find('#login-email').attributes('aria-invalid')).toBe('true');
    expect(wrapper.find('#login-password').attributes('aria-invalid')).toBe('true');
    expect(describedText(wrapper, '#login-email')).toContain('Enter your email');
    expect(document.activeElement?.id).toBe('login-email');
    wrapper.unmount();
  });

  it('has no aria-invalid before an error', async () => {
    const { wrapper } = await mountView(LoginView, '/login', () => jsonResponse({}));

    expect(wrapper.find('#login-email').attributes('aria-invalid')).toBeUndefined();
    expect(wrapper.find('#login-email').attributes('aria-describedby')).toBeUndefined();
    wrapper.unmount();
  });

  it('sends the credentials, stores the session and goes home', async () => {
    const { wrapper, calls, services, router } = await mountView(LoginView, '/login', () => jsonResponse(tokenResponse));

    await fillLogin(wrapper);

    expect(calls[0]!.path).toBe('/api/identity/auth/login');
    expect(bodyOf(calls[0]!.init)).toEqual({ email: 'a@test.invalid', password: GOOD_PASSWORD });
    expect(new Headers(calls[0]!.init.headers).has('Authorization')).toBe(false);
    expect(services.store.read()?.user.email).toBe(tokenResponse.user.email);
    await vi.waitFor(() => expect(router.currentRoute.value.path).toBe('/'));
    wrapper.unmount();
  });

  it('follows a safe redirect', async () => {
    const { wrapper, router } = await mountView(LoginView, '/login?redirect=/regions/hanoi', () => jsonResponse(tokenResponse));

    await fillLogin(wrapper);

    await vi.waitFor(() => expect(router.currentRoute.value.path).toBe('/regions/hanoi'));
    wrapper.unmount();
  });

  it.each([['//evil.example'], ['https://evil.example/'], ['/login'], ['/register']])('ignores the unsafe redirect %s', async target => {
    const { wrapper, router } = await mountView(LoginView, `/login?redirect=${encodeURIComponent(target)}`, () => jsonResponse(tokenResponse));

    await fillLogin(wrapper);

    await vi.waitFor(() => expect(router.currentRoute.value.path).toBe('/'));
    wrapper.unmount();
  });

  it('shows invalid-credentials at form level, not on a field', async () => {
    const { wrapper, services } = await mountView(LoginView, '/login', () => jsonResponse(problems.invalidCredentials, 401));

    await fillLogin(wrapper);

    expect(wrapper.find('[role="alert"]').text()).toContain('Email or password is incorrect.');
    expect(wrapper.find('[aria-invalid="true"]').exists()).toBe(false);
    expect(services.store.read()).toBeNull();
    wrapper.unmount();
  });

  it('shows its own text rather than the server detail, with a reference', async () => {
    const { wrapper } = await mountView(LoginView, '/login', () => err('account-disabled', 403, { 'X-Request-Id': 'req-9' }));

    await fillLogin(wrapper);

    const alert = wrapper.find('[role="alert"]').text();
    expect(alert).toContain('This account has been disabled');
    expect(alert).not.toContain('server text');
    expect(alert).toContain('req-9');
    wrapper.unmount();
  });

  it('counts down too-many-attempts, disables the button, then re-enables it', async () => {
    const { wrapper, world } = await mountView(LoginView, '/login', () => err('too-many-attempts', 429, { 'Retry-After': '3' }));

    await fillLogin(wrapper);

    const button = wrapper.find('button[type="submit"]');
    expect(wrapper.find('[role="alert"]').text()).toContain('sign-in attempts for this account');
    expect(wrapper.find('[role="alert"]').text()).toContain('Try again in 3 s.');
    expect(button.attributes('disabled')).toBeDefined();

    await world.clock.advance(1000);
    await nextTick();
    expect(wrapper.find('[role="alert"]').text()).toContain('Try again in 2 s.');

    await world.clock.advance(2000);
    await nextTick();
    expect(wrapper.find('[role="alert"]').exists()).toBe(false);
    expect(button.attributes('disabled')).toBeUndefined();
    wrapper.unmount();
  });

  it('words too-many-requests differently and records the block', async () => {
    const { wrapper, services } = await mountView(LoginView, '/login', () => err('too-many-requests', 429, { 'Retry-After': '60' }));

    await fillLogin(wrapper);

    expect(wrapper.find('[role="alert"]').text()).toContain('from your network');
    expect(services.blocks.remainingMs('auth-strict')).toBe(60_000);
    wrapper.unmount();
  });

  it('does not block other emails after too-many-attempts', async () => {
    const { wrapper, services } = await mountView(LoginView, '/login', () => err('too-many-attempts', 429, { 'Retry-After': '60' }));

    await fillLogin(wrapper);

    expect(services.blocks.remainingMs('auth-strict')).toBe(0);
    wrapper.unmount();
  });

  it('survives a network failure', async () => {
    const { wrapper } = await mountView(LoginView, '/login', () => Promise.reject(new TypeError('offline')));

    await fillLogin(wrapper);

    expect(wrapper.find('[role="alert"]').text()).toContain('Could not reach the server');
    wrapper.unmount();
  });

  it('prefills the email and confirms after registration', async () => {
    const { wrapper } = await mountView(LoginView, '/login', () => jsonResponse({}), { email: 'new@test.invalid', registered: true });

    expect((wrapper.find('#login-email').element as HTMLInputElement).value).toBe('new@test.invalid');
    expect(wrapper.find('[role="status"]').text()).toContain('Account created');
    wrapper.unmount();
  });

  it('treats a partly valid success response as a failure and stores nothing', async () => {
    const partial = { accessToken: 'x', refreshToken: 'y', expiresIn: 900, user: { id: 'u' } };
    const { wrapper, services, router, world } = await mountView(LoginView, '/login', () => jsonResponse(partial));

    await fillLogin(wrapper);

    expect(services.store.read()).toBeNull();
    expect(world.storage.data.has('ew.session')).toBe(false);
    expect(wrapper.find('[role="alert"]').exists()).toBe(true);
    expect(router.currentRoute.value.path).toBe('/login');
    wrapper.unmount();
  });

  it('rejects a malformed success response without storing anything', async () => {
    const { wrapper, services } = await mountView(LoginView, '/login', () => jsonResponse({ accessToken: 'x' }));

    await fillLogin(wrapper);

    expect(services.store.read()).toBeNull();
    expect(wrapper.find('[role="alert"]').exists()).toBe(true);
    wrapper.unmount();
  });
});

describe('RegisterView', () => {
  it('has real labels, the right autocomplete values and a hint tied to the password', async () => {
    const { wrapper } = await mountView(RegisterView, '/register', () => jsonResponse({}));

    for (const [id, autocomplete] of [['register-email', 'email'], ['register-name', 'nickname'], ['register-password', 'new-password']] as const) {
      expect(wrapper.find(`label[for="${id}"]`).exists()).toBe(true);
      expect(wrapper.find(`#${id}`).attributes('autocomplete')).toBe(autocomplete);
    }

    expect(describedText(wrapper, '#register-password')).toContain('15 to 128');
    wrapper.unmount();
  });

  it('does not spend a request on an obviously short password', async () => {
    const { wrapper, calls } = await mountView(RegisterView, '/register', () => jsonResponse(profile, 201));

    await fillRegister(wrapper, 'a@test.invalid', 'A', 'short');

    expect(calls).toEqual([]);
    expect(wrapper.find('#register-password').attributes('aria-invalid')).toBe('true');
    wrapper.unmount();
  });

  it('marks every empty field', async () => {
    const { wrapper, calls } = await mountView(RegisterView, '/register', () => jsonResponse(profile, 201));

    await wrapper.find('form').trigger('submit');
    await flushPromises();

    expect(calls).toEqual([]);
    expect(wrapper.findAll('[aria-invalid="true"]')).toHaveLength(3);
    wrapper.unmount();
  });

  it.each([
    ['invalid-email', 400, '#register-email', 'valid email'],
    ['email-taken', 409, '#register-email', 'already exists'],
    ['invalid-password', 400, '#register-password', '15 to 128'],
    ['invalid-display-name', 400, '#register-name', 'display name'],
  ])('shows %s beside its field', async (code, status, selector, text) => {
    const { wrapper } = await mountView(RegisterView, '/register', () => err(code, status));

    await fillRegister(wrapper);

    expect(wrapper.find(selector).attributes('aria-invalid')).toBe('true');
    expect(describedText(wrapper, selector)).toContain(text);
    wrapper.unmount();
  });

  it('counts down on 429', async () => {
    const { wrapper } = await mountView(RegisterView, '/register', () => err('too-many-requests', 429, { 'Retry-After': '60' }));

    await fillRegister(wrapper);

    expect(wrapper.find('[role="alert"]').text()).toContain('Try again in 60 s.');
    expect(wrapper.find('button[type="submit"]').attributes('disabled')).toBeDefined();
    wrapper.unmount();
  });

  it('goes to login with the email in history state, not in the URL', async () => {
    const { wrapper, calls, router } = await mountView(RegisterView, '/register', () => jsonResponse(profile, 201));

    await fillRegister(wrapper, 'new@test.invalid');

    expect(bodyOf(calls[0]!.init)).toEqual({ email: 'new@test.invalid', displayName: 'A', password: GOOD_PASSWORD });
    await vi.waitFor(() => expect(router.currentRoute.value.name).toBe('login'));
    expect(router.currentRoute.value.fullPath).not.toContain('new@test.invalid');
    expect(window.location.href).not.toContain('new@test.invalid');
    expect(router.options.history.state['email']).toBe('new@test.invalid');
    wrapper.unmount();
  });

  it('keeps a safe redirect through to login', async () => {
    const { wrapper, router } = await mountView(RegisterView, '/register?redirect=/regions/hanoi', () => jsonResponse(profile, 201));

    await fillRegister(wrapper);

    await vi.waitFor(() => expect(router.currentRoute.value.query['redirect']).toBe('/regions/hanoi'));
    wrapper.unmount();
  });
});
