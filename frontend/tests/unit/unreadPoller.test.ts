import { describe, expect, it, vi } from 'vitest';
import { ApiError } from '../../src/api/problem';
import type { UnreadCount } from '../../src/api/types';
import { SessionEndedError } from '../../src/auth/refresh';
import { LEADER_KEY, LeaseLeader, POLL_LOCK, WebLocksLeader, type LeaderLock } from '../../src/notifications/leader';
import { BACKOFF_MS, LAST_POLL_KEY, MAX_JITTER_MS, POLL_INTERVAL_MS, UNREAD_CHANNEL, UnreadPoller } from '../../src/notifications/unreadPoller';
import { UnreadTracker, badgeLabel, badgeText, type UnreadChange } from '../../src/notifications/unreadTracker';
import { RateLimitBlocks } from '../../src/ratelimit/blocks';
import { FakeBroadcastHub, FakeClock, FakeLockManager, FakeStorage, FakeVisibility, flush } from '../fakes';

const MINUTE = 60_000;
const count = (unread: number, capped = false): UnreadCount => ({ unread, capped });

class Harness {
  readonly clock = new FakeClock();
  readonly storage = new FakeStorage();
  readonly locks = new FakeLockManager();
  readonly hub = new FakeBroadcastHub();
  random = 0;
  private n = 0;

  constructor(readonly kind: 'web-locks' | 'lease' = 'web-locks') {}

  tab(fetchCount: (signal: AbortSignal) => Promise<UnreadCount> = async () => count(3), userId: string | null = 'u1') {
    const storage = this.storage.tab();
    const visibility = new FakeVisibility();
    const tracker = new UnreadTracker();
    const blocks = new RateLimitBlocks(storage, this.clock);
    const leader: LeaderLock = this.kind === 'web-locks' ? new WebLocksLeader(this.locks.manager) : new LeaseLeader({ storage, clock: this.clock, tabId: `t${++this.n}` });
    const fetch = vi.fn(fetchCount);
    let currentUser = userId;
    const poller = new UnreadPoller({
      fetchCount: fetch,
      tracker,
      clock: this.clock,
      visibility,
      leader,
      createChannel: name => this.hub.channel(name),
      storage,
      blocks,
      userId: () => currentUser,
      random: () => this.random,
    });
    return { poller, tracker, visibility, blocks, fetch, setUser: (id: string | null) => (currentUser = id) };
  }
}

describe('UnreadTracker', () => {
  function record(tracker: UnreadTracker): UnreadChange[] {
    const seen: UnreadChange[] = [];
    tracker.subscribe(change => seen.push(change));
    return seen;
  }

  it('does not count the first known value as an increase', () => {
    const tracker = new UnreadTracker();
    const seen = record(tracker);

    tracker.apply(count(5), 'poll');

    expect(seen[0]!.increased).toBe(false);
  });

  it('reports an increase only when the number grows', () => {
    const tracker = new UnreadTracker();
    tracker.apply(count(5), 'poll');
    const seen = record(tracker);

    tracker.apply(count(6), 'poll');
    tracker.apply(count(6), 'poll');
    tracker.apply(count(2), 'poll');

    expect(seen.map(c => c.increased)).toEqual([true, false, false]);
  });

  it('counts reaching the cap as an increase', () => {
    const tracker = new UnreadTracker();
    tracker.apply(count(1000), 'poll');
    const seen = record(tracker);

    tracker.apply(count(1000, true), 'poll');

    expect(seen[0]!.increased).toBe(true);
  });

  it('decreases locally without going below zero or counting as an increase', () => {
    const tracker = new UnreadTracker();
    tracker.apply(count(2), 'poll');
    const seen = record(tracker);

    tracker.decrease(5);

    expect(tracker.current).toEqual(count(0));
    expect(seen[0]).toMatchObject({ increased: false, source: 'local' });
  });

  it('leaves a capped count alone, since the real number is unknown', () => {
    const tracker = new UnreadTracker();
    tracker.apply(count(1000, true), 'poll');

    tracker.decrease(1);

    expect(tracker.current).toEqual(count(1000, true));
  });

  it('forgets everything on reset', () => {
    const tracker = new UnreadTracker();
    tracker.apply(count(9), 'poll');
    const seen = record(tracker);

    tracker.reset();

    expect(tracker.current).toEqual(count(0));
    expect(tracker.known).toBe(false);
    expect(seen[0]!.increased).toBe(false);
  });

  it('stops notifying after unsubscribe', () => {
    const tracker = new UnreadTracker();
    const listener = vi.fn();
    tracker.subscribe(listener)();

    tracker.apply(count(1), 'poll');

    expect(listener).not.toHaveBeenCalled();
  });
});

