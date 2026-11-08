import { describe, expect, it, vi } from 'vitest';
import { ApiClient, createTransport, type RequestOptions } from '../../src/api/client';
import { ApiError } from '../../src/api/problem';
import { PROACTIVE_WINDOW_MS, SessionEndedError, type Transport } from '../../src/auth/refresh';
import { RateLimitBlocks } from '../../src/ratelimit/blocks';
import { problems } from '../fixtures/handoff';
import { flush } from '../fakes';
import { World, type Tab } from '../fakes/world';

const PATH = '/api/identity/me';
const REQUIRED: RequestOptions = { auth: 'required', scope: 'account' };
const OPTIONAL: RequestOptions = { auth: 'optional', scope: 'data' };
const NONE: RequestOptions = { auth: 'none', scope: 'auth-strict', method: 'POST' };

function problem(body: unknown, status: number, headers: Record<string, string> = {}): Response {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/problem+json', ...headers } });
}

function ok(body: unknown = { ok: true }): Response {
  return new Response(JSON.stringify(body), { status: 200, headers: { 'Content-Type': 'application/json' } });
}

interface Call {
  path: string;
  init: RequestInit;
  authorization: string | null;
}

function harness() {
  const world = new World();
  const onEnded = vi.fn();
  const script: Array<(call: Call) => Response | Promise<Response>> = [];
  const calls: Call[] = [];

  const transport: Transport = async (path, init) => {
    const authorization = new Headers(init.headers).get('Authorization');
    const call = { path, init, authorization };
    calls.push(call);
    const scripted = script.shift();
    if (scripted !== undefined) {
      return scripted(call);
    }

    // Mac dinh giong Gateway + service that: token het hieu luc thi 401.
    if (authorization !== null && !world.identity.isAccessValid(authorization.replace('Bearer ', ''))) {
      return problem(problems.gatewayUnauthorized, 401);
    }

    return ok();
  };

  const clientFor = (tab: Tab) =>
    new ApiClient({
      transport,
      store: tab.store,
      coordinator: tab.coordinator,
      blocks: new RateLimitBlocks(world.storage.tab(), world.clock),
      clock: world.clock,
      onSessionEnded: onEnded,
    });

  const tab = world.openTab();
  return { world, tab, calls, script, onEnded, client: clientFor(tab), clientFor };
}

function revoke(world: World, accessToken: string): void {
  const original = world.identity.isAccessValid.bind(world.identity);
  world.identity.isAccessValid = token => token !== accessToken && original(token);
}

describe('createTransport', () => {
  function stubFetch() {
    const seen: Array<{ url: string; init: RequestInit }> = [];
    const fetchImpl = async (url: string, init: RequestInit) => {
      seen.push({ url, init });
      return new Response(null, { status: 204 });
    };
    return { seen, fetchImpl };
  }

  it('joins the path to the configured origin', async () => {
    const { seen, fetchImpl } = stubFetch();

    await createTransport({ baseUrl: 'http://localhost:5000/', fetchImpl })('/api/environmental/regions', {});

    expect(seen[0]!.url).toBe('http://localhost:5000/api/environmental/regions');
  });

  it('never sends cookies', async () => {
    const { seen, fetchImpl } = stubFetch();

    await createTransport({ baseUrl: 'http://localhost:5000', fetchImpl })('/api/x', { credentials: 'include' });

    expect(seen[0]!.init.credentials).toBe('omit');
  });

  it.each([
    ['https://evil.example/api/x'],
    ['//evil.example/api/x'],
    ['http://localhost:5000/api/x'],
    ['api/x'],
    ['/health'],
    [''],
  ])('refuses %j so a token can never leave for another origin', path => {
    const { seen, fetchImpl } = stubFetch();

    expect(() => createTransport({ baseUrl: 'http://localhost:5000', fetchImpl })(path, {})).toThrow(TypeError);
    expect(seen).toEqual([]);
  });

  it('always attaches a timeout signal', async () => {
    const { seen, fetchImpl } = stubFetch();

    await createTransport({ baseUrl: 'http://localhost:5000', fetchImpl })('/api/x', {});

    expect(seen[0]!.init.signal).toBeInstanceOf(AbortSignal);
  });

  it('aborts when the timeout passes', async () => {
    const fetchImpl = (_url: string, init: RequestInit) =>
      new Promise<Response>((_resolve, reject) => {
        init.signal!.addEventListener('abort', () => reject(init.signal!.reason as Error));
      });

    await expect(createTransport({ baseUrl: 'http://localhost:5000', fetchImpl })('/api/x', { timeoutMs: 5 })).rejects.toMatchObject({ name: 'TimeoutError' });
  });

  it('aborts when the caller aborts', async () => {
    const caller = new AbortController();
    const fetchImpl = (_url: string, init: RequestInit) =>
      new Promise<Response>((_resolve, reject) => {
        init.signal!.addEventListener('abort', () => reject(init.signal!.reason as Error));
      });

    const pending = createTransport({ baseUrl: 'http://localhost:5000', fetchImpl })('/api/x', { signal: caller.signal });
    caller.abort();

    await expect(pending).rejects.toMatchObject({ name: 'AbortError' });
  });
});

