// Cua duy nhat ra mang cua toan ung dung (frontend-design §3.2, §4.3, §4.4). Test quet ma nguon do neu file khac goi fetch.
import type { Clock } from '../auth/clock';
import {
  PROACTIVE_WINDOW_MS,
  RefreshRateLimitedError,
  RefreshTransientError,
  SessionEndedError,
  type RefreshCoordinator,
  type Transport,
} from '../auth/refresh';
import type { SessionStore } from '../auth/session';
import type { RateLimitBlocks, RateScope } from '../ratelimit/blocks';
import { ApiError, problemFromResponse } from './problem';

/** Lau hon timeout 10 s cua cluster o Gateway, de loi 504 cua Gateway ve duoc toi client. */
const DEFAULT_TIMEOUT_MS = 15_000;

export type AuthMode = 'required' | 'optional' | 'none';

export interface RequestOptions {
  method?: 'GET' | 'POST' | 'PUT' | 'PATCH' | 'DELETE';
  /** Se duoc JSON.stringify; co body thi co `Content-Type: application/json`. */
  body?: unknown;
  /** `none` cho `/auth/*`: 401 o do la sai mat khau, khong phai token het han. */
  auth: AuthMode;
  /** Policy rate limit cua route (handoff §3.1). */
  scope: RateScope;
  signal?: AbortSignal;
}

export interface TransportOptions {
  baseUrl: string;
  fetchImpl?: (input: string, init: RequestInit) => Promise<Response>;
}

export function createTransport(options: TransportOptions): Transport {
  const origin = new URL(options.baseUrl).origin;
  const send = options.fetchImpl ?? ((input: string, init: RequestInit) => globalThis.fetch(input, init));

  return (path, init) => {
    // Chi nhan duong dan tuong doi cua API: token khong the bi gui nham ra mot origin khac.
    if (!path.startsWith('/api/')) {
      throw new TypeError('Transport only accepts paths under /api/');
    }

    const { timeoutMs = DEFAULT_TIMEOUT_MS, signal, ...rest } = init;
    const timeout = AbortSignal.timeout(timeoutMs);
    return send(origin + path, {
      ...rest,
      credentials: 'omit',
      signal: signal ? AbortSignal.any([signal, timeout]) : timeout,
    });
  };
}

export interface ApiClientDeps {
  transport: Transport;
  store: SessionStore;
  coordinator: RefreshCoordinator;
  blocks: RateLimitBlocks;
  clock: Clock;
  /** Goi mot lan khi phien vua ket thuc o tab nay; router dua nguoi dung ve `/login`. */
  onSessionEnded?: () => void;
}

export class ApiClient {
  private endedNotified = false;

  constructor(private readonly deps: ApiClientDeps) {
    deps.store.subscribe(change => {
      if (change.session !== null) {
        this.endedNotified = false;
      }
    });
  }

  async request<T>(path: string, options: RequestOptions): Promise<T> {
    this.throwIfBlocked(options.scope);

    const token = await this.tokenForRequest(options.auth);
    const response = await this.send(path, options, token);
    if (response.ok) {
      return this.parse<T>(response);
    }

    const error = await problemFromResponse(response);
    const canRecover = token !== undefined && options.auth !== 'none';
    if (canRecover && response.status === 401 && error.code === 'unauthorized') {
      return this.retryAfterUnauthorized<T>(path, options, token);
    }

    if (canRecover && response.status === 403 && error.code === 'forbidden') {
      return this.retryAfterForbidden<T>(path, options, token, error);
    }

    throw this.recorded(error, options.scope);
  }

  /** 401 nghia la request chua duoc xu ly, nen gui lai an toan ke ca POST. Dung MOT lan. */
  private async retryAfterUnauthorized<T>(path: string, options: RequestOptions, token: string): Promise<T> {
    let fresh: string;
    try {
      fresh = (await this.refresh(token)).accessToken;
    } catch (error) {
      throw this.toRequestError(error);
    }

    const response = await this.send(path, options, fresh);
    if (response.ok) {
      return this.parse<T>(response);
    }

    const error = await problemFromResponse(response);
    if (response.status === 401 && error.code === 'unauthorized') {
      this.deps.store.clear();
      this.notifyEnded();
      throw new SessionEndedError();
    }

    throw this.recorded(error, options.scope);
  }

