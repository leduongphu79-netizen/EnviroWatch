// Phan loai loi cua form dang nhap / dang ky theo `code` (frontend-design §3.4, §2.5).
import { ApiError } from '../api/problem';
import { messageForProblem } from '../api/problemMessages';

export type AuthField = 'email' | 'password' | 'displayName';

const FIELD_BY_CODE: Readonly<Record<string, AuthField>> = {
  'invalid-email': 'email',
  'email-taken': 'email',
  'invalid-password': 'password',
  'invalid-display-name': 'displayName',
};

/** Hai loai 429 co pham vi khac nhau nen cau khac nhau (handoff §2.5). */
const RETRY_MESSAGES: Readonly<Record<string, string>> = {
  'too-many-attempts': 'Too many sign-in attempts for this account.',
  'too-many-requests': 'Too many requests from your network.',
};

const DEFAULT_RETRY_SECONDS = 60;

export type AuthProblem =
  | { kind: 'field'; field: AuthField; message: string }
  | { kind: 'retry'; message: string; seconds: number }
  | { kind: 'form'; error: ApiError };

export function classifyAuthProblem(error: unknown): AuthProblem {
  if (!(error instanceof ApiError)) {
    return { kind: 'form', error: new ApiError({ status: 0, code: 'unknown' }) };
  }

  const field = Object.hasOwn(FIELD_BY_CODE, error.code) ? FIELD_BY_CODE[error.code] : undefined;
  if (field !== undefined) {
    return { kind: 'field', field, message: messageForProblem(error.code) };
  }

  if (error.status === 429 && Object.hasOwn(RETRY_MESSAGES, error.code)) {
    return { kind: 'retry', message: RETRY_MESSAGES[error.code]!, seconds: error.retryAfter ?? DEFAULT_RETRY_SECONDS };
  }

  return { kind: 'form', error };
}

/** Server moi la ben quyet dinh; day chi tranh ton mot luot auth-strict (20 / phut) cho mot loi hien nhien. */
export function passwordTooShort(password: string): boolean {
  return [...password].length < 15;
}
