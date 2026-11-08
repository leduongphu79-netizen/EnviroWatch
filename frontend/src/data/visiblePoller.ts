// Lam moi dinh ky chi khi tab dang hien (frontend-design §3.7).
import { ApiError } from '../api/problem';
import type { Clock } from '../auth/clock';

export const REFRESH_INTERVAL_MS = 60_000;
const DEFAULT_RETRY_AFTER_MS = 60_000;

export interface VisibilitySource {
  isHidden(): boolean;
  subscribe(listener: () => void): () => void;
}

export function documentVisibility(doc: Document): VisibilitySource {
  return {
    isHidden: () => doc.hidden,
    subscribe(listener) {
      doc.addEventListener('visibilitychange', listener);
      return () => doc.removeEventListener('visibilitychange', listener);
    },
  };
}

export interface VisiblePollerDeps {
  clock: Clock;
  visibility: VisibilitySource;
  intervalMs?: number;
  onError?: (error: unknown) => void;
}

export class VisiblePoller {
  private running = false;
  private cancelTimer: (() => void) | null = null;
  private unsubscribe: (() => void) | null = null;
  private inFlight: AbortController | null = null;
  private lastStartedAt = Number.NEGATIVE_INFINITY;
  private notBefore = 0;
  private readonly intervalMs: number;

  constructor(
    private readonly load: (signal: AbortSignal) => Promise<void>,
    private readonly deps: VisiblePollerDeps,
  ) {
    this.intervalMs = deps.intervalMs ?? REFRESH_INTERVAL_MS;
  }

  start(): void {
    if (this.running) {
      return;
    }

    this.running = true;
    this.lastStartedAt = Number.NEGATIVE_INFINITY;
    this.notBefore = 0;
    this.unsubscribe = this.deps.visibility.subscribe(() => this.onVisibilityChange());
    if (!this.deps.visibility.isHidden()) {
      void this.run();
    }
  }

  stop(): void {
    this.running = false;
    this.unsubscribe?.();
    this.unsubscribe = null;
    this.clearTimer();
    this.abortInFlight();
  }

  private onVisibilityChange(): void {
    if (!this.running) {
      return;
    }

    if (this.deps.visibility.isHidden()) {
      this.clearTimer();
      this.abortInFlight();
    } else if (this.inFlight === null) {
      this.scheduleNext();
    }
  }

  private clearTimer(): void {
    this.cancelTimer?.();
    this.cancelTimer = null;
  }

  private abortInFlight(): void {
    if (this.inFlight !== null) {
      this.inFlight.abort();
      this.inFlight = null;
      // Lan tai vua huy khong mang lai gi: hien lai la tai ngay, khong doi het chu ky.
      this.lastStartedAt = Number.NEGATIVE_INFINITY;
    }
  }

  private scheduleNext(): void {
    this.clearTimer();
    const due = Math.max(this.lastStartedAt + this.intervalMs, this.notBefore);
    const wait = due - this.deps.clock.now();
    if (wait <= 0) {
      void this.run();
    } else {
      this.cancelTimer = this.deps.clock.setTimer(() => void this.run(), wait);
    }
  }

  private async run(): Promise<void> {
    this.clearTimer();
    const controller = new AbortController();
    this.inFlight = controller;
    this.lastStartedAt = this.deps.clock.now();

    try {
      await this.load(controller.signal);
    } catch (error) {
      if (controller.signal.aborted) {
        return;
      }

      if (error instanceof ApiError && error.status === 429) {
        this.notBefore = this.deps.clock.now() + (error.retryAfter !== undefined ? error.retryAfter * 1000 : DEFAULT_RETRY_AFTER_MS);
      }

      this.deps.onError?.(error);
    }

    if (controller.signal.aborted) {
      return;
    }

    this.inFlight = null;
    if (this.running && !this.deps.visibility.isHidden()) {
      this.scheduleNext();
    }
  }
}
