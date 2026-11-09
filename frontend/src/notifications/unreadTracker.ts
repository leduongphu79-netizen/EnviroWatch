// So thong bao chua doc cua tab nay. Khong phu thuoc Vue de test nhieu tab.
import type { UnreadCount } from '../api/types';

export type UnreadSource = 'poll' | 'remote' | 'local' | 'baseline';

export interface UnreadChange {
  state: UnreadCount;
  /** Tang so voi gia tri da biet. Lan dau biet so khong tinh la tang. */
  increased: boolean;
  source: UnreadSource;
}

const ZERO: UnreadCount = { unread: 0, capped: false };

export class UnreadTracker {
  private state: UnreadCount = ZERO;
  private isKnown = false;
  private readonly listeners = new Set<(change: UnreadChange) => void>();

  get current(): UnreadCount {
    return this.state;
  }

  get known(): boolean {
    return this.isKnown;
  }

  subscribe(listener: (change: UnreadChange) => void): () => void {
    this.listeners.add(listener);
    return () => {
      this.listeners.delete(listener);
    };
  }

  apply(next: UnreadCount, source: UnreadSource): void {
    const increased = this.isKnown && (next.unread > this.state.unread || (next.capped && !this.state.capped));
    this.state = { unread: next.unread, capped: next.capped };
    this.isKnown = true;
    this.emit(increased, source);
  }

  /** Sau khi danh dau da doc. Dang o tran thi khong biet so that; lan tham do sau se doi chieu. */
  decrease(by: number): void {
    if (this.state.capped) {
      return;
    }

    this.state = { unread: Math.max(0, this.state.unread - by), capped: false };
    this.emit(false, 'local');
  }

  reset(): void {
    this.state = ZERO;
    this.isKnown = false;
    this.emit(false, 'local');
  }

  private emit(increased: boolean, source: UnreadSource): void {
    for (const listener of [...this.listeners]) {
      listener({ state: this.state, increased, source });
    }
  }
}

export function badgeText(state: UnreadCount): string {
  return state.capped ? '1000+' : String(state.unread);
}

export function badgeLabel(state: UnreadCount): string {
  if (state.capped) {
    return 'More than 1000 unread notifications';
  }

  return state.unread === 1 ? '1 unread notification' : `${state.unread} unread notifications`;
}
