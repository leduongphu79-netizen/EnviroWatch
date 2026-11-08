import { describe, expect, it, vi } from 'vitest';
import { SESSION_KEY, SessionStore, UserScope, isTokenResponse, sessionFromTokens, type Session, type SessionChange } from '../../src/auth/session';
import { tokenResponse } from '../fixtures/handoff';
import { FakeStorage, flush } from '../fakes';

const NOW = 1_000_000;

function openTab(storage: FakeStorage): SessionStore {
  const tab = storage.tab();
  return new SessionStore({ storage: tab, listenStorage: tab.listen });
}

function session(userId = 'user-1'): Session {
  return { ...sessionFromTokens(tokenResponse, NOW), user: { ...tokenResponse.user, id: userId } };
}

describe('sessionFromTokens', () => {
  it('computes expiry from the local receive time and expiresIn, not from the server timestamp', () => {
    const skewedServer = { ...tokenResponse, accessTokenExpiresAt: '2099-01-01T00:00:00Z' };

    expect(sessionFromTokens(skewedServer, NOW).accessExpiresAtLocal).toBe(NOW + 900_000);
  });

  it('keeps the refresh token and the user', () => {
    const s = sessionFromTokens(tokenResponse, NOW);

    expect(s.refreshToken).toBe(tokenResponse.refreshToken);
    expect(s.refreshExpiresAt).toBe(tokenResponse.refreshTokenExpiresAt);
    expect(s.user).toEqual(tokenResponse.user);
    expect(s.v).toBe(1);
  });
});

describe('isTokenResponse', () => {
  it('accepts a real response', () => {
    expect(isTokenResponse(tokenResponse)).toBe(true);
  });

  it.each([
    ['null', null],
    ['no access token', { ...tokenResponse, accessToken: '' }],
    ['no refresh token', { ...tokenResponse, refreshToken: undefined }],
    ['zero expiresIn', { ...tokenResponse, expiresIn: 0 }],
    ['non numeric expiresIn', { ...tokenResponse, expiresIn: '900' }],
    ['no user', { ...tokenResponse, user: null }],
    ['unknown role', { ...tokenResponse, user: { ...tokenResponse.user, role: 'root' } }],
  ])('rejects %s', (_name, value) => {
    expect(isTokenResponse(value)).toBe(false);
  });
});

describe('SessionStore read and write', () => {
  it('returns null when nothing is stored', () => {
    expect(openTab(new FakeStorage()).read()).toBeNull();
  });

  it('round-trips a session through storage under the one documented key', () => {
    const storage = new FakeStorage();
    const store = openTab(storage);

    store.write(session());

    expect(store.read()).toEqual(session());
    expect([...storage.data.keys()]).toEqual([SESSION_KEY]);
  });

  it('shares the session with another tab', () => {
    const storage = new FakeStorage();
    openTab(storage).write(session());

    expect(openTab(storage).read()).toEqual(session());
  });

  it('removes the key on clear', () => {
    const storage = new FakeStorage();
    const store = openTab(storage);
    store.write(session());

    store.clear();

    expect(store.read()).toBeNull();
    expect(storage.data.has(SESSION_KEY)).toBe(false);
  });

  it.each([
    ['invalid JSON', '{not json'],
    ['JSON null', 'null'],
    ['a number', '42'],
    ['an old schema version', JSON.stringify({ ...session(), v: 0 })],
    ['a missing refresh token', JSON.stringify({ ...session(), refreshToken: '' })],
    ['a non numeric expiry', JSON.stringify({ ...session(), accessExpiresAtLocal: 'soon' })],
    ['a missing user', JSON.stringify({ ...session(), user: null })],
    ['an unknown role', JSON.stringify({ ...session(), user: { ...session().user, role: 'root' } })],
  ])('discards %s and removes it from storage', (_name, raw) => {
    const storage = new FakeStorage();
    storage.data.set(SESSION_KEY, raw);

    const store = openTab(storage);

    expect(store.read()).toBeNull();
    expect(storage.data.has(SESSION_KEY)).toBe(false);
  });
});