  /** Vai tro co the vua doi (token cu mang vai tro cu, handoff §2.6). Lam moi khong duoc thi tra dung loi 403 ban dau. */
  private async retryAfterForbidden<T>(path: string, options: RequestOptions, token: string, original: ApiError): Promise<T> {
    let fresh: string;
    try {
      fresh = (await this.refresh(token)).accessToken;
    } catch (error) {
      if (error instanceof SessionEndedError) {
        this.notifyEnded();
        throw error;
      }

      throw original;
    }

    const response = await this.send(path, options, fresh);
    if (response.ok) {
      return this.parse<T>(response);
    }

    throw this.recorded(await problemFromResponse(response), options.scope);
  }

  /** Lam moi chu dong truoc khi gui. Khong lam moi duoc ma token con han thi van gui bang token hien tai. */
  private async tokenForRequest(auth: AuthMode): Promise<string | undefined> {
    if (auth === 'none') {
      return undefined;
    }

    const session = this.deps.store.read();
    if (session === null) {
      if (auth === 'required') {
        throw new SessionEndedError();
      }

      return undefined;
    }

    const remaining = session.accessExpiresAtLocal - this.deps.clock.now();
    if (remaining > PROACTIVE_WINDOW_MS) {
      return session.accessToken;
    }

    try {
      return (await this.refresh()).accessToken;
    } catch (error) {
      if (error instanceof SessionEndedError || remaining <= 0) {
        throw this.toRequestError(error);
      }

      return session.accessToken;
    }
  }

  private refresh(failedAccessToken?: string) {
    const blocked = this.deps.blocks.remainingMs('auth-token');
    if (blocked > 0) {
      return Promise.reject(new RefreshRateLimitedError(this.localRateLimitError(blocked)));
    }

    return this.deps.coordinator.ensureFresh(failedAccessToken);
  }

  private toRequestError(error: unknown): unknown {
    if (error instanceof SessionEndedError) {
      this.notifyEnded();
      return error;
    }

    if (error instanceof RefreshRateLimitedError) {
      this.deps.blocks.block('auth-token', error.apiError.retryAfter);
      return error.apiError;
    }

    if (error instanceof RefreshTransientError) {
      return new ApiError({ status: 0, code: 'network-error' });
    }

    return error;
  }

  private async send(path: string, options: RequestOptions, token: string | undefined): Promise<Response> {
    const headers: Record<string, string> = {};
    if (token !== undefined) {
      headers['Authorization'] = `Bearer ${token}`;
    }

    if (options.body !== undefined) {
      headers['Content-Type'] = 'application/json';
    }

    try {
      return await this.deps.transport(path, {
        method: options.method ?? 'GET',
        headers,
        ...(options.body !== undefined ? { body: JSON.stringify(options.body) } : {}),
        ...(options.signal !== undefined ? { signal: options.signal } : {}),
      });
    } catch (error) {
      if (options.signal?.aborted) {
        throw error;
      }

      if (error instanceof TypeError && error.message.startsWith('Transport only')) {
        throw error;
      }

      throw new ApiError({ status: 0, code: 'network-error' });
    }
  }

  private async parse<T>(response: Response): Promise<T> {
    if (response.status === 204) {
      return undefined as T;
    }

    return (await response.json()) as T;
  }

  private throwIfBlocked(scope: RateScope): void {
    const remaining = this.deps.blocks.remainingMs(scope);
    if (remaining > 0) {
      throw this.localRateLimitError(remaining);
    }
  }

  private localRateLimitError(remainingMs: number): ApiError {
    return new ApiError({ status: 429, code: 'too-many-requests', retryAfter: Math.ceil(remainingMs / 1000) });
  }

  /** Chi 429 cua Gateway moi chan ca scope. `too-many-attempts` la khoa theo email: email khac van dang nhap duoc. */
  private recorded(error: ApiError, scope: RateScope): ApiError {
    if (error.status === 429 && error.code === 'too-many-requests') {
      this.deps.blocks.block(scope, error.retryAfter);
    }

    return error;
  }

  private notifyEnded(): void {
    if (!this.endedNotified) {
      this.endedNotified = true;
      this.deps.onSessionEnded?.();
    }
  }
}
