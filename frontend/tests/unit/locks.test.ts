import { describe, expect, it } from 'vitest';
import { systemClock } from '../../src/auth/clock';
import { LeaseLockProvider, LockTimeoutError, WebLocksProvider, chooseLockProvider, type LockProvider } from '../../src/auth/locks';
import { FakeBroadcastHub, FakeClock, FakeLockManager, FakeStorage, flush } from '../fakes';

type Harness = { clock: FakeClock; tabA: LockProvider; tabB: LockProvider };

function webLocks(): Harness {
  const clock = new FakeClock();
  const manager = new FakeLockManager();
  return { clock, tabA: new WebLocksProvider(manager.manager, clock), tabB: new WebLocksProvider(manager.manager, clock) };
}

function lease(): Harness {
  const clock = new FakeClock();
  const storage = new FakeStorage();
  return {
    clock,
    tabA: new LeaseLockProvider({ storage: storage.tab(), clock, tabId: 'a', random: () => 0 }),
    tabB: new LeaseLockProvider({ storage: storage.tab(), clock, tabId: 'b', random: () => 0.9 }),
  };
}

function deferred(): { promise: Promise<void>; resolve: () => void } {
  let resolve = () => {};
  const promise = new Promise<void>(r => {
    resolve = r;
  });
  return { promise, resolve };
}

describe.each([
  ['web-locks', webLocks],
  ['lease', lease],
])('%s provider', (_kind, build) => {
  it('runs the callback and returns its value', async () => {
    const { clock, tabA } = build();

    await expect(clock.settle(tabA.run('ew-refresh', async () => 7, { timeoutMs: 20_000 }))).resolves.toBe(7);
  });

  it('never runs two holders at once across tabs', async () => {
    const { clock, tabA, tabB } = build();
    let active = 0;
    let max = 0;
    const work = async () => {
      active++;
      max = Math.max(max, active);
      await clock.settle(Promise.resolve());
      await new Promise<void>(resolve => clock.setTimer(resolve, 200));
      active--;
    };

    await clock.settle(Promise.all([tabA.run('ew-refresh', work, { timeoutMs: 20_000 }), tabB.run('ew-refresh', work, { timeoutMs: 20_000 })]));

    expect(max).toBe(1);
  });

  it('releases the lock when the callback throws', async () => {
    const { clock, tabA, tabB } = build();

    await expect(clock.settle(tabA.run('ew-refresh', () => Promise.reject(new Error('boom')), { timeoutMs: 20_000 }))).rejects.toThrow('boom');

    await expect(clock.settle(tabB.run('ew-refresh', async () => 'ok', { timeoutMs: 20_000 }))).resolves.toBe('ok');
  });

  it('times out instead of running when the lock stays held', async () => {
    const { clock, tabA, tabB } = build();
    const hold = deferred();
    const holder = tabA.run('ew-refresh', () => hold.promise, { timeoutMs: 60_000 });
    await clock.advance(200);
    let ran = false;

    const waiter = tabB.run(
      'ew-refresh',
      async () => {
        ran = true;
      },
      { timeoutMs: 1_000 },
    );

    await expect(clock.settle(waiter)).rejects.toBeInstanceOf(LockTimeoutError);
    expect(ran).toBe(false);

    hold.resolve();
    await clock.settle(holder);
  });
});

describe('WebLocksProvider', () => {
  it('does not abort a callback that already holds the lock when the wait timeout passes', async () => {
    const clock = new FakeClock();
    const manager = new FakeLockManager();
    const provider = new WebLocksProvider(manager.manager, clock);
    const hold = deferred();

    const running = provider.run('ew-refresh', () => hold.promise.then(() => 'done'), { timeoutMs: 1_000 });
    await clock.advance(5_000);
    hold.resolve();

    await expect(running).resolves.toBe('done');
  });

  it('cancels its timer once finished', async () => {
    const clock = new FakeClock();
    const provider = new WebLocksProvider(new FakeLockManager().manager, clock);

    await provider.run('ew-refresh', async () => undefined, { timeoutMs: 1_000 });

    expect(clock.pendingTimers).toBe(0);
  });

  it('propagates an error thrown by the manager that is not a wait timeout', async () => {
    const clock = new FakeClock();
    const provider = new WebLocksProvider({ request: () => Promise.reject(new Error('security')) }, clock);

    await expect(provider.run('ew-refresh', async () => undefined, { timeoutMs: 1_000 })).rejects.toThrow('security');
  });
});

