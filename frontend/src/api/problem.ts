// Doc ProblemDetails (RFC 9457) thanh mot loai loi duy nhat cho toan ung dung.

const TYPE_MARKER = '/problems/';

export interface ApiErrorInit {
  status: number;
  code: string;
  detail?: string;
  traceId?: string | undefined;
  requestId?: string | undefined;
  retryAfter?: number | undefined;
}

export class ApiError extends Error {
  readonly status: number;
  /** Phan sau `/problems/`. Chi re nhanh theo truong nay. */
  readonly code: string;
  readonly detail: string;
  readonly traceId: string | undefined;
  readonly requestId: string | undefined;
  /** Giay, tu header `Retry-After`. */
  readonly retryAfter: number | undefined;

  constructor(init: ApiErrorInit) {
    super(init.code);
    this.name = 'ApiError';
    this.status = init.status;
    this.code = init.code;
    this.detail = init.detail ?? '';
    this.traceId = init.traceId;
    this.requestId = init.requestId;
    this.retryAfter = init.retryAfter;
  }
}

/** So giay nguyen khong am. Dang ngay thang cua HTTP khong duoc API nay dung nen coi nhu khong co. */
export function parseRetryAfter(value: string | null): number | undefined {
  if (value === null || !/^\d+$/.test(value.trim())) {
    return undefined;
  }

  return Number(value.trim());
}

export function problemCodeFromType(type: unknown): string {
  if (typeof type !== 'string') {
    return 'unknown';
  }

  const at = type.indexOf(TYPE_MARKER);
  const code = at < 0 ? '' : type.slice(at + TYPE_MARKER.length);
  return code === '' ? 'unknown' : code;
}

export async function problemFromResponse(res: Response): Promise<ApiError> {
  let body: unknown = null;
  try {
    body = await res.json();
  } catch {
    // Than rong hoac khong phai JSON (vi du trang loi cua mot proxy): van tra loi co status.
  }

  const fields = (typeof body === 'object' && body !== null ? body : {}) as Record<string, unknown>;
  return new ApiError({
    status: res.status,
    code: problemCodeFromType(fields['type']),
    detail: typeof fields['detail'] === 'string' ? fields['detail'] : '',
    traceId: typeof fields['traceId'] === 'string' ? fields['traceId'] : undefined,
    requestId: res.headers.get('X-Request-Id') ?? undefined,
    retryAfter: parseRetryAfter(res.headers.get('Retry-After')),
  });
}
