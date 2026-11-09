import { computed, shallowRef } from 'vue';
import { ApiError } from '../api/problem';
import { messageForProblem } from '../api/problemMessages';
import type { Clock } from '../auth/clock';
import { SessionEndedError } from '../auth/refresh';
import { useCountdown } from './useCountdown';

const DEFAULT_RETRY_SECONDS = 60;

/** Trang thai loi chung cua mot man hinh: 429 thi dem nguoc, loi khac thi hien thong bao (frontend-design §3.4, §5.3). */
export function useFeedback(clock: Clock) {
  const problem = shallowRef<ApiError | null>(null);
  const notice = shallowRef<{ message: string; seconds: number } | null>(null);
  const { remaining, start } = useCountdown(clock);
  const blocked = computed(() => remaining.value > 0);
  /** Nguon cua loi dang hien; `null` la loi cua mot thao tac, khong lan tai nao xoa duoc (frontend-design §17.12). */
  let problemSource: string | null = null;

  function clear(): void {
    problem.value = null;
    notice.value = null;
    problemSource = null;
  }

  /** Lan tai cua `source` da thanh cong: chi xoa loi cua dung nguon do, khong dung toi thong bao 429. */
  function resolve(source: string): void {
    if (problemSource === source) {
      problem.value = null;
      problemSource = null;
    }
  }

  function report(error: unknown, source?: string): void {
    clear();
    if (error instanceof SessionEndedError) {
      // Dieu huong da lo o sessionNavigation.
      return;
    }

    const apiError = error instanceof ApiError ? error : new ApiError({ status: 0, code: 'unknown' });
    if (apiError.status === 429) {
      const seconds = apiError.retryAfter ?? DEFAULT_RETRY_SECONDS;
      notice.value = { message: messageForProblem(apiError.code), seconds };
      start(seconds);
    } else {
      problem.value = apiError;
      problemSource = source ?? null;
    }
  }

  return { problem, notice, remaining, blocked, clear, report, resolve };
}
