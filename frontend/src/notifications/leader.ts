// Chon mot tab dai dien de tham do (frontend-design §5.1). Khac voi khoa ew-refresh: giu lau, chi nha khi tab an hoac dong.
import type { Clock } from '../auth/clock';
import type { LockManagerLike } from '../auth/locks';
import type { StorageLike } from '../auth/session';

export const POLL_LOCK = 'ew-poll-unread';
export const LEADER_KEY = 'ew.poll.leader';

export interface LeaderLock {
  readonly kind: 'web-locks' | 'lease';
  /** `onLeader` chay khi tab thanh dai dien. `onLost` chay neu mat vai tro ma chua goi `release` (chi co o lease). */
  acquire(onLeader: () => void, onLost: () => void): void;
  release(): void;
}

export class WebLocksLeader implements LeaderLock {
  readonly kind = 'web-locks';
  private waiting: AbortController | null = null;
  private letGo: (() => void) | null = null;

  constructor(private readonly manager: LockManagerLike) {}

  acquire(onLeader: () => void, _onLost?: () => void): void {
    if (this.waiting !== null) {
      return;
    }

    const abort = new AbortController();
    this.waiting = abort;
    this.manager
      .request(POLL_LOCK, { signal: abort.signal }, () => {
        onLeader();
        // Khoa duoc giu cho toi khi promise nay xong; tab dong thi trinh duyet tu nha.
        return new Promise<void>(resolve => {
          this.letGo = resolve;
        });
      })
      .catch(() => undefined);
  }

  release(): void {
    this.waiting?.abort();
    this.waiting = null;
    this.letGo?.();
    this.letGo = null;
  }
}

interface LeaderRecord {
  tabId: string;
  ts: number;
}

export interface LeaseLeaderOptions {
  storage: StorageLike;
  clock: Clock;
  tabId: string;
  renewMs?: number;
  staleMs?: number;
  checkMs?: number;
  settleMs?: number;
}

function parse(raw: string | null): LeaderRecord | null {
  if (raw === null) {
    return null;
  }

  try {
    const record = JSON.parse(raw) as Partial<LeaderRecord> | null;
    return record !== null && typeof record.tabId === 'string' && typeof record.ts === 'number' ? { tabId: record.tabId, ts: record.ts } : null;
  } catch {
    return null;
  }
}

/** Du phong khi khong co Web Locks. Dai dien ghi moi 20 s; ban ghi cu hon 45 s thi tab khac nhan vai tro. */
export class LeaseLeader implements LeaderLock {
  readonly kind = 'lease';
  private active = false;
  private cancel: (() => void) | null = null;
  private onLeader: () => void = () => undefined;
  private onLost: () => void = () => undefined;
  private readonly renewMs: number;
  private readonly staleMs: number;
  private readonly checkMs: number;
  private readonly settleMs: number;

  constructor(private readonly options: LeaseLeaderOptions) {
    this.renewMs = options.renewMs ?? 20_000;
    this.staleMs = options.staleMs ?? 45_000;
    this.checkMs = options.checkMs ?? 5_000;
    this.settleMs = options.settleMs ?? 50;
  }

  acquire(onLeader: () => void, onLost: () => void): void {
    if (this.active) {
      return;
    }

    this.active = true;
    this.onLeader = onLeader;
    this.onLost = onLost;
    this.tryClaim();
  }

  release(): void {
    this.active = false;
    this.cancel?.();
    this.cancel = null;
    if (this.read()?.tabId === this.options.tabId) {
      this.options.storage.removeItem(LEADER_KEY);
    }
  }

  private read(): LeaderRecord | null {
    return parse(this.options.storage.getItem(LEADER_KEY));
  }

  private write(): void {
    this.options.storage.setItem(LEADER_KEY, JSON.stringify({ tabId: this.options.tabId, ts: this.options.clock.now() } satisfies LeaderRecord));
  }

  private later(fn: () => void, ms: number): void {
    this.cancel = this.options.clock.setTimer(fn, ms);
  }

  private tryClaim(): void {
    const current = this.read();
    if (current !== null && current.tabId !== this.options.tabId && this.options.clock.now() - current.ts <= this.staleMs) {
      this.later(() => this.tryClaim(), this.checkMs);
      return;
    }

    this.write();
    // localStorage khong co compare-and-set: ghi, doi mot quang, doc lai xem con la minh khong.
    this.later(() => {
      if (this.read()?.tabId === this.options.tabId) {
        this.onLeader();
        this.later(() => this.renew(), this.renewMs);
      } else {
        this.later(() => this.tryClaim(), this.checkMs);
      }
    }, this.settleMs);
  }

  private renew(): void {
    if (this.read()?.tabId !== this.options.tabId) {
      this.onLost();
      this.later(() => this.tryClaim(), this.checkMs);
      return;
    }

    this.write();
    this.later(() => this.renew(), this.renewMs);
  }
}
