// "Bi chan toi T" dung chung giua cac tab (frontend-design §3.2, §5.3): mot tab bi 429 thi tab khac cung khong goi don.
import type { Clock } from '../auth/clock';
import type { StorageLike } from '../auth/session';

export type RateScope = 'auth-strict' | 'auth-token' | 'data' | 'account';

const SCOPES: readonly RateScope[] = ['auth-strict', 'auth-token', 'data', 'account'];
/** Hai scope nay tinh theo nguoi dung (hoac co the), nen doi nguoi dung thi xoa. Hai scope `auth-*` tinh theo IP, doi nguoi dung khong doi duoc gi. */
const USER_SCOPES: readonly RateScope[] = ['data', 'account'];
const DEFAULT_RETRY_AFTER_S = 60;
/** localStorage ai cung sua duoc va co the hong: khong de mot gia tri la lam ung dung dung vinh vien. */
const MAX_BLOCK_MS = 3_600_000;

function keyFor(scope: RateScope): string {
  return `ew.blockedUntil.${scope}`;
}

export class RateLimitBlocks {
  private readonly memory = new Map<RateScope, number>();

  constructor(
    private readonly storage: StorageLike | null,
    private readonly clock: Clock,
  ) {}

  /** @param retryAfterSeconds Tu header `Retry-After`; thieu thi 60 (bang ca cua so cua Gateway). */
  block(scope: RateScope, retryAfterSeconds: number | undefined): void {
    const seconds = retryAfterSeconds ?? DEFAULT_RETRY_AFTER_S;
    const until = this.clock.now() + Math.min(seconds * 1000, MAX_BLOCK_MS);
    if (until <= this.readUntil(scope)) {
      return;
    }

    this.memory.set(scope, until);
    try {
      this.storage?.setItem(keyFor(scope), String(until));
    } catch {
      // Chi con hieu luc trong tab nay.
    }
  }

  remainingMs(scope: RateScope): number {
    const remaining = this.readUntil(scope) - this.clock.now();
    return remaining > 0 ? remaining : 0;
  }

  clearUserScopes(): void {
    for (const scope of USER_SCOPES) {
      this.clear(scope);
    }
  }

  clearAll(): void {
    for (const scope of SCOPES) {
      this.clear(scope);
    }
  }

  private clear(scope: RateScope): void {
    this.memory.delete(scope);
    try {
      this.storage?.removeItem(keyFor(scope));
    } catch {
      // Khong co gi de lam.
    }
  }

  private readUntil(scope: RateScope): number {
    const inMemory = this.memory.get(scope) ?? 0;
    let raw: string | null = null;
    try {
      raw = this.storage?.getItem(keyFor(scope)) ?? null;
    } catch {
      return inMemory;
    }

    const stored = raw === null ? 0 : Number(raw);
    // Qua xa hon muc ghi duoc la gia tri bi sua hoac hong: bo qua. Chi kep luc doc thi moc van o tuong lai xa, va bi chan mai mai.
    const usable = Number.isFinite(stored) && stored <= this.clock.now() + MAX_BLOCK_MS ? stored : 0;
    return Math.max(inMemory, usable);
  }
}
