import { describe, expect, it } from 'vitest';
import { ApiError } from '../../src/api/problem';
import {
  PROACTIVE_WINDOW_MS,
  REFRESH_PATH,
  RefreshCoordinator,
  RefreshRateLimitedError,
  RefreshTransientError,
  SessionEndedError,
} from '../../src/auth/refresh';
import { LockTimeoutError, type LockProvider } from '../../src/auth/locks';
import { SESSION_KEY, SessionStore } from '../../src/auth/session';
import { problems, tokenResponse } from '../fixtures/handoff';
import { FakeClock, FakeIdentity, FakeStorage, flush } from '../fakes';
import { World, type LockKind } from '../fakes/world';

function problem(body: unknown, status: number, headers: Record<string, string> = {}): Response {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/problem+json', ...headers } });
}

describe.each<LockKind>(['web-locks', 'lease'])('RefreshCoordinator with %s', lockKind => {
  it('two tabs refreshing together send exactly one request and neither loses the session', async () => {
    const world = new World(lockKind);
    const a = world.openTab();
    const b = world.openTab();
    const signedIn = world.signIn(a);

    const [sa, sb] = await world.clock.settle(Promise.all([a.coordinator.ensureFresh(signedIn.accessToken), b.coordinator.ensureFresh(signedIn.accessToken)]));

    expect(world.identity.refreshCalls).toBe(1);
    expect(sa.accessToken).toBe(sb.accessToken);
    expect(sa.accessToken).not.toBe(signedIn.accessToken);
    expect(world.identity.isAccessValid(sa.accessToken)).toBe(true);
    expect(a.store.read()?.accessToken).toBe(sa.accessToken);
  });

  it('three tabs proactively refreshing together send exactly one request', async () => {
    const world = new World(lockKind);
    const tabs = [world.openTab(), world.openTab(), world.openTab()];
    world.signIn(tabs[0]!);
    await world.clock.advance(900_000 - 30_000);

    await world.clock.settle(Promise.all(tabs.map(t => t.coordinator.ensureFresh())));

    expect(world.identity.refreshCalls).toBe(1);
  });

  it('five concurrent calls in one tab send exactly one request', async () => {
    const world = new World(lockKind);
    const a = world.openTab();
    const signedIn = world.signIn(a);

    const results = await world.clock.settle(Promise.all(Array.from({ length: 5 }, () => a.coordinator.ensureFresh(signedIn.accessToken))));

    expect(world.identity.refreshCalls).toBe(1);
    expect(new Set(results.map(r => r.accessToken)).size).toBe(1);
  });

  // Khi thanh cong, khoa + doc lai da du. Chi khi THAT BAI single-flight moi co tac dung: khong co no, moi loi goi dang cho se tu thu lai.
  it('five concurrent calls in one tab do not hammer a failing server', async () => {
    const world = new World(lockKind);
    const a = world.openTab();
    const signedIn = world.signIn(a);
    world.identity.nextRefresh = () => new Response(JSON.stringify({ type: 'x/problems/upstream-unavailable' }), { status: 503 });

    const results = await world.clock.settle(Promise.allSettled(Array.from({ length: 5 }, () => a.coordinator.ensureFresh(signedIn.accessToken))));

    expect(world.identity.refreshCalls).toBe(1);
    expect(results.every(r => r.status === 'rejected' && r.reason instanceof RefreshTransientError)).toBe(true);
  });

  it('the losing tab does not call the server again after waiting for the lock', async () => {
    const world = new World(lockKind);
    const a = world.openTab();
    const b = world.openTab();
    const signedIn = world.signIn(a);
    world.identity.hold();

    const first = a.coordinator.ensureFresh(signedIn.accessToken);
    await world.clock.advance(200);
    const second = b.coordinator.ensureFresh(signedIn.accessToken);
    await world.clock.advance(1_000);
    world.identity.release();
    const [one, two] = await world.clock.settle(Promise.all([first, second]));

    expect(world.identity.refreshCalls).toBe(1);
    expect(two.refreshToken).toBe(one.refreshToken);
  });

  it('ends the session on invalid-refresh-token', async () => {
    const world = new World(lockKind);
    const a = world.openTab();
    const signedIn = world.signIn(a);
    world.identity.nextRefresh = () => problem(problems.invalidRefreshToken, 401);

    await expect(world.clock.settle(a.coordinator.ensureFresh(signedIn.accessToken))).rejects.toBeInstanceOf(SessionEndedError);

    expect(a.store.read()).toBeNull();
    expect(world.storage.data.has(SESSION_KEY)).toBe(false);
  });
});