describe('badge text', () => {
  it('shows the number, or 1000+ when capped', () => {
    expect(badgeText(count(7))).toBe('7');
    expect(badgeText(count(1000))).toBe('1000');
    expect(badgeText(count(1000, true))).toBe('1000+');
  });

  it('labels with a proper plural and the cap', () => {
    expect(badgeLabel(count(1))).toBe('1 unread notification');
    expect(badgeLabel(count(3))).toBe('3 unread notifications');
    expect(badgeLabel(count(0))).toBe('0 unread notifications');
    expect(badgeLabel(count(1000, true))).toBe('More than 1000 unread notifications');
  });
});

describe('UnreadPoller rhythm', () => {
  it('uses a 60 second interval', () => {
    expect(POLL_INTERVAL_MS).toBe(MINUTE);
  });

  it('polls at once, then every minute, and records the time for all tabs', async () => {
    const h = new Harness();
    const a = h.tab();

    a.poller.start();
    await flush();
    expect(a.fetch).toHaveBeenCalledTimes(1);
    expect(h.storage.data.get(LAST_POLL_KEY)).toBe(String(h.clock.now()));
    expect(a.tracker.current).toEqual(count(3));

    await h.clock.advance(MINUTE - 1);
    expect(a.fetch).toHaveBeenCalledTimes(1);

    await h.clock.advance(1);
    expect(a.fetch).toHaveBeenCalledTimes(2);
    a.poller.stop();
  });

  it('waits only the remainder when a poll happened recently in another tab', async () => {
    const h = new Harness();
    h.storage.data.set(LAST_POLL_KEY, String(h.clock.now() - 40_000));
    const a = h.tab();

    a.poller.start();
    await flush();
    expect(a.fetch).not.toHaveBeenCalled();

    await h.clock.advance(19_999);
    expect(a.fetch).not.toHaveBeenCalled();

    await h.clock.advance(1);
    expect(a.fetch).toHaveBeenCalledTimes(1);
    a.poller.stop();
  });

  it('ignores a last-poll time in the future instead of never polling', async () => {
    const h = new Harness();
    h.storage.data.set(LAST_POLL_KEY, String(h.clock.now() + 10 * MINUTE));
    const a = h.tab();

    a.poller.start();
    await flush();

    expect(a.fetch).toHaveBeenCalledTimes(1);
    a.poller.stop();
  });

  it('ignores a corrupt last-poll time', async () => {
    const h = new Harness();
    h.storage.data.set(LAST_POLL_KEY, 'garbage');
    const a = h.tab();

    a.poller.start();
    await flush();

    expect(a.fetch).toHaveBeenCalledTimes(1);
    a.poller.stop();
  });

  it('does not start twice', async () => {
    const h = new Harness();
    const a = h.tab();

    a.poller.start();
    a.poller.start();
    await flush();

    expect(a.fetch).toHaveBeenCalledTimes(1);
    a.poller.stop();
  });

  it('keeps working without storage or BroadcastChannel', async () => {
    const clock = new FakeClock();
    const visibility = new FakeVisibility();
    const tracker = new UnreadTracker();
    const fetch = vi.fn(async () => count(1));
    const poller = new UnreadPoller({
      fetchCount: fetch,
      tracker,
      clock,
      visibility,
      leader: new WebLocksLeader(new FakeLockManager().manager),
      createChannel: () => null,
      storage: null,
      blocks: new RateLimitBlocks(null, clock),
      userId: () => 'u1',
    });

    poller.start();
    await flush();
    await clock.advance(MINUTE);

    expect(fetch).toHaveBeenCalledTimes(2);
    expect(tracker.current).toEqual(count(1));
    poller.stop();
  });
});