describe('ApiClient credentials', () => {
  it('attaches the Bearer token when signed in', async () => {
    const { world, tab, client, calls } = harness();
    const session = world.signIn(tab);

    await client.request(PATH, REQUIRED);

    expect(calls[0]!.authorization).toBe(`Bearer ${session.accessToken}`);
  });

  it('sends no Authorization header at all when signed out on an optional route', async () => {
    const { client, calls } = harness();

    await client.request('/api/environmental/regions', OPTIONAL);

    expect(calls).toHaveLength(1);
    expect(calls[0]!.authorization).toBeNull();
  });

  it('refuses a required route without a session, without touching the network', async () => {
    const { client, calls } = harness();

    await expect(client.request(PATH, REQUIRED)).rejects.toBeInstanceOf(SessionEndedError);
    expect(calls).toEqual([]);
  });

  it('never attaches a token on auth: none, even when signed in', async () => {
    const { world, tab, client, calls } = harness();
    world.signIn(tab);

    await client.request('/api/identity/auth/login', { ...NONE, body: {} });

    expect(calls[0]!.authorization).toBeNull();
  });
});

describe('ApiClient request shape', () => {
  it('sends JSON with a content type when there is a body', async () => {
    const { world, tab, client, calls } = harness();
    world.signIn(tab);

    await client.request(PATH, { ...REQUIRED, method: 'PATCH', body: { displayName: 'A' } });

    expect(calls[0]!.init.method).toBe('PATCH');
    expect(calls[0]!.init.body).toBe('{"displayName":"A"}');
    expect(new Headers(calls[0]!.init.headers).get('Content-Type')).toBe('application/json');
  });

  it('adds no Content-Type to a GET, so anonymous reads stay simple requests', async () => {
    const { client, calls } = harness();

    await client.request('/api/environmental/map', OPTIONAL);

    expect(calls[0]!.init.method).toBe('GET');
    expect(new Headers(calls[0]!.init.headers).has('Content-Type')).toBe(false);
    expect(new Headers(calls[0]!.init.headers).has('X-Request-Id')).toBe(false);
  });

  it('returns parsed JSON', async () => {
    const { client, script } = harness();
    script.push(() => ok({ unread: 3, capped: false }));

    await expect(client.request('/api/x', OPTIONAL)).resolves.toEqual({ unread: 3, capped: false });
  });

  it('returns undefined for 204', async () => {
    const { client, script } = harness();
    script.push(() => new Response(null, { status: 204 }));

    await expect(client.request('/api/x', OPTIONAL)).resolves.toBeUndefined();
  });

  it('turns a failure into ApiError with its code and Retry-After', async () => {
    const { client, script } = harness();
    script.push(() => problem(problems.notificationNotFound, 404, { 'X-Request-Id': 'req-1' }));

    const error = await client.request('/api/x', OPTIONAL).catch(e => e as ApiError);

    expect(error).toBeInstanceOf(ApiError);
    expect((error as ApiError).code).toBe('notification-not-found');
    expect((error as ApiError).requestId).toBe('req-1');
  });

  it('reports a network failure as network-error', async () => {
    const { client, script } = harness();
    script.push(() => Promise.reject(new TypeError('Failed to fetch')));

    await expect(client.request('/api/x', OPTIONAL)).rejects.toMatchObject({ status: 0, code: 'network-error' });
  });

  it('lets a caller abort propagate instead of reporting a network error', async () => {
    const { client, script } = harness();
    const caller = new AbortController();
    caller.abort();
    script.push(() => Promise.reject(new DOMException('Aborted', 'AbortError')));

    await expect(client.request('/api/x', { ...OPTIONAL, signal: caller.signal })).rejects.toMatchObject({ name: 'AbortError' });
  });
});

