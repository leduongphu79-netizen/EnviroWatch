import { onScopeDispose, ref } from 'vue';
import type { Clock } from '../auth/clock';

export function useCountdown(clock: Clock) {
  const remaining = ref(0);
  let deadline = 0;
  let cancel: (() => void) | null = null;

  function stop(): void {
    cancel?.();
    cancel = null;
  }

  function tick(): void {
    remaining.value = Math.max(0, Math.ceil((deadline - clock.now()) / 1000));
    cancel = remaining.value > 0 ? clock.setTimer(tick, 1000) : null;
  }

  function start(seconds: number): void {
    stop();
    deadline = clock.now() + seconds * 1000;
    tick();
  }

  onScopeDispose(stop);
  return { remaining, start };
}