describe('UnreadPoller while hidden', () => {
  it('does nothing while it starts hidden', async () => {
    const h = new Harness();
    const a = h.tab();
    a.visibility.hidden = true;

    a.poller.start();
    await h.clock.advance(10 * MINUTE);

    expect(a.fetch).not.toHaveBeenCalled();
    expect(h.locks.isHeld(POLL_LOCK)).toBe(false);
    a.poller.stop();
  });

  it('stops polling and releases the lock when hidden', async () => {
    const h = new Harness();
    const a = h.tab();
    a.poller.start();
    await flush();
    expect(h.locks.isHeld(POLL_LOCK)).toBe(true);

    a.visibility.set(true);
    await flush();
    await h.clock.advance(10 * MINUTE);

    expect(a.fetch).toHaveBeenCalledTimes(1);
    expect(h.locks.isHeld(POLL_LOCK)).toBe(false);
    expect(h.clock.pendingTimers).toBe(0);
    a.poller.stop();
  });

  it('aborts a request in flight when hidden', async () => {
    const h = new Harness();
    let seen!: AbortSignal;
    const a = h.tab(signal => {
      seen = signal;
      return new Promise(() => undefined);
    });
    a.poller.start();
    await flush();

    a.visibility.set(true);

    expect(seen.aborted).toBe(true);
    a.poller.stop();
  });

  it('polls at once when shown again after more than a minute', async () => {
    const h = new Harness();
    const a = h.tab();
    a.poller.start();
    await flush();
    a.visibility.set(true);
    await h.clock.advance(2 * MINUTE);

    a.visibility.set(false);
    await flush();

    expect(a.fetch).toHaveBeenCalledTimes(2);
    a.poller.stop();
  });

  it('waits the remainder when shown again within the minute', async () => {
    const h = new Harness();
    const a = h.tab();
    a.poller.start();
    await flush();
    a.visibility.set(true);
    await h.clock.advance(20_000);

    a.visibility.set(false);
    await flush();
    expect(a.fetch).toHaveBeenCalledTimes(1);

    await h.clock.advance(40_000);
    expect(a.fetch).toHaveBeenCalledTimes(2);
    a.poller.stop();
  });
});