describe('ApiClient proactive refresh', () => {
  const lifetime = 900_000;

  it('does not refresh with 61 seconds left', async () => {
    const { world, tab, client } = harness();
    world.signIn(tab);
    await world.clock.advance(lifetime - 61_000);

    await client.request(PATH, REQUIRED);

    expect(world.identity.refreshCalls).toBe(0);
  });

  it('does not even take the lock while the token is comfortably valid', async () => {
    const { world, tab, client } = harness();
    world.signIn(tab);
    await world.clock.advance(lifetime - 61_000);
    const ensureFresh = vi.spyOn(tab.coordinator, 'ensureFresh');

    await client.request(PATH, REQUIRED);

    expect(ensureFresh).not.toHaveBeenCalled();
  });

  it('refreshes with 59 seconds left and sends the new token', async () => {
    const { world, tab, client, calls } = harness();
    const first = world.signIn(tab);
    await world.clock.advance(lifetime - 59_000);

    await client.request(PATH, REQUIRED);

    expect(world.identity.refreshCalls).toBe(1);
    expect(calls[0]!.authorization).not.toBe(`Bearer ${first.accessToken}`);
    expect(calls[0]!.authorization).toBe(`Bearer ${tab.store.read()!.accessToken}`);
  });

  it('uses the same window as the coordinator', () => {
    expect(PROACTIVE_WINDOW_MS).toBe(60_000);
  });

  it('still sends with the current token if the proactive refresh fails while it is valid', async () => {
    const { world, tab, client, calls } = harness();
    const first = world.signIn(tab);
    await world.clock.advance(lifetime - 30_000);
    world.identity.nextRefresh = () => problem({ type: 'x/problems/upstream-unavailable' }, 503);

    await client.request(PATH, REQUIRED);

    expect(calls[0]!.authorization).toBe(`Bearer ${first.accessToken}`);
    expect(tab.store.read()?.accessToken).toBe(first.accessToken);
  });

  it('does not send an expired token when the refresh fails', async () => {
    const { world, tab, client, calls } = harness();
    const first = world.signIn(tab);
    await world.clock.advance(lifetime + 1_000);
    world.identity.nextRefresh = () => problem({ type: 'x/problems/upstream-unavailable' }, 503);

    await expect(client.request(PATH, REQUIRED)).rejects.toMatchObject({ code: 'network-error' });
    expect(calls).toEqual([]);
    expect(tab.store.read()?.accessToken).toBe(first.accessToken);
  });

  it('ends the session when the proactive refresh finds it revoked', async () => {
    const { world, tab, client, calls, onEnded } = harness();
    world.signIn(tab);
    await world.clock.advance(lifetime - 30_000);
    world.identity.nextRefresh = () => problem(problems.invalidRefreshToken, 401);

    await expect(client.request(PATH, REQUIRED)).rejects.toBeInstanceOf(SessionEndedError);
    expect(calls).toEqual([]);
    expect(onEnded).toHaveBeenCalledTimes(1);
  });
});

