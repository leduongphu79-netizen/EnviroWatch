// Nguon su that ve phien dang nhap, chia se giua cac tab qua localStorage (frontend-design §4.1).
import type { Profile, TokenResponse } from '../api/types';

export const SESSION_KEY = 'ew.session';
const SCHEMA_VERSION = 1;

export interface Session {
  v: 1;
  accessToken: string;
  /** Moc theo dong ho cua may nay: luc nhan phan hoi + `expiresIn`. Khong so voi gio server vi dong ho may co the lech. */
  accessExpiresAtLocal: number;
  refreshToken: string;
  refreshExpiresAt: string;
  user: Profile;
}

export type StorageLike = Pick<Storage, 'getItem' | 'setItem' | 'removeItem'>;

export interface StorageChange {
  /** `null` khi `localStorage.clear()`. */
  key: string | null;
  newValue: string | null;
}

export type SessionChangeKind = 'signed-in' | 'updated' | 'signed-out' | 'user-changed';

export interface SessionChange {
  kind: SessionChangeKind;
  session: Session | null;
  origin: 'local' | 'remote';
}

export interface SessionStoreDeps {
  storage: StorageLike | null;
  /** Dang ky nghe su kien `storage` cua trinh duyet (chi ban tu tab KHAC). Tra ve ham huy. */
  listenStorage?: (fn: (change: StorageChange) => void) => () => void;
}

export function sessionFromTokens(tokens: TokenResponse, receivedAt: number): Session {
  return {
    v: SCHEMA_VERSION,
    accessToken: tokens.accessToken,
    accessExpiresAtLocal: receivedAt + tokens.expiresIn * 1000,
    refreshToken: tokens.refreshToken,
    refreshExpiresAt: tokens.refreshTokenExpiresAt,
    user: tokens.user,
  };
}

function isNonEmptyString(value: unknown): value is string {
  return typeof value === 'string' && value !== '';
}

function isProfile(value: unknown): value is Profile {
  if (typeof value !== 'object' || value === null) {
    return false;
  }

  const user = value as Record<string, unknown>;
  return (
    isNonEmptyString(user['id']) &&
    isNonEmptyString(user['email']) &&
    typeof user['displayName'] === 'string' &&
    (user['role'] === 'user' || user['role'] === 'developer' || user['role'] === 'admin') &&
    typeof user['createdAt'] === 'string'
  );
}

export function isTokenResponse(value: unknown): value is TokenResponse {
  if (typeof value !== 'object' || value === null) {
    return false;
  }

  const body = value as Record<string, unknown>;
  return (
    isNonEmptyString(body['accessToken']) &&
    isNonEmptyString(body['refreshToken']) &&
    typeof body['expiresIn'] === 'number' &&
    Number.isFinite(body['expiresIn']) &&
    body['expiresIn'] > 0 &&
    typeof body['refreshTokenExpiresAt'] === 'string' &&
    isProfile(body['user'])
  );
}

function parseSession(raw: string | null): Session | null {
  if (raw === null) {
    return null;
  }

  let value: unknown;
  try {
    value = JSON.parse(raw);
  } catch {
    return null;
  }

  if (typeof value !== 'object' || value === null) {
    return null;
  }

  const session = value as Record<string, unknown>;
  const valid =
    session['v'] === SCHEMA_VERSION &&
    isNonEmptyString(session['accessToken']) &&
    typeof session['accessExpiresAtLocal'] === 'number' &&
    Number.isFinite(session['accessExpiresAtLocal']) &&
    isNonEmptyString(session['refreshToken']) &&
    typeof session['refreshExpiresAt'] === 'string' &&
    isProfile(session['user']);

  return valid ? (value as Session) : null;
}

export class SessionStore {
  private readonly listeners = new Set<(change: SessionChange) => void>();
  private readonly stopListening: (() => void) | undefined;
  /** Dung khi localStorage khong ghi duoc (che do rieng tu, het han muc): phien chi con trong tab nay. */
  private memory: Session | null = null;
  private storageUsable: boolean;
  private lastUserId: string | null;

  constructor(private readonly deps: SessionStoreDeps) {
    this.storageUsable = deps.storage !== null;
    this.lastUserId = this.read()?.user.id ?? null;
    this.stopListening = deps.listenStorage?.(change => this.onStorage(change));
  }

  /** `false` nghia la phien khong song qua tai lai trang; UI hien bang canh bao. */
  get persistent(): boolean {
    return this.storageUsable;
  }

  read(): Session | null {
    if (!this.storageUsable) {
      return this.memory;
    }

    let raw: string | null;
    try {
      raw = this.deps.storage!.getItem(SESSION_KEY);
    } catch {
      this.storageUsable = false;
      return this.memory;
    }

    const session = parseSession(raw);
    if (raw !== null && session === null) {
      // Du lieu hong hoac schema cu: khong co cach nao dung duoc, va de lai se loi mai.
      this.removeFromStorage();
    }

    return session;
  }

  write(session: Session): void {
    if (this.storageUsable) {
      try {
        this.deps.storage!.setItem(SESSION_KEY, JSON.stringify(session));
      } catch {
        this.storageUsable = false;
      }
    }

    this.memory = this.storageUsable ? null : session;
    this.emit(session, 'local');
  }

  clear(): void {
    this.memory = null;
    this.removeFromStorage();
    this.emit(null, 'local');
  }

  subscribe(listener: (change: SessionChange) => void): () => void {
    this.listeners.add(listener);
    return () => {
      this.listeners.delete(listener);
    };
  }

  dispose(): void {
    this.stopListening?.();
    this.listeners.clear();
  }

  private removeFromStorage(): void {
    if (!this.storageUsable) {
      return;
    }

    try {
      this.deps.storage!.removeItem(SESSION_KEY);
    } catch {
      this.storageUsable = false;
    }
  }

  private onStorage(change: StorageChange): void {
    if (change.key !== SESSION_KEY && change.key !== null) {
      return;
    }

    this.emit(change.key === null ? null : parseSession(change.newValue), 'remote');
  }

  private emit(session: Session | null, origin: 'local' | 'remote'): void {
    const previous = this.lastUserId;
    const next = session?.user.id ?? null;
    this.lastUserId = next;

    let kind: SessionChangeKind;
    if (next === null) {
      if (previous === null) {
        return;
      }

      kind = 'signed-out';
    } else if (previous === null) {
      kind = 'signed-in';
    } else {
      kind = previous === next ? 'updated' : 'user-changed';
    }

    for (const listener of [...this.listeners]) {
      listener({ kind, session, origin });
    }
  }
}

/**
 * Cache gan voi mot nguoi dung (so chua doc, danh sach thong bao, khoi chan theo nguoi dung). Khi doi nguoi hoac dang xuat phai xoa het,
 * neu khong tab nay se hien du lieu cua nguoi truoc (frontend-design §4.5).
 */
export class UserScope {
  private readonly resets = new Set<() => void>();

  constructor(store: SessionStore) {
    store.subscribe(change => {
      if (change.kind === 'user-changed' || change.kind === 'signed-out') {
        for (const reset of [...this.resets]) {
          reset();
        }
      }
    });
  }

  register(reset: () => void): () => void {
    this.resets.add(reset);
    return () => {
      this.resets.delete(reset);
    };
  }
}