describe('UnreadPoller across tabs', () => {
  it('lets only one visible tab poll, and shares the number', async () => {
    const h = new Harness();
    const a = h.tab(async () => count(4));
    const b = h.tab(async () => count(99));

    a.poller.start();
    await flush();
    b.poller.start();
    await flush();
    await h.clock.advance(3 * MINUTE);

    expect(a.fetch).toHaveBeenCalledTimes(4);
    expect(b.fetch).not.toHaveBeenCalled();
    expect(b.tracker.current).toEqual(count(4));
    a.poller.stop();
    b.poller.stop();
  });

  it('keeps other tabs up to date on every later poll', async () => {
    const h = new Harness();
    let value = 4;
    const a = h.tab(async () => count(value));
    const b = h.tab();
    a.poller.start();
    await flush();
    b.poller.start();
    await flush();

    value = 7;
    await h.clock.advance(MINUTE);

    expect(b.tracker.current).toEqual(count(7));
    a.poller.stop();
    b.poller.stop();
  });

  it('hands over to a waiting visible tab when the leader is hidden, without an extra poll', async () => {
    const h = new Harness();
    const a = h.tab();
    const b = h.tab();
    a.poller.start();
    await flush();
    b.poller.start();
    await flush();
    await h.clock.advance(30_000);

    a.visibility.set(true);
    await flush();
    expect(b.fetch).not.toHaveBeenCalled();

    await h.clock.advance(30_000);
    expect(b.fetch).toHaveBeenCalledTimes(1);
    a.poller.stop();
    b.poller.stop();
  });

  it('hands over when the leader stops', async () => {
    const h = new Harness();
    const a = h.tab();
    const b = h.tab();
    a.poller.start();
    await flush();
    b.poller.start();
    await flush();

    a.poller.stop();
    await flush();
    await h.clock.advance(MINUTE);

    expect(b.fetch).toHaveBeenCalledTimes(1);
    b.poller.stop();
  });

  it('never has a hidden tab queueing for the lock', async () => {
    const h = new Harness();
    const a = h.tab();
    const b = h.tab();
    b.visibility.hidden = true;
    a.poller.start();
    await flush();
    b.poller.start();
    await flush();

    a.poller.stop();
    await flush();

    expect(h.locks.isHeld(POLL_LOCK)).toBe(false);
    b.poller.stop();
  });

  it('answers a new tab at once with the known number', async () => {
    const h = new Harness();
    const a = h.tab(async () => count(8));
    a.poller.start();
    await flush();
    const b = h.tab();

    b.poller.start();
    await flush();

    expect(b.tracker.current).toEqual(count(8));
    expect(b.fetch).not.toHaveBeenCalled();
    a.poller.stop();
    b.poller.stop();
  });

  it('ignores a count broadcast for a different user', async () => {
    const h = new Harness();
    const b = h.tab(async () => count(1), 'u2');
    b.visibility.hidden = true;
    b.poller.start();
    await flush();
    const foreign = h.hub.channel(UNREAD_CHANNEL);

    foreign.postMessage({ type: 'count', userId: 'u1', unread: 42, capped: false });
    await flush();

    expect(b.tracker.current).toEqual(count(0));
    b.poller.stop();
  });

  it('applies a broadcast for the same user', async () => {
    const h = new Harness();
    const b = h.tab();
    b.visibility.hidden = true;
    b.poller.start();
    await flush();
    const other = h.hub.channel(UNREAD_CHANNEL);

    other.postMessage({ type: 'count', userId: 'u1', unread: 42, capped: true });
    await flush();

    expect(b.tracker.current).toEqual(count(42, true));
    b.poller.stop();
  });

  it('tells other tabs about a local decrease', async () => {
    const h = new Harness();
    const a = h.tab(async () => count(5));
    const b = h.tab();
    a.poller.start();
    await flush();
    b.visibility.hidden = true;
    b.poller.start();
    await flush();

    a.poller.decreaseLocally(2);
    await flush();

    expect(a.tracker.current).toEqual(count(3));
    expect(b.tracker.current).toEqual(count(3));
    a.poller.stop();
    b.poller.stop();
  });

  it('stops listening after stop', async () => {
    const h = new Harness();
    const b = h.tab();
    b.visibility.hidden = true;
    b.poller.start();
    await flush();
    b.poller.stop();
    const other = h.hub.channel(UNREAD_CHANNEL);

    other.postMessage({ type: 'count', userId: 'u1', unread: 9, capped: false });
    await flush();

    expect(b.tracker.current).toEqual(count(0));
  });

  it('removes its visibility listener on stop', () => {
    const h = new Harness();
    const a = h.tab();
    a.poller.start();

    a.poller.stop();

    expect(a.visibility.listenerCount).toBe(0);
  });

  it('forgets the shared last-poll time on request', async () => {
    const h = new Harness();
    const a = h.tab();
    a.poller.start();
    await flush();

    a.poller.forgetLastPoll();

    expect(h.storage.data.has(LAST_POLL_KEY)).toBe(false);
    a.poller.stop();
  });
});