describe('ApiClient 401 handling', () => {
  it('refreshes and retries exactly once, with the new token', async () => {
    const { world, tab, client, calls } = harness();
    const first = world.signIn(tab);
    revoke(world, first.accessToken);

    await expect(client.request(PATH, REQUIRED)).resolves.toEqual({ ok: true });

    expect(world.identity.refreshCalls).toBe(1);
    expect(calls).toHaveLength(2);
    expect(calls[0]!.authorization).toBe(`Bearer ${first.accessToken}`);
    expect(calls[1]!.authorization).toBe(`Bearer ${tab.store.read()!.accessToken}`);
    expect(calls[1]!.authorization).not.toBe(calls[0]!.authorization);
  });

  it('re-sends the same method and body on the retry', async () => {
    const { world, tab, client, calls } = harness();
    const first = world.signIn(tab);
    revoke(world, first.accessToken);

    await client.request(PATH, { ...REQUIRED, method: 'PATCH', body: { displayName: 'A' } });

    expect(calls[1]!.init.method).toBe('PATCH');
    expect(calls[1]!.init.body).toBe('{"displayName":"A"}');
  });

  it('stops after the second 401: signs out and never loops', async () => {
    const { world, tab, client, calls, script, onEnded } = harness();
    world.signIn(tab);
    for (let i = 0; i < 5; i++) {
      script.push(() => problem(problems.identityUnauthorized, 401));
    }

    await expect(client.request(PATH, REQUIRED)).rejects.toBeInstanceOf(SessionEndedError);

    expect(calls).toHaveLength(2);
    expect(world.identity.refreshCalls).toBe(1);
    expect(tab.store.read()).toBeNull();
    expect(onEnded).toHaveBeenCalledTimes(1);
  });

  it('ends the session when the refresh token is rejected', async () => {
    const { world, tab, client, calls, script, onEnded } = harness();
    world.signIn(tab);
    script.push(() => problem(problems.gatewayUnauthorized, 401));
    world.identity.nextRefresh = () => problem(problems.invalidRefreshToken, 401);

    await expect(client.request(PATH, REQUIRED)).rejects.toBeInstanceOf(SessionEndedError);

    expect(calls).toHaveLength(1);
    expect(tab.store.read()).toBeNull();
    expect(onEnded).toHaveBeenCalledTimes(1);
  });

  it('keeps the session and does not retry when the refresh fails transiently', async () => {
    const { world, tab, client, calls, script, onEnded } = harness();
    const first = world.signIn(tab);
    script.push(() => problem(problems.gatewayUnauthorized, 401));
    world.identity.nextRefresh = () => problem({ type: 'x/problems/upstream-unavailable' }, 502);

    await expect(client.request(PATH, REQUIRED)).rejects.toMatchObject({ code: 'network-error' });

    expect(calls).toHaveLength(1);
    expect(tab.store.read()?.accessToken).toBe(first.accessToken);
    expect(onEnded).not.toHaveBeenCalled();
  });

  it('keeps the session and blocks refresh when the refresh is rate limited', async () => {
    const { world, tab, client, calls, script, onEnded } = harness();
    const first = world.signIn(tab);
    script.push(() => problem(problems.gatewayUnauthorized, 401));
    world.identity.nextRefresh = () => problem(problems.tooManyRequests, 429, { 'Retry-After': '60' });

    await expect(client.request(PATH, REQUIRED)).rejects.toMatchObject({ status: 429, retryAfter: 60 });

    expect(calls).toHaveLength(1);
    expect(tab.store.read()?.accessToken).toBe(first.accessToken);
    expect(onEnded).not.toHaveBeenCalled();

    script.push(() => problem(problems.gatewayUnauthorized, 401));
    await expect(client.request(PATH, REQUIRED)).rejects.toMatchObject({ status: 429 });
    expect(world.identity.refreshCalls).toBe(1);
  });

  it('does not refresh on auth: none (wrong password is not an expired token)', async () => {
    const { world, tab, client, script } = harness();
    world.signIn(tab);
    script.push(() => problem(problems.gatewayUnauthorized, 401));

    await expect(client.request('/api/identity/auth/login', { ...NONE, body: {} })).rejects.toMatchObject({ status: 401 });

    expect(world.identity.refreshCalls).toBe(0);
    expect(tab.store.read()).not.toBeNull();
  });

  it.each([
    ['invalid-credentials', problems.invalidCredentials],
    ['credential-not-accepted', problems.credentialNotAccepted],
  ])('does not refresh on a 401 %s', async (code, body) => {
    const { world, tab, client, script, calls } = harness();
    world.signIn(tab);
    script.push(() => problem(body, 401));

    await expect(client.request(PATH, REQUIRED)).rejects.toMatchObject({ code });

    expect(world.identity.refreshCalls).toBe(0);
    expect(calls).toHaveLength(1);
  });

  it('does not refresh a 401 when no token was sent', async () => {
    const { world, client, script } = harness();
    script.push(() => problem(problems.gatewayUnauthorized, 401));

    await expect(client.request('/api/x', OPTIONAL)).rejects.toMatchObject({ status: 401 });

    expect(world.identity.refreshCalls).toBe(0);
  });

  it('handles a public route rejecting a bad token the same way', async () => {
    const { world, tab, client, calls } = harness();
    const first = world.signIn(tab);
    revoke(world, first.accessToken);

    await expect(client.request('/api/environmental/regions', OPTIONAL)).resolves.toEqual({ ok: true });

    expect(world.identity.refreshCalls).toBe(1);
    expect(calls).toHaveLength(2);
  });

  it('five concurrent 401s in one tab cause one refresh', async () => {
    const { world, tab, client, calls } = harness();
    const first = world.signIn(tab);
    revoke(world, first.accessToken);

    await Promise.all(Array.from({ length: 5 }, () => client.request(PATH, REQUIRED)));

    expect(world.identity.refreshCalls).toBe(1);
    expect(calls).toHaveLength(10);
  });

  it('two tabs hitting 401 together cause one refresh and neither signs out', async () => {
    const { world, tab, client, clientFor, onEnded } = harness();
    const otherTab = world.openTab();
    const other = clientFor(otherTab);
    const first = world.signIn(tab);
    await flush();
    revoke(world, first.accessToken);

    await Promise.all([client.request(PATH, REQUIRED), other.request(PATH, REQUIRED)]);

    expect(world.identity.refreshCalls).toBe(1);
    expect(tab.store.read()).not.toBeNull();
    expect(onEnded).not.toHaveBeenCalled();
  });

  it('notifies once when several requests discover the same ended session', async () => {
    const { world, tab, client, script, onEnded } = harness();
    world.signIn(tab);
    world.identity.nextRefresh = () => problem(problems.invalidRefreshToken, 401);
    script.push(() => problem(problems.gatewayUnauthorized, 401));
    script.push(() => problem(problems.gatewayUnauthorized, 401));

    await Promise.allSettled([client.request(PATH, REQUIRED), client.request(PATH, REQUIRED)]);

    expect(onEnded).toHaveBeenCalledTimes(1);
  });

  it('notifies again for a later session', async () => {
    const { world, tab, client, script, onEnded } = harness();
    world.signIn(tab);
    script.push(() => problem(problems.gatewayUnauthorized, 401));
    world.identity.nextRefresh = () => problem(problems.invalidRefreshToken, 401);
    await client.request(PATH, REQUIRED).catch(() => undefined);

    world.signIn(tab);
    script.push(() => problem(problems.gatewayUnauthorized, 401));
    world.identity.nextRefresh = () => problem(problems.invalidRefreshToken, 401);
    await client.request(PATH, REQUIRED).catch(() => undefined);

    expect(onEnded).toHaveBeenCalledTimes(2);
  });
});

