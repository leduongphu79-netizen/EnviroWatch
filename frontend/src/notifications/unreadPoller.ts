// Tham do so chua doc (frontend-design §5). Chi tab dai dien goi mang; cac tab khac nhan qua BroadcastChannel.
import { ApiError } from '../api/problem';
import type { UnreadCount } from '../api/types';
import type { Clock } from '../auth/clock';
import { SessionEndedError } from '../auth/refresh';
import type { StorageLike } from '../auth/session';
import type { VisibilitySource } from '../data/visiblePoller';
import type { RateLimitBlocks } from '../ratelimit/blocks';
import type { LeaderLock } from './leader';
import type { UnreadTracker } from './unreadTracker';

export const UNREAD_CHANNEL = 'ew-unread';
export const LAST_POLL_KEY = 'ew.unread.lastPollAt';
export const POLL_INTERVAL_MS = 60_000;
/** Lan loi 1, 2, 3 tro di. */
export const BACKOFF_MS = [60_000, 120_000, 300_000] as const;
export const MAX_JITTER_MS = 5_000;

export interface ChannelLike {
  onmessage: ((event: { data: unknown }) => void) | null;
  postMessage(data: unknown): void;
  close(): void;
}

type Message = { type: 'hello' } | { type: 'count'; userId: string; unread: number; capped: boolean };

export interface UnreadPollerDeps {
  fetchCount: (signal: AbortSignal) => Promise<UnreadCount>;
  tracker: UnreadTracker;
  clock: Clock;
  visibility: VisibilitySource;
  leader: LeaderLock;
  createChannel: (name: string) => ChannelLike | null;
  storage: StorageLike | null;
  blocks: RateLimitBlocks;
  userId: () => string | null;
  random?: () => number;
}

export class UnreadPoller {
  private running = false;
  private claimed = false;
  private isLeader = false;
  private channel: ChannelLike | null = null;
  private stopVisibility: (() => void) | null = null;
  private cancelTimer: (() => void) | null = null;
  private inFlight: AbortController | null = null;
  private failures = 0;
  private backoffUntil = 0;
  /** Khong co localStorage thi moc nay la thu duy nhat giu nhip; thieu no, poller se goi lien tuc khong nghi. */
  private lastPollHere = Number.NEGATIVE_INFINITY;

  constructor(private readonly deps: UnreadPollerDeps) {}

  start(): void {
    if (this.running) {
      return;
    }

    this.running = true;
    this.failures = 0;
    this.backoffUntil = 0;
    this.channel = this.deps.createChannel(UNREAD_CHANNEL);
    if (this.channel !== null) {
      this.channel.onmessage = event => this.onMessage(event.data as Message);
      // Tab moi mo chua co so: hoi tab dai dien thay vi cho toi 60 s.
      this.channel.postMessage({ type: 'hello' } satisfies Message);
    }

    this.stopVisibility = this.deps.visibility.subscribe(() => this.onVisibilityChange());
    if (!this.deps.visibility.isHidden()) {
      this.claim();
    }
  }

  stop(): void {
    this.running = false;
    this.stopVisibility?.();
    this.stopVisibility = null;
    this.leave();
    this.channel?.close();
    this.channel = null;
  }

  /** Sau khi nguoi dung danh dau da doc: doi so ngay va bao cac tab khac. */
  decreaseLocally(by: number): void {
    this.deps.tracker.decrease(by);
    this.broadcast(this.deps.tracker.current);
  }

  /** So lay cung luc voi danh sach hop thu: lam moc de lan tham do dau con so duoc, va bao cac tab khac. */
  applyBaseline(count: UnreadCount): void {
    this.deps.tracker.apply(count, 'baseline');
    this.broadcast(count);
  }

  /** Doi nguoi dung: nguoi moi khong phai cho chu ky cua nguoi cu. */
  forgetLastPoll(): void {
    this.lastPollHere = Number.NEGATIVE_INFINITY;
    try {
      this.deps.storage?.removeItem(LAST_POLL_KEY);
    } catch {
      // Khong co gi de lam.
    }
  }