describe('UnreadPoller on 429', () => {
  const limited = (retryAfter?: number) => new ApiError({ status: 429, code: 'too-many-requests', retryAfter });

  function failingOnce(error: Error) {
    let first = true;
    return async (): Promise<UnreadCount> => {
      if (first) {
        first = false;
        throw error;
      }

      return count(1);
    };
  }

  it('honours Retry-After and writes the block for every tab', async () => {
    const h = new Harness();
    const a = h.tab(failingOnce(limited(150)));
    a.poller.start();
    await flush();

    expect(h.storage.data.has('ew.blockedUntil.account')).toBe(true);

    await h.clock.advance(149_999);
    expect(a.fetch).toHaveBeenCalledTimes(1);

    await h.clock.advance(1);
    expect(a.fetch).toHaveBeenCalledTimes(2);
    a.poller.stop();
  });

  it('treats a missing or garbage Retry-After as 60 seconds', async () => {
    const h = new Harness();
    const a = h.tab(failingOnce(limited(undefined)));
    a.poller.start();
    await flush();

    expect(a.blocks.remainingMs('account')).toBe(MINUTE);
    a.poller.stop();
  });

  it('adds jitter of up to 5 seconds after the block', async () => {
    const h = new Harness();
    h.random = 0.5;
    const a = h.tab(failingOnce(limited(120)));
    a.poller.start();
    await flush();

    await h.clock.advance(120_000 + MAX_JITTER_MS / 2 - 1);
    expect(a.fetch).toHaveBeenCalledTimes(1);

    await h.clock.advance(1);
    expect(a.fetch).toHaveBeenCalledTimes(2);
    a.poller.stop();
  });

  it('uses a 5 second jitter bound', () => {
    expect(MAX_JITTER_MS).toBe(5_000);
  });

  it('makes a tab that takes over wait for the block too', async () => {
    const h = new Harness();
    const a = h.tab(failingOnce(limited(300)));
    const b = h.tab();
    a.poller.start();
    await flush();
    b.poller.start();
    await flush();

    a.poller.stop();
    await flush();
    await h.clock.advance(299_999);
    expect(b.fetch).not.toHaveBeenCalled();

    await h.clock.advance(1);
    expect(b.fetch).toHaveBeenCalledTimes(1);
    b.poller.stop();
  });

  it('respects a block written by another part of the app before polling', async () => {
    const h = new Harness();
    const a = h.tab();
    a.blocks.block('account', 90);

    a.poller.start();
    await flush();
    await h.clock.advance(89_999);
    expect(a.fetch).not.toHaveBeenCalled();

    await h.clock.advance(1);
    expect(a.fetch).toHaveBeenCalledTimes(1);
    a.poller.stop();
  });

  it('does not stretch the wait on repeated 429s, as it would for failures', async () => {
    const h = new Harness();
    const times: number[] = [];
    const a = h.tab(async () => {
      times.push(h.clock.now());
      throw limited(60);
    });
    a.poller.start();
    await flush();

    await h.clock.advance(4 * MINUTE);

    expect(times.slice(1, 4).map((t, i) => t - times[i]!)).toEqual([MINUTE, MINUTE, MINUTE]);
    a.poller.stop();
  });

  it('does not treat a 429 as a backoff failure', async () => {
    const h = new Harness();
    const a = h.tab(failingOnce(limited(60)));
    a.poller.start();
    await flush();

    await h.clock.advance(MINUTE);
    expect(a.fetch).toHaveBeenCalledTimes(2);
    await h.clock.advance(MINUTE);
    expect(a.fetch).toHaveBeenCalledTimes(3);
    a.poller.stop();
  });
});