describe('LeaseLockProvider', () => {
  it('writes under the documented key and removes it afterwards', async () => {
    const clock = new FakeClock();
    const storage = new FakeStorage();
    const provider = new LeaseLockProvider({ storage: storage.tab(), clock, tabId: 'a' });
    let during: string | undefined;

    await clock.settle(
      provider.run(
        'ew-refresh',
        async () => {
          during = storage.data.get('ew.refresh.lease');
        },
        { timeoutMs: 20_000 },
      ),
    );

    expect(JSON.parse(during!)).toMatchObject({ tabId: 'a' });
    expect(storage.data.has('ew.refresh.lease')).toBe(false);
  });

  it('lets the later writer win when two tabs write in the same settle window', async () => {
    const clock = new FakeClock();
    const storage = new FakeStorage();
    const a = new LeaseLockProvider({ storage: storage.tab(), clock, tabId: 'a', random: () => 0 });
    // Hai tab la hai tien trinh: b doc TRUOC khi a ghi xong, nen ca hai deu thay lease trong va cung ghi.
    const bTab = storage.tab();
    let firstRead = true;
    const racingStorage = {
      ...bTab,
      getItem: (key: string) => {
        if (firstRead) {
          firstRead = false;
          return null;
        }

        return bTab.getItem(key);
      },
    };
    const b = new LeaseLockProvider({ storage: racingStorage, clock, tabId: 'b', random: () => 0 });
    const order: string[] = [];
    const work = (name: string) => async () => {
      order.push(`${name}-start`);
      await new Promise<void>(resolve => clock.setTimer(resolve, 1_000));
      order.push(`${name}-end`);
    };

    await clock.settle(Promise.all([a.run('ew-refresh', work('a'), { timeoutMs: 20_000 }), b.run('ew-refresh', work('b'), { timeoutMs: 20_000 })]));

    expect(order).toEqual(['b-start', 'b-end', 'a-start', 'a-end']);
  });

  it('takes over a lease whose holder died', async () => {
    const clock = new FakeClock();
    const storage = new FakeStorage();
    storage.data.set('ew.refresh.lease', JSON.stringify({ tabId: 'dead', expiresAt: clock.now() - 1 }));
    const provider = new LeaseLockProvider({ storage: storage.tab(), clock, tabId: 'a' });

    await expect(clock.settle(provider.run('ew-refresh', async () => 'ok', { timeoutMs: 20_000 }))).resolves.toBe('ok');
  });

  it('treats a corrupt lease as free', async () => {
    const clock = new FakeClock();
    const storage = new FakeStorage();
    storage.data.set('ew.refresh.lease', 'garbage');
    const provider = new LeaseLockProvider({ storage: storage.tab(), clock, tabId: 'a' });

    await expect(clock.settle(provider.run('ew-refresh', async () => 'ok', { timeoutMs: 20_000 }))).resolves.toBe('ok');
  });

  it('does not delete a lease that another tab took over', async () => {
    const clock = new FakeClock();
    const storage = new FakeStorage();
    const provider = new LeaseLockProvider({ storage: storage.tab(), clock, tabId: 'a', leaseMs: 1_000 });
    const other = JSON.stringify({ tabId: 'b', expiresAt: clock.now() + 60_000 });

    await clock.settle(
      provider.run(
        'ew-refresh',
        async () => {
          storage.data.set('ew.refresh.lease', other);
        },
        { timeoutMs: 20_000 },
      ),
    );

    expect(storage.data.get('ew.refresh.lease')).toBe(other);
  });
});

describe('chooseLockProvider', () => {
  const storage = new FakeStorage().tab();

  it('uses Web Locks when the browser has them', () => {
    expect(chooseLockProvider({ manager: new FakeLockManager().manager, storage, clock: systemClock, tabId: 'a' }).kind).toBe('web-locks');
  });

  it('falls back to the lease when they are missing', () => {
    expect(chooseLockProvider({ manager: undefined, storage, clock: systemClock, tabId: 'a' }).kind).toBe('lease');
  });
});

describe('FakeBroadcastChannel', () => {
  it('delivers to other channels of the same name only, as a copy', async () => {
    const hub = new FakeBroadcastHub();
    const a = hub.channel('ew-unread');
    const b = hub.channel('ew-unread');
    const other = hub.channel('elsewhere');
    const received: unknown[] = [];
    const self: unknown[] = [];
    b.onmessage = event => received.push(event.data);
    a.onmessage = event => self.push(event.data);
    other.onmessage = event => self.push(event.data);
    const message = { unread: 3 };

    a.postMessage(message);
    await flush();

    expect(received).toEqual([{ unread: 3 }]);
    expect(received[0]).not.toBe(message);
    expect(self).toEqual([]);
  });

  it('stops delivering after close', async () => {
    const hub = new FakeBroadcastHub();
    const a = hub.channel('x');
    const b = hub.channel('x');
    const received: unknown[] = [];
    b.onmessage = event => received.push(event.data);

    b.close();
    a.postMessage(1);
    await flush();

    expect(received).toEqual([]);
  });
});