  private claim(): void {
    if (this.claimed) {
      return;
    }

    this.claimed = true;
    this.deps.leader.acquire(
      () => {
        this.isLeader = true;
        this.schedule();
      },
      () => {
        this.isLeader = false;
        this.clearTimer();
        this.abortInFlight();
      },
    );
  }

  private leave(): void {
    this.isLeader = false;
    this.claimed = false;
    this.clearTimer();
    this.abortInFlight();
    this.deps.leader.release();
  }

  private onVisibilityChange(): void {
    if (!this.running) {
      return;
    }

    if (this.deps.visibility.isHidden()) {
      this.leave();
    } else {
      this.claim();
    }
  }

  private onMessage(message: Message): void {
    if (message.type === 'hello') {
      if (this.isLeader && this.deps.tracker.known) {
        this.broadcast(this.deps.tracker.current);
      }
    } else if (message.userId === this.deps.userId()) {
      this.deps.tracker.apply({ unread: message.unread, capped: message.capped }, 'remote');
    }
  }

  private broadcast(state: UnreadCount): void {
    const userId = this.deps.userId();
    if (userId !== null) {
      this.channel?.postMessage({ type: 'count', userId, unread: state.unread, capped: state.capped } satisfies Message);
    }
  }

  private clearTimer(): void {
    this.cancelTimer?.();
    this.cancelTimer = null;
  }

  private abortInFlight(): void {
    this.inFlight?.abort();
    this.inFlight = null;
  }

  private readLastPoll(now: number): number {
    let raw: string | null = null;
    try {
      raw = this.deps.storage?.getItem(LAST_POLL_KEY) ?? null;
    } catch {
      return this.lastPollHere;
    }

    const value = raw === null ? Number.NaN : Number(raw);
    // Moc trong tuong lai la gia tri hong: neu tin thi khong bao gio tham do nua.
    return Number.isFinite(value) && value <= now ? Math.max(value, this.lastPollHere) : this.lastPollHere;
  }

  private writeLastPoll(now: number): void {
    this.lastPollHere = now;
    try {
      this.deps.storage?.setItem(LAST_POLL_KEY, String(now));
    } catch {
      // Chi mat kha nang chia se nhip giua cac tab.
    }
  }

  private jitter(): number {
    return Math.floor((this.deps.random ?? Math.random)() * MAX_JITTER_MS);
  }

  private schedule(): void {
    this.clearTimer();
    const now = this.deps.clock.now();
    let due = Math.max(this.readLastPoll(now) + POLL_INTERVAL_MS, this.backoffUntil);

    const blocked = this.deps.blocks.remainingMs('account');
    if (blocked > 0) {
      due = Math.max(due, now + blocked + this.jitter());
    }

    const wait = due - now;
    if (wait <= 0) {
      void this.poll();
    } else {
      this.cancelTimer = this.deps.clock.setTimer(() => void this.poll(), wait);
    }
  }

  private async poll(): Promise<void> {
    this.clearTimer();
    const controller = new AbortController();
    this.inFlight = controller;
    this.writeLastPoll(this.deps.clock.now());

    try {
      const count = await this.deps.fetchCount(controller.signal);
      if (controller.signal.aborted) {
        return;
      }

      this.failures = 0;
      this.backoffUntil = 0;
      this.deps.tracker.apply(count, 'poll');
      this.broadcast(count);
    } catch (error) {
      if (controller.signal.aborted) {
        return;
      }

      if (error instanceof SessionEndedError) {
        // Phien da het: su kien cua SessionStore se dung poller nay.
        this.inFlight = null;
        return;
      }

      this.recordFailure(error);
    }

    // Dung poller hay mat vai tro deu huy request nay, nen toi day van dang la dai dien.
    this.inFlight = null;
    this.schedule();
  }

  private recordFailure(error: unknown): void {
    if (error instanceof ApiError && error.status === 429) {
      // Client thuong da ghi roi; tu ghi khi chua co de moi tab deu dung. Thieu Retry-After thi blocks dung 60 s.
      if (this.deps.blocks.remainingMs('account') === 0) {
        this.deps.blocks.block('account', error.retryAfter);
      }

      return;
    }

    this.failures++;
    const delay = BACKOFF_MS[Math.min(this.failures, BACKOFF_MS.length) - 1]!;
    this.backoffUntil = this.deps.clock.now() + delay;
  }
}