describe('UnreadPoller backoff', () => {
  it('uses 60, 120, then 300 seconds', () => {
    expect(BACKOFF_MS).toEqual([60_000, 120_000, 300_000]);
  });

  async function intervals(failures: number): Promise<number[]> {
    const h = new Harness();
    const times: number[] = [];
    let n = 0;
    const a = h.tab(async () => {
      times.push(h.clock.now());
      if (n++ < failures) {
        throw new ApiError({ status: 503, code: 'service-unavailable' });
      }

      return count(1);
    });
    a.poller.start();
    await flush();
    await h.clock.advance(20 * MINUTE);
    a.poller.stop();
    return times.slice(1, failures + 2).map((t, i) => t - times[i]!);
  }

  it('backs off 60, 120, 300, 300 on repeated 5xx', async () => {
    expect(await intervals(4)).toEqual([60_000, 120_000, 300_000, 300_000, 60_000]);
  });

  it('returns to the normal rhythm after a success', async () => {
    expect((await intervals(2)).at(-1)).toBe(60_000);
  });

  it('starts the backoff over after a success', async () => {
    const h = new Harness();
    const times: number[] = [];
    const outcomes = [false, false, true, false, true];
    const a = h.tab(async () => {
      times.push(h.clock.now());
      if (outcomes.shift() === false) {
        throw new ApiError({ status: 503, code: 'service-unavailable' });
      }

      return count(1);
    });
    a.poller.start();
    await flush();

    await h.clock.advance(10 * MINUTE);

    // Sau thanh cong, loi tiep theo la loi thu nhat: 60 s, khong phai 300 s.
    expect(times.slice(1, 5).map((t, i) => t - times[i]!)).toEqual([60_000, 120_000, 60_000, 60_000]);
    a.poller.stop();
  });

  it('backs off on a network failure too', async () => {
    const h = new Harness();
    const times: number[] = [];
    const a = h.tab(async () => {
      times.push(h.clock.now());
      throw new ApiError({ status: 0, code: 'network-error' });
    });
    a.poller.start();
    await flush();
    await h.clock.advance(4 * MINUTE);
    a.poller.stop();

    expect(times.slice(1, 3).map((t, i) => t - times[i]!)).toEqual([60_000, 120_000]);
  });

  it('keeps the last count on failure', async () => {
    const h = new Harness();
    let n = 0;
    const a = h.tab(async () => {
      if (n++ === 0) {
        return count(7);
      }

      throw new ApiError({ status: 0, code: 'network-error' });
    });
    a.poller.start();
    await flush();

    await h.clock.advance(MINUTE);

    expect(a.tracker.current).toEqual(count(7));
    a.poller.stop();
  });

  it('stops scheduling once the session has ended', async () => {
    const h = new Harness();
    const a = h.tab(() => Promise.reject(new SessionEndedError()));
    a.poller.start();
    await flush();

    await h.clock.advance(10 * MINUTE);

    expect(a.fetch).toHaveBeenCalledTimes(1);
    a.poller.stop();
  });

  it('does not count the failure of an aborted request', async () => {
    const h = new Harness();
    const a = h.tab(signal => new Promise((_resolve, reject) => signal.addEventListener('abort', () => reject(new ApiError({ status: 0, code: 'network-error' })))));
    a.poller.start();
    await flush();

    a.visibility.set(true);
    await flush();
    a.visibility.set(false);
    await flush();

    expect(a.fetch).toHaveBeenCalledTimes(1);
    a.poller.stop();
  });
});

describe('UnreadPoller with the lease fallback (no Web Locks)', () => {
  it('elects one leader among visible tabs', async () => {
    const h = new Harness('lease');
    const a = h.tab();
    const b = h.tab();

    a.poller.start();
    b.poller.start();
    await h.clock.advance(3 * MINUTE);

    expect(a.fetch.mock.calls.length + b.fetch.mock.calls.length).toBe(3);
    expect(Math.min(a.fetch.mock.calls.length, b.fetch.mock.calls.length)).toBe(0);
    a.poller.stop();
    b.poller.stop();
  });

  it('removes its record when hidden, and another tab takes over', async () => {
    const h = new Harness('lease');
    const a = h.tab();
    const b = h.tab();
    a.poller.start();
    await h.clock.advance(100);
    b.poller.start();
    await h.clock.advance(100);

    a.visibility.set(true);
    expect(h.storage.data.has(LEADER_KEY)).toBe(false);

    await h.clock.advance(MINUTE + 5_100);
    expect(b.fetch).toHaveBeenCalledTimes(1);
    a.poller.stop();
    b.poller.stop();
  });
});

