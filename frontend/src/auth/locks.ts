// Loai tru lan nhau giua cac tab cho viec lam moi token (frontend-design §4.2).
import { sleep, type Clock } from './clock';
import type { StorageLike } from './session';

export class LockTimeoutError extends Error {
  constructor(name: string) {
    super(`Timed out waiting for lock ${name}`);
    this.name = 'LockTimeoutError';
  }
}

export interface LockProvider {
  readonly kind: 'web-locks' | 'lease';
  /** Chay `fn` khi giu khoa. Het `timeoutMs` ma chua co khoa thi nem `LockTimeoutError`, KHONG chay `fn`. */
  run<T>(name: string, fn: () => Promise<T>, options: { timeoutMs: number }): Promise<T>;
}

export type LockManagerLike = {
  request<T>(name: string, options: { signal: AbortSignal }, callback: () => Promise<T>): Promise<T>;
};

export class WebLocksProvider implements LockProvider {
  readonly kind = 'web-locks';

  constructor(
    private readonly manager: LockManagerLike,
    private readonly clock: Clock,
  ) {}

  async run<T>(name: string, fn: () => Promise<T>, options: { timeoutMs: number }): Promise<T> {
    const abort = new AbortController();
    let acquired = false;
    const cancelTimer = this.clock.setTimer(() => abort.abort(), options.timeoutMs);

    try {
      return await this.manager.request(name, { signal: abort.signal }, () => {
        acquired = true;
        cancelTimer();
        return fn();
      });
    } catch (error) {
      if (!acquired && abort.signal.aborted) {
        throw new LockTimeoutError(name);
      }

      throw error;
    } finally {
      cancelTimer();
    }
  }
}

interface Lease {
  tabId: string;
  expiresAt: number;
}

export interface LeaseOptions {
  storage: StorageLike;
  clock: Clock;
  tabId: string;
  random?: () => number;
  /** Phai dai hon thoi gian toi da cua viec trong khoa (15 s cho lam moi). */
  leaseMs?: number;
  /** Du de thay mot tab khac vua ghi de len ban ghi cua minh. */
  settleMs?: number;
}

function leaseKey(name: string): string {
  return `${name.replace('ew-', 'ew.')}.lease`;
}

function parseLease(raw: string | null): Lease | null {
  if (raw === null) {
    return null;
  }

  try {
    const lease = JSON.parse(raw) as Partial<Lease> | null;
    return lease !== null && typeof lease.tabId === 'string' && typeof lease.expiresAt === 'number'
      ? { tabId: lease.tabId, expiresAt: lease.expiresAt }
      : null;
  } catch {
    return null;
  }
}

/**
 * Du phong khi khong co Web Locks: trinh duyet cu, hoac truy cap HTTP bang IP LAN (Web Locks chi co trong secure context).
 * localStorage khong co compare-and-set nen phuong an nay GIAM chu khong loai bo duoc dua: ghi, doi mot quang, doc lai.
 */
export class LeaseLockProvider implements LockProvider {
  readonly kind = 'lease';
  private readonly random: () => number;
  private readonly leaseMs: number;
  private readonly settleMs: number;

  constructor(private readonly options: LeaseOptions) {
    this.random = options.random ?? Math.random;
    this.leaseMs = options.leaseMs ?? 20_000;
    this.settleMs = options.settleMs ?? 50;
  }

  async run<T>(name: string, fn: () => Promise<T>, options: { timeoutMs: number }): Promise<T> {
    const key = leaseKey(name);
    await this.acquire(name, key, options.timeoutMs);
    try {
      return await fn();
    } finally {
      this.release(key);
    }
  }

  private async acquire(name: string, key: string, timeoutMs: number): Promise<void> {
    const { storage, clock, tabId } = this.options;
    const deadline = clock.now() + timeoutMs;

    for (;;) {
      const current = parseLease(storage.getItem(key));
      if (current === null || current.expiresAt <= clock.now()) {
        storage.setItem(key, JSON.stringify({ tabId, expiresAt: clock.now() + this.leaseMs } satisfies Lease));
        await sleep(clock, this.settleMs);
        if (parseLease(storage.getItem(key))?.tabId === tabId) {
          return;
        }
      }

      if (clock.now() >= deadline) {
        throw new LockTimeoutError(name);
      }

      await sleep(clock, 100 + Math.floor(this.random() * 400));
    }
  }

  private release(key: string): void {
    const { storage, tabId } = this.options;
    if (parseLease(storage.getItem(key))?.tabId === tabId) {
      storage.removeItem(key);
    }
  }
}

export interface ChooseLockDeps {
  manager: LockManagerLike | undefined;
  storage: StorageLike;
  clock: Clock;
  tabId: string;
}

export function chooseLockProvider(deps: ChooseLockDeps): LockProvider {
  return deps.manager !== undefined
    ? new WebLocksProvider(deps.manager, deps.clock)
    : new LeaseLockProvider({ storage: deps.storage, clock: deps.clock, tabId: deps.tabId });
}
