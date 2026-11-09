// Bo gia dung chung cho test nhieu tab. "Mot tab" la mot bo doi tuong dung chung cac the gioi gia nay.
import { problems } from '../fixtures/handoff';
import type { TokenResponse } from '../../src/api/types';
import type { Clock } from '../../src/auth/clock';
import type { LockManagerLike } from '../../src/auth/locks';
import type { StorageChange, StorageLike } from '../../src/auth/session';
import type { Transport } from '../../src/auth/refresh';

/** Cho moi microtask va chuoi promise dang cho chay xong. */
export function flush(): Promise<void> {
  // setImmediate: setTimeout(0) tren Windows ton toi 15 ms moi lan, test nhieu buoc se rat cham.
  const { setImmediate } = globalThis as unknown as { setImmediate: (fn: () => void) => void };
  return new Promise(resolve => {
    setImmediate(resolve);
  });
}

/** Trang thai an / hien cua mot tab. `set` phat su kien, gan `hidden` truc tiep thi khong. */
export class FakeVisibility {
  hidden = false;
  private readonly listeners = new Set<() => void>();

  isHidden(): boolean {
    return this.hidden;
  }

  subscribe(listener: () => void): () => void {
    this.listeners.add(listener);
    return () => {
      this.listeners.delete(listener);
    };
  }

  get listenerCount(): number {
    return this.listeners.size;
  }

  set(hidden: boolean): void {
    this.hidden = hidden;
    for (const listener of [...this.listeners]) {
      listener();
    }
  }
}

export class FakeClock implements Clock {
  private time: number;
  private nextId = 1;
  private readonly timers = new Map<number, { at: number; fn: () => void }>();

  constructor(start = Date.UTC(2026, 10, 9, 0, 0, 0)) {
    this.time = start;
  }

  now(): number {
    return this.time;
  }

  setTimer(fn: () => void, ms: number): () => void {
    const id = this.nextId++;
    this.timers.set(id, { at: this.time + ms, fn });
    return () => {
      this.timers.delete(id);
    };
  }

  get pendingTimers(): number {
    return this.timers.size;
  }

  async advance(ms: number): Promise<void> {
    const target = this.time + ms;
    await flush();
    for (;;) {
      const due = [...this.timers.entries()].filter(([, t]) => t.at <= target).sort((a, b) => a[1].at - b[1].at || a[0] - b[0])[0];
      if (due === undefined) {
        break;
      }

      this.timers.delete(due[0]);
      this.time = due[1].at;
      due[1].fn();
      await flush();
    }

    this.time = target;
    await flush();
  }

  /** Tien dong ho tung buoc cho toi khi promise xong (cho cac luong co cho nhu lease). */
  async settle<T>(promise: Promise<T>, stepMs = 50, maxSteps = 2000): Promise<T> {
    let done = false;
    const tracked = promise.finally(() => {
      done = true;
    });
    tracked.catch(() => undefined);
    for (let i = 0; i < maxSteps && !done; i++) {
      await this.advance(stepMs);
    }

    if (!done) {
      throw new Error('FakeClock.settle: promise did not settle');
    }

    return tracked;
  }
}

/** Mot localStorage dung chung; moi tab lay mot `tab()`. Su kien `storage` chi den cac tab KHAC va den muon, nhu trinh duyet. */
export class FakeStorage {
  readonly data = new Map<string, string>();
  throwOnAccess = false;
  throwOnWrite = false;
  private readonly tabs = new Set<Set<(change: StorageChange) => void>>();

  tab(): StorageLike & { listen: (fn: (change: StorageChange) => void) => () => void } {
    const listeners = new Set<(change: StorageChange) => void>();
    this.tabs.add(listeners);
    return {
      getItem: key => {
        this.guard();
        return this.data.get(key) ?? null;
      },
      setItem: (key, value) => {
        this.guard();
        if (this.throwOnWrite) {
          throw new DOMException('Quota exceeded', 'QuotaExceededError');
        }

        this.data.set(key, value);
        this.dispatch(listeners, { key, newValue: value });
      },
      removeItem: key => {
        this.guard();
        this.data.delete(key);
        this.dispatch(listeners, { key, newValue: null });
      },
      listen: fn => {
        listeners.add(fn);
        return () => {
          listeners.delete(fn);
        };
      },
    };
  }

  /** Mo phong `localStorage.clear()` tu mot tab khac. */
  clearFromElsewhere(): void {
    this.data.clear();
    this.dispatch(null, { key: null, newValue: null });
  }

  private guard(): void {
    if (this.throwOnAccess) {
      throw new DOMException('Denied', 'SecurityError');
    }
  }

  private dispatch(from: Set<(change: StorageChange) => void> | null, change: StorageChange): void {
    for (const tab of this.tabs) {
      if (tab === from) {
        continue;
      }

      for (const fn of [...tab]) {
        queueMicrotask(() => fn(change));
      }
    }
  }
}

/** Hang doi FIFO theo ten, huy duoc khi dang cho, nhu Web Locks API. */
export class FakeLockManager {
  private readonly queues = new Map<string, Array<() => void>>();
  private readonly held = new Set<string>();
  maxConcurrent = 0;
  private active = 0;

  isHeld(name: string): boolean {
    return this.held.has(name);
  }

