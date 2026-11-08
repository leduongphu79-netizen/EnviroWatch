import { describe, expect, it, vi } from 'vitest';
import { ApiError } from '../../src/api/problem';
import { VisiblePoller, type VisibilitySource } from '../../src/data/visiblePoller';
import { FakeClock, flush } from '../fakes';

class FakeVisibility implements VisibilitySource {
  hidden = false;
  private readonly listeners = new Set<() => void>();

  isHidden(): boolean {
    return this.hidden;
  }

  subscribe(listener: () => void): () => void {
    this.listeners.add(listener);
    return () => {
      this.listeners.delete(listener);
    };
  }

  get listenerCount(): number {
    return this.listeners.size;
  }

  set(hidden: boolean): void {
    this.hidden = hidden;
    for (const listener of [...this.listeners]) {
      listener();
    }
  }
}

function build(load: (signal: AbortSignal) => Promise<void> = async () => undefined) {
  const clock = new FakeClock();
  const visibility = new FakeVisibility();
  const spy = vi.fn(load);
  const onError = vi.fn();
  const poller = new VisiblePoller(spy, { clock, visibility, onError });
  return { clock, visibility, spy, onError, poller };
}

const MINUTE = 60_000;

describe('VisiblePoller', () => {
  it('loads at once, then every 60 seconds', async () => {
    const { clock, spy, poller } = build();

    poller.start();
    await flush();
    expect(spy).toHaveBeenCalledTimes(1);

    await clock.advance(MINUTE - 1);
    expect(spy).toHaveBeenCalledTimes(1);

    await clock.advance(1);
    expect(spy).toHaveBeenCalledTimes(2);

    await clock.advance(MINUTE);
    expect(spy).toHaveBeenCalledTimes(3);
    poller.stop();
  });

  it('does not load while the tab starts hidden, then loads on becoming visible', async () => {
    const { clock, visibility, spy, poller } = build();
    visibility.hidden = true;

    poller.start();
    await clock.advance(5 * MINUTE);
    expect(spy).not.toHaveBeenCalled();

    visibility.set(false);
    await flush();
    expect(spy).toHaveBeenCalledTimes(1);
    poller.stop();
  });

  it('stops polling while hidden', async () => {
    const { clock, visibility, spy, poller } = build();
    poller.start();
    await flush();

    visibility.set(true);
    await clock.advance(10 * MINUTE);

    expect(spy).toHaveBeenCalledTimes(1);
    expect(clock.pendingTimers).toBe(0);
    poller.stop();
  });

  it('loads at once when shown again after more than a minute', async () => {
    const { clock, visibility, spy, poller } = build();
    poller.start();
    await flush();
    visibility.set(true);
    await clock.advance(2 * MINUTE);

    visibility.set(false);
    await flush();

    expect(spy).toHaveBeenCalledTimes(2);
    poller.stop();
  });

  it('waits out the remainder when shown again within the minute', async () => {
    const { clock, visibility, spy, poller } = build();
    poller.start();
    await flush();
    visibility.set(true);
    await clock.advance(20_000);

    visibility.set(false);
    await flush();
    expect(spy).toHaveBeenCalledTimes(1);

    await clock.advance(39_999);
    expect(spy).toHaveBeenCalledTimes(1);

    await clock.advance(1);
    expect(spy).toHaveBeenCalledTimes(2);
    poller.stop();
  });

  it('aborts an in-flight load when hidden and loads again at once when shown', async () => {
    const signals: AbortSignal[] = [];
    const { visibility, spy, poller } = build(signal => {
      signals.push(signal);
      return new Promise(() => undefined);
    });
    poller.start();
    await flush();

    visibility.set(true);
    expect(signals[0]!.aborted).toBe(true);

    visibility.set(false);
    await flush();
    expect(spy).toHaveBeenCalledTimes(2);
    poller.stop();
  });

  it('aborts on stop and never loads again', async () => {
    const signals: AbortSignal[] = [];
    const { clock, spy, poller } = build(signal => {
      signals.push(signal);
      return new Promise(() => undefined);
    });
    poller.start();
    await flush();

    poller.stop();

    expect(signals[0]!.aborted).toBe(true);
    await clock.advance(10 * MINUTE);
    expect(spy).toHaveBeenCalledTimes(1);
  });

  it('removes its visibility listener on stop', async () => {
    const { visibility, poller } = build();
    poller.start();
    expect(visibility.listenerCount).toBe(1);

    poller.stop();

    expect(visibility.listenerCount).toBe(0);
  });

  it('ignores visibility changes after stop', async () => {
    const { visibility, spy, poller } = build();
    poller.start();
    await flush();
    poller.stop();

    visibility.set(true);
    visibility.set(false);
    await flush();

    expect(spy).toHaveBeenCalledTimes(1);
  });

  it('never overlaps: a slow load blocks the next one', async () => {
    let finish = () => {};
    let call = 0;
    const { clock, spy, poller } = build(
      () =>
        new Promise<void>(resolve => {
          call++;
          if (call === 1) {
            finish = resolve;
          } else {
            resolve();
          }
        }),
    );
    poller.start();
    await flush();

    await clock.advance(3 * MINUTE);
    expect(spy).toHaveBeenCalledTimes(1);

    finish();
    await flush();
    expect(spy).toHaveBeenCalledTimes(2);
    poller.stop();
  });

  it('does not start twice', async () => {
    const { spy, poller } = build();

    poller.start();
    poller.start();
    await flush();

    expect(spy).toHaveBeenCalledTimes(1);
    poller.stop();
  });

  it('can restart and loads at once', async () => {
    const { spy, poller } = build();
    poller.start();
    await flush();
    poller.stop();

    poller.start();
    await flush();

    expect(spy).toHaveBeenCalledTimes(2);
    poller.stop();
  });

  it('reports errors and keeps polling', async () => {
    const failure = new ApiError({ status: 502, code: 'upstream-unavailable' });
    const { clock, spy, onError, poller } = build(() => Promise.reject(failure));
    poller.start();
    await flush();

    expect(onError).toHaveBeenCalledWith(failure);

    await clock.advance(MINUTE);
    expect(spy).toHaveBeenCalledTimes(2);
    poller.stop();
  });

  it('honours a Retry-After longer than the interval', async () => {
    const limited = new ApiError({ status: 429, code: 'too-many-requests', retryAfter: 150 });
    let first = true;
    const { clock, spy, poller } = build(() => {
      if (first) {
        first = false;
        return Promise.reject(limited);
      }

      return Promise.resolve();
    });
    poller.start();
    await flush();

    await clock.advance(149_999);
    expect(spy).toHaveBeenCalledTimes(1);

    await clock.advance(1);
    expect(spy).toHaveBeenCalledTimes(2);
    poller.stop();
  });

  it('waits a full minute on a 429 without Retry-After', async () => {
    let first = true;
    const { clock, spy, poller } = build(() => {
      if (first) {
        first = false;
        return Promise.reject(new ApiError({ status: 429, code: 'too-many-requests' }));
      }

      return Promise.resolve();
    });
    poller.start();
    await flush();

    await clock.advance(MINUTE - 1);
    expect(spy).toHaveBeenCalledTimes(1);

    await clock.advance(1);
    expect(spy).toHaveBeenCalledTimes(2);
    poller.stop();
  });

  it('waits 60 seconds on a 429 without Retry-After even with a shorter interval', async () => {
    const clock = new FakeClock();
    const visibility = new FakeVisibility();
    let first = true;
    const spy = vi.fn(() => {
      if (first) {
        first = false;
        return Promise.reject(new ApiError({ status: 429, code: 'too-many-requests' }));
      }

      return Promise.resolve();
    });
    const poller = new VisiblePoller(spy, { clock, visibility, intervalMs: 10_000 });
    poller.start();
    await flush();

    await clock.advance(59_999);
    expect(spy).toHaveBeenCalledTimes(1);

    await clock.advance(1);
    expect(spy).toHaveBeenCalledTimes(2);
    poller.stop();
  });

  it('does not schedule more work if the tab became hidden without an event', async () => {
    let finish = () => {};
    const { clock, visibility, spy, poller } = build(() => new Promise<void>(resolve => (finish = resolve)));
    poller.start();
    await flush();

    visibility.hidden = true;
    finish();
    await flush();
    await clock.advance(10 * MINUTE);

    expect(spy).toHaveBeenCalledTimes(1);
    poller.stop();
  });

  it('does not overlap when a visibility event arrives during a slow load', async () => {
    const { clock, visibility, spy, poller } = build(() => new Promise(() => undefined));
    poller.start();
    await flush();

    visibility.set(false);
    await clock.advance(3 * MINUTE);

    expect(spy).toHaveBeenCalledTimes(1);
    poller.stop();
  });

  it('keeps honouring Retry-After across a hide and show', async () => {
    let first = true;
    const { clock, visibility, spy, poller } = build(() => {
      if (first) {
        first = false;
        return Promise.reject(new ApiError({ status: 429, code: 'too-many-requests', retryAfter: 300 }));
      }

      return Promise.resolve();
    });
    poller.start();
    await flush();
    visibility.set(true);
    await clock.advance(2 * MINUTE);

    visibility.set(false);
    await flush();
    expect(spy).toHaveBeenCalledTimes(1);

    await clock.advance(3 * MINUTE);
    expect(spy).toHaveBeenCalledTimes(2);
    poller.stop();
  });

  it('does not report the failure of an aborted load', async () => {
    const { onError, poller } = build(
      signal =>
        new Promise((_resolve, reject) => {
          signal.addEventListener('abort', () => reject(new DOMException('Aborted', 'AbortError')));
        }),
    );
    poller.start();
    await flush();

    poller.stop();
    await flush();

    expect(onError).not.toHaveBeenCalled();
  });
});