describe('SessionStore without working storage', () => {
  it('runs from memory when there is no storage at all', () => {
    const store = new SessionStore({ storage: null });

    store.write(session());

    expect(store.read()).toEqual(session());
    expect(store.persistent).toBe(false);
  });

  it('falls back to memory when reading throws', () => {
    const storage = new FakeStorage();
    storage.throwOnAccess = true;
    const store = openTab(storage);

    store.write(session());

    expect(store.read()).toEqual(session());
    expect(store.persistent).toBe(false);
  });

  it('falls back to memory when writing throws, without losing the session', () => {
    const storage = new FakeStorage();
    const store = openTab(storage);
    storage.throwOnWrite = true;

    store.write(session());

    expect(store.read()).toEqual(session());
    expect(store.persistent).toBe(false);
  });

  it('clears the in-memory session too', () => {
    const store = new SessionStore({ storage: null });
    store.write(session());

    store.clear();

    expect(store.read()).toBeNull();
  });
});

describe('SessionStore change events', () => {
  function record(store: SessionStore): SessionChange[] {
    const seen: SessionChange[] = [];
    store.subscribe(change => seen.push(change));
    return seen;
  }

  it('reports sign-in, update and sign-out locally', () => {
    const store = openTab(new FakeStorage());
    const seen = record(store);

    store.write(session());
    store.write({ ...session(), accessToken: 'newer' });
    store.clear();

    expect(seen.map(c => [c.kind, c.origin])).toEqual([
      ['signed-in', 'local'],
      ['updated', 'local'],
      ['signed-out', 'local'],
    ]);
  });

  it('tells another tab about a sign-out through the storage event', async () => {
    const storage = new FakeStorage();
    const a = openTab(storage);
    a.write(session());
    const b = openTab(storage);
    const seen = record(b);

    a.clear();
    await flush();

    expect(seen.map(c => [c.kind, c.origin])).toEqual([['signed-out', 'remote']]);
    expect(seen[0]!.session).toBeNull();
  });

  it('tells another tab about refreshed tokens', async () => {
    const storage = new FakeStorage();
    const a = openTab(storage);
    a.write(session());
    const b = openTab(storage);
    const seen = record(b);

    a.write({ ...session(), accessToken: 'newer' });
    await flush();

    expect(seen.map(c => c.kind)).toEqual(['updated']);
    expect(seen[0]!.session?.accessToken).toBe('newer');
  });

  it('reports a different user signing in elsewhere as user-changed', async () => {
    const storage = new FakeStorage();
    const a = openTab(storage);
    a.write(session('user-1'));
    const b = openTab(storage);
    const seen = record(b);

    a.write(session('user-2'));
    await flush();

    expect(seen.map(c => c.kind)).toEqual(['user-changed']);
  });

  it('treats localStorage.clear() in another tab as sign-out', async () => {
    const storage = new FakeStorage();
    openTab(storage).write(session());
    const b = openTab(storage);
    const seen = record(b);

    storage.clearFromElsewhere();
    await flush();

    expect(seen.map(c => c.kind)).toEqual(['signed-out']);
  });

  it('ignores storage events for other keys', async () => {
    const storage = new FakeStorage();
    const a = storage.tab();
    const b = openTab(storage);
    const seen = record(b);

    a.setItem('ew.other', 'x');
    await flush();

    expect(seen).toEqual([]);
  });

  it('does not report sign-out when nobody was signed in', () => {
    const store = openTab(new FakeStorage());
    const seen = record(store);

    store.clear();

    expect(seen).toEqual([]);
  });

  it('stops notifying after unsubscribe', () => {
    const store = openTab(new FakeStorage());
    const listener = vi.fn();
    const stop = store.subscribe(listener);

    stop();
    store.write(session());

    expect(listener).not.toHaveBeenCalled();
  });
});

describe('UserScope', () => {
  it('resets per-user caches when another user signs in elsewhere', async () => {
    const storage = new FakeStorage();
    const a = openTab(storage);
    a.write(session('user-1'));
    const b = openTab(storage);
    const reset = vi.fn();
    new UserScope(b).register(reset);

    a.write(session('user-2'));
    await flush();

    expect(reset).toHaveBeenCalledTimes(1);
  });

  it('resets on sign-out', () => {
    const store = openTab(new FakeStorage());
    store.write(session());
    const reset = vi.fn();
    new UserScope(store).register(reset);

    store.clear();

    expect(reset).toHaveBeenCalledTimes(1);
  });

  it('keeps caches on a token refresh of the same user', () => {
    const store = openTab(new FakeStorage());
    store.write(session());
    const reset = vi.fn();
    new UserScope(store).register(reset);

    store.write({ ...session(), accessToken: 'newer' });

    expect(reset).not.toHaveBeenCalled();
  });
});