describe('ApiClient 403 handling', () => {
  it('refreshes once and retries, for a role that just changed', async () => {
    const { world, tab, client, script, calls } = harness();
    world.signIn(tab);
    script.push(() => problem(problems.forbidden, 403));

    await expect(client.request('/api/identity/admin/users', REQUIRED)).resolves.toEqual({ ok: true });

    expect(world.identity.refreshCalls).toBe(1);
    expect(calls).toHaveLength(2);
  });

  it('gives up after one refresh when still forbidden', async () => {
    const { world, tab, client, script, calls } = harness();
    world.signIn(tab);
    for (let i = 0; i < 5; i++) {
      script.push(() => problem(problems.forbidden, 403));
    }

    await expect(client.request('/api/identity/admin/users', REQUIRED)).rejects.toMatchObject({ code: 'forbidden' });

    expect(world.identity.refreshCalls).toBe(1);
    expect(calls).toHaveLength(2);
    expect(tab.store.read()).not.toBeNull();
  });

  it('shares its single retry with 401: a 401 then 403 stops', async () => {
    const { world, tab, client, script, calls } = harness();
    world.signIn(tab);
    script.push(() => problem(problems.gatewayUnauthorized, 401));
    script.push(() => problem(problems.forbidden, 403));

    await expect(client.request('/api/identity/admin/users', REQUIRED)).rejects.toMatchObject({ code: 'forbidden' });

    expect(world.identity.refreshCalls).toBe(1);
    expect(calls).toHaveLength(2);
  });

  it('reports the original 403 when the refresh fails transiently', async () => {
    const { world, tab, client, script, calls } = harness();
    world.signIn(tab);
    script.push(() => problem(problems.forbidden, 403));
    world.identity.nextRefresh = () => problem({ type: 'x/problems/upstream-unavailable' }, 503);

    await expect(client.request('/api/identity/admin/users', REQUIRED)).rejects.toMatchObject({ code: 'forbidden' });

    expect(calls).toHaveLength(1);
  });

  it('ends the session when the 403 refresh finds it revoked', async () => {
    const { world, tab, client, script, onEnded } = harness();
    world.signIn(tab);
    script.push(() => problem(problems.forbidden, 403));
    world.identity.nextRefresh = () => problem(problems.invalidRefreshToken, 401);

    await expect(client.request('/api/identity/admin/users', REQUIRED)).rejects.toBeInstanceOf(SessionEndedError);

    expect(onEnded).toHaveBeenCalledTimes(1);
  });

  it('does not refresh on account-disabled', async () => {
    const { world, tab, client, script } = harness();
    world.signIn(tab);
    script.push(() => problem({ type: 'https://envirowatch.local/problems/account-disabled' }, 403));

    await expect(client.request(PATH, REQUIRED)).rejects.toMatchObject({ code: 'account-disabled' });

    expect(world.identity.refreshCalls).toBe(0);
  });
});

