/** Thoi gian la phu thuoc tiem vao, de test hai tab va het han bang dong ho gia. */
export interface Clock {
  now(): number;
  /** Tra ve ham huy. */
  setTimer(fn: () => void, ms: number): () => void;
}

export const systemClock: Clock = {
  now: () => Date.now(),
  setTimer(fn, ms) {
    const id = setTimeout(fn, ms);
    return () => clearTimeout(id);
  },
};

export function sleep(clock: Clock, ms: number): Promise<void> {
  return new Promise(resolve => {
    clock.setTimer(resolve, ms);
  });
}