describe('LeaseLeader', () => {
  function lease(storage: FakeStorage, clock: FakeClock, tabId: string) {
    return new LeaseLeader({ storage: storage.tab(), clock, tabId });
  }

  it('renews its record every 20 seconds', async () => {
    const clock = new FakeClock();
    const storage = new FakeStorage();
    const leader = lease(storage, clock, 'a');
    leader.acquire(() => undefined, () => undefined);
    await clock.advance(50);
    const first = JSON.parse(storage.data.get(LEADER_KEY)!).ts as number;

    await clock.advance(20_000);

    expect(JSON.parse(storage.data.get(LEADER_KEY)!).ts).toBe(first + 20_050);
    leader.release();
  });

  it('does not take over a record younger than 45 seconds', async () => {
    const clock = new FakeClock();
    const storage = new FakeStorage();
    storage.data.set(LEADER_KEY, JSON.stringify({ tabId: 'other', ts: clock.now() }));
    const onLeader = vi.fn();
    const leader = lease(storage, clock, 'a');

    leader.acquire(onLeader, () => undefined);
    await clock.advance(44_000);

    expect(onLeader).not.toHaveBeenCalled();
    leader.release();
  });

  it('takes over a record older than 45 seconds', async () => {
    const clock = new FakeClock();
    const storage = new FakeStorage();
    storage.data.set(LEADER_KEY, JSON.stringify({ tabId: 'other', ts: clock.now() }));
    const onLeader = vi.fn();
    const leader = lease(storage, clock, 'a');

    leader.acquire(onLeader, () => undefined);
    await clock.advance(51_000);

    expect(onLeader).toHaveBeenCalledTimes(1);
    leader.release();
  });

  it('treats a corrupt record as free', async () => {
    const clock = new FakeClock();
    const storage = new FakeStorage();
    storage.data.set(LEADER_KEY, 'garbage');
    const onLeader = vi.fn();
    const leader = lease(storage, clock, 'a');

    leader.acquire(onLeader, () => undefined);
    await clock.advance(50);

    expect(onLeader).toHaveBeenCalledTimes(1);
    leader.release();
  });

  it('backs off when another tab overwrites it during the settle window', async () => {
    const clock = new FakeClock();
    const storage = new FakeStorage();
    const onLeader = vi.fn();
    const leader = lease(storage, clock, 'a');

    leader.acquire(onLeader, () => undefined);
    storage.data.set(LEADER_KEY, JSON.stringify({ tabId: 'other', ts: clock.now() }));
    await clock.advance(50);

    expect(onLeader).not.toHaveBeenCalled();
    leader.release();
  });

  it('reports losing the role when another tab took the record', async () => {
    const clock = new FakeClock();
    const storage = new FakeStorage();
    const onLost = vi.fn();
    const leader = lease(storage, clock, 'a');
    leader.acquire(() => undefined, onLost);
    await clock.advance(50);

    storage.data.set(LEADER_KEY, JSON.stringify({ tabId: 'other', ts: clock.now() }));
    await clock.advance(20_000);

    expect(onLost).toHaveBeenCalledTimes(1);
    leader.release();
  });

  it('does not remove a record that belongs to another tab', async () => {
    const clock = new FakeClock();
    const storage = new FakeStorage();
    const leader = lease(storage, clock, 'a');
    const theirs = JSON.stringify({ tabId: 'other', ts: clock.now() });
    storage.data.set(LEADER_KEY, theirs);
    leader.acquire(() => undefined, () => undefined);

    leader.release();

    expect(storage.data.get(LEADER_KEY)).toBe(theirs);
  });
});