  readonly manager: LockManagerLike = {
    request: <T>(name: string, options: { signal: AbortSignal }, callback: () => Promise<T>): Promise<T> =>
      new Promise<T>((resolve, reject) => {
        const start = () => {
          this.held.add(name);
          this.active++;
          this.maxConcurrent = Math.max(this.maxConcurrent, this.active);
          void (async () => {
            try {
              resolve(await callback());
            } catch (error) {
              reject(error as Error);
            } finally {
              this.active--;
              this.held.delete(name);
              this.queues.get(name)?.shift()?.();
            }
          })();
        };

        if (!this.held.has(name)) {
          start();
          return;
        }

        const queue = this.queues.get(name) ?? [];
        this.queues.set(name, queue);
        const entry = () => {
          options.signal.removeEventListener('abort', onAbort);
          start();
        };
        const onAbort = () => {
          queue.splice(queue.indexOf(entry), 1);
          reject(new DOMException('Aborted', 'AbortError'));
        };
        options.signal.addEventListener('abort', onAbort, { once: true });
        queue.push(entry);
      }),
  };
}

export class FakeBroadcastHub {
  private readonly channels = new Set<FakeBroadcastChannel>();

  channel(name: string): FakeBroadcastChannel {
    const channel = new FakeBroadcastChannel(name, this);
    this.channels.add(channel);
    return channel;
  }

  post(from: FakeBroadcastChannel, data: unknown): void {
    for (const channel of this.channels) {
      if (channel !== from && channel.name === from.name) {
        queueMicrotask(() => channel.onmessage?.({ data }));
      }
    }
  }

  remove(channel: FakeBroadcastChannel): void {
    this.channels.delete(channel);
  }
}

export class FakeBroadcastChannel {
  onmessage: ((event: { data: unknown }) => void) | null = null;

  constructor(
    readonly name: string,
    private readonly hub: FakeBroadcastHub,
  ) {}

  postMessage(data: unknown): void {
    this.hub.post(this, structuredClone(data));
  }

  close(): void {
    this.hub.remove(this);
  }
}

interface RefreshRecord {
  familyId: number;
  state: 'active' | 'rotated' | 'revoked';
}

function jsonResponse(body: unknown, status: number, headers: Record<string, string> = {}): Response {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json', ...headers } });
}

/**
 * Mo phong dung Identity o phan xoay vong: token da `rotated` bi trinh lai thi thu hoi CA HO va vo hieu moi access token cua ho do.
 * Hanh vi that da kiem o handoff §2.3; Buoc 3b se doi chieu lai bo gia nay voi service that.
 */
export class FakeIdentity {
  private readonly refreshTokens = new Map<string, RefreshRecord>();
  private readonly accessTokens = new Map<string, number>();
  private readonly deadFamilies = new Set<number>();
  private counter = 0;
  private family = 0;
  private held: Array<() => void> = [];
  private holding = false;
  refreshCalls = 0;
  logoutCalls: string[] = [];
  /** Gia tri `accessTokenExpiresAt` theo dong ho server, co the lech voi dong ho may. */
  serverNow = () => Date.UTC(2030, 0, 1);
  nextRefresh: (() => Response | Promise<Response>) | null = null;
  logoutThrows = false;
  /** Server xoay token nhung phan hoi khong toi client. */
  loseNextResponse = false;

  login(): TokenResponse {
    this.family++;
    return this.issue(this.family);
  }

  isAccessValid(token: string): boolean {
    const family = this.accessTokens.get(token);
    return family !== undefined && !this.deadFamilies.has(family);
  }

  hold(): void {
    this.holding = true;
  }

  release(): void {
    this.holding = false;
    for (const go of this.held.splice(0)) {
      go();
    }
  }

  readonly transport: Transport = async (path, init) => {
    if (path.endsWith('/auth/logout')) {
      const token = (JSON.parse(String(init.body)) as { refreshToken: string }).refreshToken;
      this.logoutCalls.push(token);
      if (this.logoutThrows) {
        throw new TypeError('network down');
      }

      const record = this.refreshTokens.get(token);
      if (record !== undefined) {
        this.killFamily(record.familyId);
      }

      return new Response(null, { status: 204 });
    }

    this.refreshCalls++;
    if (this.holding) {
      await new Promise<void>(resolve => this.held.push(resolve));
    }

    if (this.nextRefresh !== null) {
      const next = this.nextRefresh;
      this.nextRefresh = null;
      return next();
    }

    const token = (JSON.parse(String(init.body)) as { refreshToken: string }).refreshToken;
    const record = this.refreshTokens.get(token);
    if (record === undefined || record.state !== 'active') {
      if (record?.state === 'rotated') {
        this.killFamily(record.familyId);
      }

      return jsonResponse(problems.invalidRefreshToken, 401);
    }

    record.state = 'rotated';
    const issued = this.issue(record.familyId);
    if (this.loseNextResponse) {
      this.loseNextResponse = false;
      throw new TypeError('response lost');
    }

    return jsonResponse(issued, 200);
  };

  private killFamily(familyId: number): void {
    this.deadFamilies.add(familyId);
    for (const record of this.refreshTokens.values()) {
      if (record.familyId === familyId) {
        record.state = 'revoked';
      }
    }
  }

  private issue(familyId: number): TokenResponse {
    const n = ++this.counter;
    const accessToken = `at-${n}`;
    const refreshToken = `ewr_rt-${n}`;
    this.accessTokens.set(accessToken, familyId);
    this.refreshTokens.set(refreshToken, { familyId, state: 'active' });
    return {
      accessToken,
      tokenType: 'Bearer',
      expiresIn: 900,
      accessTokenExpiresAt: new Date(this.serverNow() + 900_000).toISOString(),
      refreshToken,
      refreshTokenExpiresAt: new Date(this.serverNow() + 7 * 86_400_000).toISOString(),
      user: { id: `user-${familyId}`, email: `u${familyId}@test.invalid`, displayName: `U${familyId}`, role: 'user', createdAt: '2026-11-08T00:00:00Z' },
    };
  }
}
