// Lam moi token MOT LAN DUY NHAT giua cac tab (frontend-design §4.2). Server khong co an han: hai lan lam moi cung mot token la "dung lai"
// va thu hoi ca ho token, ke ca token cua ben thang (da kiem that, handoff §2.3).
import { ApiError, problemFromResponse } from '../api/problem';
import type { Clock } from './clock';
import { LockTimeoutError, type LockProvider } from './locks';
import { isTokenResponse, sessionFromTokens, type Session, type SessionStore } from './session';

export const REFRESH_PATH = '/api/identity/auth/refresh';
export const LOGOUT_PATH = '/api/identity/auth/logout';
export const REFRESH_LOCK = 'ew-refresh';
/** Con it hon chung nay thi lam moi truoc khi gui request. */
export const PROACTIVE_WINDOW_MS = 60_000;
const LOCK_WAIT_MS = 20_000;
export const REFRESH_TIMEOUT_MS = 15_000;

export type Transport = (path: string, init: RequestInit & { timeoutMs?: number }) => Promise<Response>;

/** Phien da ket thuc that su. Duy nhat loi nay moi dua nguoi dung ve man hinh dang nhap. */
export class SessionEndedError extends Error {
  constructor() {
    super('Session ended');
    this.name = 'SessionEndedError';
  }
}

export class RefreshRateLimitedError extends Error {
  constructor(readonly apiError: ApiError) {
    super('Refresh rate limited');
    this.name = 'RefreshRateLimitedError';
  }
}

/** Mang loi, 5xx, het gio, khong lay duoc khoa: phien VAN CON, chi la luc nay chua lam moi duoc. */
export class RefreshTransientError extends Error {
  constructor(message: string) {
    super(message);
    this.name = 'RefreshTransientError';
  }
}

export interface RefreshCoordinatorDeps {
  store: SessionStore;
  locks: LockProvider;
  transport: Transport;
  clock: Clock;
}

const JSON_POST = { method: 'POST', headers: { 'Content-Type': 'application/json' } } as const;

export class RefreshCoordinator {
  private inFlight: Promise<Session> | null = null;

  constructor(private readonly deps: RefreshCoordinatorDeps) {}

  /**
   * @param failedAccessToken Token vua bi 401. Bo trong = lam moi chu dong (chi lam neu sap het han).
   */
  ensureFresh(failedAccessToken?: string): Promise<Session> {
    if (this.inFlight !== null) {
      return this.inFlight;
    }

    const running = this.runLocked(failedAccessToken).finally(() => {
      this.inFlight = null;
    });
    this.inFlight = running;
    return running;
  }

  /**
   * Trong khoa de khong dua voi mot lan lam moi dang chay: neu khong, token gui len logout co the vua bi xoay, va phien moi cua lan lam moi
   * se con song. Xoa phien truoc khi goi mang: server loi thi van coi la da dang xuat.
   */
  async logout(): Promise<void> {
    try {
      await this.deps.locks.run(REFRESH_LOCK, () => this.logoutLocked(), { timeoutMs: LOCK_WAIT_MS });
    } catch (error) {
      if (!(error instanceof LockTimeoutError)) {
        throw error;
      }

      await this.logoutLocked();
    }
  }

  private async runLocked(failedAccessToken: string | undefined): Promise<Session> {
    try {
      return await this.deps.locks.run(REFRESH_LOCK, () => this.refreshIfNeeded(failedAccessToken), { timeoutMs: LOCK_WAIT_MS });
    } catch (error) {
      if (error instanceof LockTimeoutError) {
        throw new RefreshTransientError(error.message);
      }

      throw error;
    }
  }

  private async refreshIfNeeded(failedAccessToken: string | undefined): Promise<Session> {
    const { store, transport, clock } = this.deps;

    // Doc lai SAU khi co khoa: trong luc cho, tab khac co the da lam moi xong.
    const current = store.read();
    if (current === null) {
      throw new SessionEndedError();
    }

    if (failedAccessToken !== undefined) {
      if (current.accessToken !== failedAccessToken) {
        return current;
      }
    } else if (current.accessExpiresAtLocal - clock.now() > PROACTIVE_WINDOW_MS) {
      return current;
    }

    let response: Response;
    try {
      response = await transport(REFRESH_PATH, {
        ...JSON_POST,
        body: JSON.stringify({ refreshToken: current.refreshToken }),
        timeoutMs: REFRESH_TIMEOUT_MS,
      });
    } catch {
      throw new RefreshTransientError('Refresh request failed');
    }

    if (response.ok) {
      return this.storeTokens(response);
    }

    const error = await problemFromResponse(response);
    if (response.status === 401 && error.code === 'invalid-refresh-token') {
      // Du phong (lease) co the de hai tab cung goi: bi 401 chua chac da het phien, co the tab kia vua thang.
      const latest = store.read();
      if (latest !== null && latest.refreshToken !== current.refreshToken) {
        return latest;
      }

      store.clear();
      throw new SessionEndedError();
    }

    if (response.status === 429) {
      throw new RefreshRateLimitedError(error);
    }

    throw new RefreshTransientError(`Refresh failed with status ${response.status}`);
  }

  private async storeTokens(response: Response): Promise<Session> {
    const { store, clock } = this.deps;
    const receivedAt = clock.now();

    let body: unknown;
    try {
      body = await response.json();
    } catch {
      throw new RefreshTransientError('Refresh response was not JSON');
    }

    if (!isTokenResponse(body)) {
      throw new RefreshTransientError('Refresh response was malformed');
    }

    const session = sessionFromTokens(body, receivedAt);
    store.write(session);
    return session;
  }

  private async logoutLocked(): Promise<void> {
    const { store, transport } = this.deps;
    const current = store.read();
    if (current === null) {
      return;
    }

    store.clear();
    try {
      await transport(LOGOUT_PATH, {
        ...JSON_POST,
        body: JSON.stringify({ refreshToken: current.refreshToken }),
        timeoutMs: REFRESH_TIMEOUT_MS,
      });
    } catch {
      // Phien o client da xoa. Refresh token con song tren server toi khi het han; khong co cach nao khac khi mat mang.
    }
  }
}