describe('WebLocksLeader', () => {
  it('holds the lock from acquire until release', async () => {
    const locks = new FakeLockManager();
    const leader = new WebLocksLeader(locks.manager);
    const onLeader = vi.fn();

    leader.acquire(onLeader, () => undefined);
    await flush();
    expect(onLeader).toHaveBeenCalledTimes(1);
    expect(locks.isHeld(POLL_LOCK)).toBe(true);

    leader.release();
    await flush();
    expect(locks.isHeld(POLL_LOCK)).toBe(false);
  });

  it('stops waiting when released before being granted', async () => {
    const locks = new FakeLockManager();
    const holder = new WebLocksLeader(locks.manager);
    const waiter = new WebLocksLeader(locks.manager);
    const onLeader = vi.fn();
    holder.acquire(() => undefined, () => undefined);
    await flush();
    waiter.acquire(onLeader, () => undefined);
    await flush();

    waiter.release();
    holder.release();
    await flush();

    expect(onLeader).not.toHaveBeenCalled();
    expect(locks.isHeld(POLL_LOCK)).toBe(false);
  });

  it('does not request twice', async () => {
    const locks = new FakeLockManager();
    const leader = new WebLocksLeader(locks.manager);
    const onLeader = vi.fn();

    leader.acquire(onLeader, () => undefined);
    leader.acquire(onLeader, () => undefined);
    await flush();

    expect(onLeader).toHaveBeenCalledTimes(1);
    leader.release();
  });

  it('can still cancel a waiting request after a second acquire', async () => {
    const locks = new FakeLockManager();
    const holder = new WebLocksLeader(locks.manager);
    const waiter = new WebLocksLeader(locks.manager);
    const onLeader = vi.fn();
    holder.acquire(() => undefined, () => undefined);
    await flush();
    waiter.acquire(onLeader, () => undefined);
    waiter.acquire(onLeader, () => undefined);
    await flush();

    waiter.release();
    holder.release();
    await flush();

    expect(onLeader).not.toHaveBeenCalled();
    expect(locks.isHeld(POLL_LOCK)).toBe(false);
  });

  it('can be acquired again after release', async () => {
    const locks = new FakeLockManager();
    const leader = new WebLocksLeader(locks.manager);
    const onLeader = vi.fn();
    leader.acquire(onLeader, () => undefined);
    await flush();
    leader.release();
    await flush();

    leader.acquire(onLeader, () => undefined);
    await flush();

    expect(onLeader).toHaveBeenCalledTimes(2);
    leader.release();
  });
});

describe('UnreadPoller baseline', () => {
  it('sets the count without counting it as an increase', () => {
    const h = new Harness();
    const { poller, tracker } = h.tab();
    const seen: UnreadChange[] = [];
    tracker.subscribe(change => seen.push(change));

    poller.applyBaseline(count(4));

    expect(tracker.current).toEqual(count(4));
    expect(tracker.known).toBe(true);
    expect(seen.map(c => [c.increased, c.source])).toEqual([[false, 'baseline']]);
  });

  it('makes the first poll compare against it', async () => {
    const h = new Harness();
    const { poller, tracker } = h.tab(async () => count(6));
    const seen: UnreadChange[] = [];
    poller.applyBaseline(count(4));
    tracker.subscribe(change => seen.push(change));

    poller.start();
    await flush();

    expect(seen.at(-1)!.increased).toBe(true);
    poller.stop();
  });

  it('broadcasts to the other tabs, once running', async () => {
    const h = new Harness();
    const { poller } = h.tab(async () => count(0));
    const other = h.hub.channel(UNREAD_CHANNEL);
    const seen: unknown[] = [];
    other.onmessage = event => seen.push(event.data);
    poller.start();
    await flush();
    seen.length = 0;

    poller.applyBaseline(count(4, false));
    await flush();

    expect(seen).toEqual([{ type: 'count', userId: 'u1', unread: 4, capped: false }]);
    poller.stop();
  });

  it('does not broadcast for nobody', async () => {
    const h = new Harness();
    const { poller } = h.tab(async () => count(0), null);
    const other = h.hub.channel(UNREAD_CHANNEL);
    const seen: unknown[] = [];
    other.onmessage = event => seen.push(event.data);
    poller.start();
    await flush();
    seen.length = 0;

    poller.applyBaseline(count(4));
    await flush();

    expect(seen).toEqual([]);
    poller.stop();
  });

  it('keeps a capped count', () => {
    const h = new Harness();
    const { poller, tracker } = h.tab();

    poller.applyBaseline(count(1000, true));

    expect(tracker.current).toEqual(count(1000, true));
  });
});