describe('RefreshCoordinator', () => {
  it('sends the stored refresh token as JSON, without an Authorization header', async () => {
    const world = new World();
    const a = world.openTab();
    const signedIn = world.signIn(a);
    const calls: Array<{ path: string; init: RequestInit }> = [];
    const c = new RefreshCoordinator({
      store: a.store,
      locks: a.locks,
      clock: world.clock,
      transport: async (path, init) => {
        calls.push({ path, init });
        return new Response(JSON.stringify({ ...tokenResponse, user: signedIn.user }), { status: 200 });
      },
    });

    await c.ensureFresh(signedIn.accessToken);

    expect(calls).toHaveLength(1);
    expect(calls[0]!.path).toBe(REFRESH_PATH);
    expect(calls[0]!.init.method).toBe('POST');
    expect(JSON.parse(String(calls[0]!.init.body))).toEqual({ refreshToken: signedIn.refreshToken });
    expect(new Headers(calls[0]!.init.headers).has('Authorization')).toBe(false);
  });

  it('stores both new tokens so the next refresh is valid', async () => {
    const world = new World();
    const a = world.openTab();
    const first = world.signIn(a);

    const second = await a.coordinator.ensureFresh(first.accessToken);
    const third = await a.coordinator.ensureFresh(second.accessToken);

    expect(a.store.read()?.refreshToken).toBe(third.refreshToken);
    expect(second.refreshToken).not.toBe(first.refreshToken);
    expect(third.refreshToken).not.toBe(second.refreshToken);
    expect(world.identity.refreshCalls).toBe(2);
    expect(world.identity.isAccessValid(third.accessToken)).toBe(true);
  });

  it('does not call the server when another tab already replaced the failed token', async () => {
    const world = new World();
    const a = world.openTab();
    const b = world.openTab();
    const first = world.signIn(a);
    const newer = await a.coordinator.ensureFresh(first.accessToken);
    const callsBefore = world.identity.refreshCalls;

    const result = await b.coordinator.ensureFresh(first.accessToken);

    expect(world.identity.refreshCalls).toBe(callsBefore);
    expect(result.accessToken).toBe(newer.accessToken);
  });

  it('coalesces five concurrent calls in one tab into one request', async () => {
    const world = new World();
    const a = world.openTab();
    const signedIn = world.signIn(a);

    const results = await Promise.all(Array.from({ length: 5 }, () => a.coordinator.ensureFresh(signedIn.accessToken)));

    expect(world.identity.refreshCalls).toBe(1);
    expect(new Set(results.map(r => r.accessToken)).size).toBe(1);
  });

  it('can refresh again after a previous refresh finished', async () => {
    const world = new World();
    const a = world.openTab();
    const first = world.signIn(a);

    const second = await a.coordinator.ensureFresh(first.accessToken);
    await a.coordinator.ensureFresh(second.accessToken);

    expect(world.identity.refreshCalls).toBe(2);
  });

  it('skips a proactive refresh while more than the window remains', async () => {
    const world = new World();
    const a = world.openTab();
    const signedIn = world.signIn(a);
    await world.clock.advance(900_000 - PROACTIVE_WINDOW_MS - 1_000);

    const result = await a.coordinator.ensureFresh();

    expect(world.identity.refreshCalls).toBe(0);
    expect(result.accessToken).toBe(signedIn.accessToken);
  });

  it('performs a proactive refresh once inside the window', async () => {
    const world = new World();
    const a = world.openTab();
    world.signIn(a);
    await world.clock.advance(900_000 - PROACTIVE_WINDOW_MS + 1_000);

    await a.coordinator.ensureFresh();

    expect(world.identity.refreshCalls).toBe(1);
  });

  it('throws SessionEnded when there is no session, without calling the server', async () => {
    const world = new World();
    const a = world.openTab();

    await expect(a.coordinator.ensureFresh('whatever')).rejects.toBeInstanceOf(SessionEndedError);
    expect(world.identity.refreshCalls).toBe(0);
  });

  it('measures the new expiry from the local receive time even when the server clock is far away', async () => {
    const world = new World();
    const a = world.openTab();
    const signedIn = world.signIn(a);
    world.identity.serverNow = () => Date.UTC(2040, 0, 1);

    const result = await a.coordinator.ensureFresh(signedIn.accessToken);

    expect(result.accessExpiresAtLocal).toBe(world.clock.now() + 900_000);
  });

  it('a replayed old refresh token revokes the whole family, as the real server does', async () => {
    const world = new World();
    const a = world.openTab();
    const first = world.signIn(a);
    const second = await a.coordinator.ensureFresh(first.accessToken);

    a.store.write({ ...second, refreshToken: first.refreshToken, accessToken: 'stale' });

    await expect(a.coordinator.ensureFresh('stale')).rejects.toBeInstanceOf(SessionEndedError);
    expect(a.store.read()).toBeNull();
    expect(world.identity.isAccessValid(second.accessToken)).toBe(false);
  });

  it('when a refresh response is lost, the next attempt ends the session (documented limitation)', async () => {
    const world = new World();
    const a = world.openTab();
    const signedIn = world.signIn(a);
    world.identity.loseNextResponse = true;

    await expect(a.coordinator.ensureFresh(signedIn.accessToken)).rejects.toBeInstanceOf(RefreshTransientError);
    expect(a.store.read()?.refreshToken).toBe(signedIn.refreshToken);

    await expect(a.coordinator.ensureFresh(signedIn.accessToken)).rejects.toBeInstanceOf(SessionEndedError);
  });

  it('adopts the winning tab when the server said invalid but storage has moved on (lease race)', async () => {
    const world = new World();
    const a = world.openTab();
    const signedIn = world.signIn(a);
    const winner = { ...signedIn, accessToken: 'winner-at', refreshToken: 'ewr_winner' };
    world.identity.nextRefresh = () => {
      a.store.write(winner);
      return problem(problems.invalidRefreshToken, 401);
    };

    const result = await a.coordinator.ensureFresh(signedIn.accessToken);

    expect(result.accessToken).toBe('winner-at');
    expect(a.store.read()?.refreshToken).toBe('ewr_winner');
  });

  describe('keeps the session on anything but invalid-refresh-token', () => {
    async function failing(respond: () => Response | Promise<Response>) {
      const world = new World();
      const a = world.openTab();
      const signedIn = world.signIn(a);
      world.identity.nextRefresh = respond;
      return { world, a, signedIn };
    }

    it('429 raises a rate-limit error carrying Retry-After', async () => {
      const { a, signedIn } = await failing(() => problem(problems.tooManyRequests, 429, { 'Retry-After': '60' }));

      const error = await a.coordinator.ensureFresh(signedIn.accessToken).catch(e => e as unknown);

      expect(error).toBeInstanceOf(RefreshRateLimitedError);
      expect((error as RefreshRateLimitedError).apiError).toBeInstanceOf(ApiError);
      expect((error as RefreshRateLimitedError).apiError.retryAfter).toBe(60);
      expect(a.store.read()?.refreshToken).toBe(signedIn.refreshToken);
    });

    it.each([500, 502, 503, 504])('%i is transient', async status => {
      const { a, signedIn } = await failing(() => problem({ type: 'x/problems/upstream-unavailable' }, status));

      await expect(a.coordinator.ensureFresh(signedIn.accessToken)).rejects.toBeInstanceOf(RefreshTransientError);
      expect(a.store.read()?.refreshToken).toBe(signedIn.refreshToken);
    });

    it('a network failure is transient', async () => {
      const { a, signedIn } = await failing(() => Promise.reject(new TypeError('offline')));

      await expect(a.coordinator.ensureFresh(signedIn.accessToken)).rejects.toBeInstanceOf(RefreshTransientError);
      expect(a.store.read()?.refreshToken).toBe(signedIn.refreshToken);
    });

    it('a 401 with another code is transient', async () => {
      const { a, signedIn } = await failing(() => problem(problems.gatewayUnauthorized, 401));

      await expect(a.coordinator.ensureFresh(signedIn.accessToken)).rejects.toBeInstanceOf(RefreshTransientError);
      expect(a.store.read()?.refreshToken).toBe(signedIn.refreshToken);
    });

    it.each([
      ['not JSON', () => new Response('<html>', { status: 200 })],
      ['missing fields', () => new Response(JSON.stringify({ accessToken: 'x' }), { status: 200 })],
    ])('a 200 with %s is transient and does not overwrite the session', async (_name, respond) => {
      const { a, signedIn } = await failing(respond);

      await expect(a.coordinator.ensureFresh(signedIn.accessToken)).rejects.toBeInstanceOf(RefreshTransientError);
      expect(a.store.read()?.accessToken).toBe(signedIn.accessToken);
    });
  });

  it('a timeout waiting for the lock is transient, and never goes around the lock', async () => {
    const world = new World();
    const a = world.openTab();
    const signedIn = world.signIn(a);
    const stuck: LockProvider = {
      kind: 'web-locks',
      run: () => Promise.reject(new LockTimeoutError('ew-refresh')),
    };
    const c = new RefreshCoordinator({ store: a.store, locks: stuck, clock: world.clock, transport: world.identity.transport });

    await expect(c.ensureFresh(signedIn.accessToken)).rejects.toBeInstanceOf(RefreshTransientError);
    expect(world.identity.refreshCalls).toBe(0);
    expect(a.store.read()).not.toBeNull();
  });

  it('runs every refresh inside the shared lock', async () => {
    const world = new World();
    const a = world.openTab();
    const signedIn = world.signIn(a);
    let heldDuringCall = false;
    const c = new RefreshCoordinator({
      store: a.store,
      locks: a.locks,
      clock: world.clock,
      transport: (path, init) => {
        heldDuringCall = world.lockManager.isHeld('ew-refresh');
        return world.identity.transport(path, init);
      },
    });

    await c.ensureFresh(signedIn.accessToken);

    expect(heldDuringCall).toBe(true);
  });
});