describe('ApiClient 429 handling', () => {
  it('records the block so the next call does not touch the network', async () => {
    const { world, tab, client, calls, script } = harness();
    world.signIn(tab);
    script.push(() => problem(problems.tooManyRequests, 429, { 'Retry-After': '60' }));

    await expect(client.request(PATH, REQUIRED)).rejects.toMatchObject({ status: 429, retryAfter: 60 });
    await expect(client.request(PATH, REQUIRED)).rejects.toMatchObject({ code: 'too-many-requests', retryAfter: 60 });

    expect(calls).toHaveLength(1);
  });

  it('honours Retry-After exactly and resumes afterwards', async () => {
    const { world, tab, client, calls, script } = harness();
    world.signIn(tab);
    script.push(() => problem(problems.tooManyRequests, 429, { 'Retry-After': '30' }));
    await client.request(PATH, REQUIRED).catch(() => undefined);

    await world.clock.advance(29_000);
    await expect(client.request(PATH, REQUIRED)).rejects.toMatchObject({ status: 429, retryAfter: 1 });
    expect(calls).toHaveLength(1);

    await world.clock.advance(1_000);
    await expect(client.request(PATH, REQUIRED)).resolves.toEqual({ ok: true });
    expect(calls).toHaveLength(2);
  });

  it('blocks for 60 seconds when Retry-After is missing', async () => {
    const { world, tab, client, script } = harness();
    world.signIn(tab);
    script.push(() => problem(problems.tooManyRequests, 429));
    await client.request(PATH, REQUIRED).catch(() => undefined);

    await expect(client.request(PATH, REQUIRED)).rejects.toMatchObject({ retryAfter: 60 });
  });

  it('blocks only the scope that was limited', async () => {
    const { world, tab, client, calls, script } = harness();
    world.signIn(tab);
    script.push(() => problem(problems.tooManyRequests, 429, { 'Retry-After': '60' }));
    await client.request(PATH, REQUIRED).catch(() => undefined);

    await expect(client.request('/api/environmental/map', OPTIONAL)).resolves.toEqual({ ok: true });
    expect(calls).toHaveLength(2);
  });

  it('applies the block to other tabs too', async () => {
    const { world, tab, client, clientFor, calls, script } = harness();
    const other = clientFor(world.openTab());
    world.signIn(tab);
    script.push(() => problem(problems.tooManyRequests, 429, { 'Retry-After': '60' }));
    await client.request(PATH, REQUIRED).catch(() => undefined);

    await expect(other.request(PATH, REQUIRED)).rejects.toMatchObject({ status: 429 });
    expect(calls).toHaveLength(1);
  });

  it('does not block the scope for too-many-attempts, which is per email', async () => {
    const { client, calls, script } = harness();
    script.push(() => problem(problems.tooManyAttempts, 429, { 'Retry-After': '60' }));
    await expect(client.request('/api/identity/auth/login', { ...NONE, body: {} })).rejects.toMatchObject({ code: 'too-many-attempts', retryAfter: 60 });

    await expect(client.request('/api/identity/auth/login', { ...NONE, body: {} })).resolves.toEqual({ ok: true });
    expect(calls).toHaveLength(2);
  });

  it('records a 429 that arrives on the retry after a refresh', async () => {
    const { world, tab, client, script, calls } = harness();
    world.signIn(tab);
    script.push(() => problem(problems.gatewayUnauthorized, 401));
    script.push(() => problem(problems.tooManyRequests, 429, { 'Retry-After': '60' }));

    await expect(client.request(PATH, REQUIRED)).rejects.toMatchObject({ status: 429 });
    await expect(client.request(PATH, REQUIRED)).rejects.toMatchObject({ status: 429 });

    expect(calls).toHaveLength(2);
  });
});