describe('RefreshCoordinator.logout', () => {
  it('clears the session and revokes the refresh token on the server', async () => {
    const world = new World();
    const a = world.openTab();
    const signedIn = world.signIn(a);

    await a.coordinator.logout();

    expect(a.store.read()).toBeNull();
    expect(world.identity.logoutCalls).toEqual([signedIn.refreshToken]);
    expect(world.identity.isAccessValid(signedIn.accessToken)).toBe(false);
  });

  it('removes ew.session before the logout request leaves', async () => {
    const world = new World();
    const a = world.openTab();
    world.signIn(a);
    let storedDuringCall: boolean | undefined;
    const c = new RefreshCoordinator({
      store: a.store,
      locks: a.locks,
      clock: world.clock,
      transport: (path, init) => {
        storedDuringCall = world.storage.data.has(SESSION_KEY);
        return world.identity.transport(path, init);
      },
    });

    await c.logout();

    expect(storedDuringCall).toBe(false);
  });

  it('logs out while holding the shared lock', async () => {
    const world = new World();
    const a = world.openTab();
    world.signIn(a);
    let heldDuringCall = false;
    const c = new RefreshCoordinator({
      store: a.store,
      locks: a.locks,
      clock: world.clock,
      transport: (path, init) => {
        heldDuringCall = world.lockManager.isHeld('ew-refresh');
        return world.identity.transport(path, init);
      },
    });

    await c.logout();

    expect(heldDuringCall).toBe(true);
  });

  it('still signs out locally when the server cannot be reached', async () => {
    const world = new World();
    const a = world.openTab();
    world.signIn(a);
    world.identity.logoutThrows = true;

    await expect(a.coordinator.logout()).resolves.toBeUndefined();

    expect(a.store.read()).toBeNull();
  });

  it('does nothing without a session', async () => {
    const world = new World();
    const a = world.openTab();

    await a.coordinator.logout();

    expect(world.identity.logoutCalls).toEqual([]);
  });

  it('waits for a running refresh and revokes the token that refresh produced', async () => {
    const world = new World();
    const a = world.openTab();
    const b = world.openTab();
    const signedIn = world.signIn(a);
    world.identity.hold();

    const refreshing = a.coordinator.ensureFresh(signedIn.accessToken);
    await flush();
    const loggingOut = b.coordinator.logout();
    await flush();

    expect(world.identity.logoutCalls).toEqual([]);
    world.identity.release();
    const refreshed = await refreshing;
    await loggingOut;

    expect(world.identity.logoutCalls).toEqual([refreshed.refreshToken]);
    expect(a.store.read()).toBeNull();
    expect(world.identity.isAccessValid(refreshed.accessToken)).toBe(false);
  });

  it('notifies other tabs', async () => {
    const world = new World();
    const a = world.openTab();
    const b = world.openTab();
    world.signIn(a);
    await flush();
    const kinds: string[] = [];
    b.store.subscribe(change => kinds.push(change.kind));

    await a.coordinator.logout();
    await flush();

    expect(kinds).toEqual(['signed-out']);
  });

  it('still signs out when the lock cannot be obtained', async () => {
    const clock = new FakeClock();
    const storage = new FakeStorage().tab();
    const identity = new FakeIdentity();
    const store = new SessionStore({ storage });
    const stuck: LockProvider = { kind: 'web-locks', run: () => Promise.reject(new LockTimeoutError('ew-refresh')) };
    const c = new RefreshCoordinator({ store, locks: stuck, clock, transport: identity.transport });
    const tokens = identity.login();
    store.write({ v: 1, accessToken: tokens.accessToken, accessExpiresAtLocal: 0, refreshToken: tokens.refreshToken, refreshExpiresAt: '', user: tokens.user });

    await c.logout();

    expect(store.read()).toBeNull();
    expect(identity.logoutCalls).toEqual([tokens.refreshToken]);
  });
});
