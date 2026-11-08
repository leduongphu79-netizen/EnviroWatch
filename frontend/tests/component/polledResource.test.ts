// @vitest-environment jsdom
import { flushPromises, mount } from '@vue/test-utils';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { defineComponent, h } from 'vue';
import { ApiError } from '../../src/api/problem';
import { ServicesKey } from '../../src/app/services';
import { SessionEndedError } from '../../src/auth/refresh';
import StaleBanner from '../../src/components/StaleBanner.vue';
import { usePolledResource } from '../../src/composables/usePolledResource';
import { flush } from '../fakes';
import { makeServices } from '../helpers/services';

function setHidden(hidden: boolean): void {
  Object.defineProperty(document, 'hidden', { configurable: true, value: hidden });
  document.dispatchEvent(new Event('visibilitychange'));
}

afterEach(() => {
  setHidden(false);
});

function mountWith<T>(fetcher: (signal: AbortSignal) => Promise<T>) {
  const t = makeServices();
  let api!: ReturnType<typeof usePolledResource<T>>;
  const Probe = defineComponent({
    setup() {
      api = usePolledResource(fetcher);
      return () => h('div');
    },
  });
  const wrapper = mount(Probe, { global: { provide: { [ServicesKey as symbol]: t.services } } });
  return { ...t, wrapper, api: () => api };
}

describe('usePolledResource', () => {
  it('starts loading, then exposes the data', async () => {
    const { api, wrapper } = mountWith(async () => 'value');
    expect(api().loading.value).toBe(true);

    await flushPromises();

    expect(api().data.value).toBe('value');
    expect(api().loading.value).toBe(false);
    expect(api().error.value).toBeNull();
    wrapper.unmount();
  });

  it('refreshes every minute while visible', async () => {
    const fetcher = vi.fn(async () => 1);
    const { world, wrapper } = mountWith(fetcher);
    await flushPromises();

    await world.clock.advance(60_000);

    expect(fetcher).toHaveBeenCalledTimes(2);
    wrapper.unmount();
  });

  it('stops refreshing while document.hidden', async () => {
    const fetcher = vi.fn(async () => 1);
    const { world, wrapper } = mountWith(fetcher);
    await flushPromises();

    setHidden(true);
    await world.clock.advance(10 * 60_000);

    expect(fetcher).toHaveBeenCalledTimes(1);
    wrapper.unmount();
  });

  it('aborts the request when the component goes away (route change)', async () => {
    let seen!: AbortSignal;
    const { wrapper } = mountWith(signal => {
      seen = signal;
      return new Promise(() => undefined);
    });
    await flushPromises();

    wrapper.unmount();

    expect(seen.aborted).toBe(true);
  });

  it('stops refreshing after the component goes away', async () => {
    const fetcher = vi.fn(async () => 1);
    const { world, wrapper } = mountWith(fetcher);
    await flushPromises();

    wrapper.unmount();
    await world.clock.advance(10 * 60_000);

    expect(fetcher).toHaveBeenCalledTimes(1);
  });

  it('keeps old data on a failed refresh and reports the error', async () => {
    const failure = new ApiError({ status: 502, code: 'upstream-unavailable' });
    const fetcher = vi.fn<(s: AbortSignal) => Promise<string>>().mockResolvedValueOnce('old').mockRejectedValueOnce(failure).mockResolvedValue('new');
    const { api, world, wrapper } = mountWith(fetcher);
    await flushPromises();

    await world.clock.advance(60_000);
    expect(api().data.value).toBe('old');
    expect(api().error.value).toBe(failure);

    await world.clock.advance(60_000);
    expect(api().data.value).toBe('new');
    expect(api().error.value).toBeNull();
    wrapper.unmount();
  });

  it('retries once anonymously when the session ended underneath it', async () => {
    const fetcher = vi.fn<(s: AbortSignal) => Promise<string>>().mockRejectedValueOnce(new SessionEndedError()).mockResolvedValue('public');
    const { api, wrapper } = mountWith(fetcher);

    await flushPromises();

    expect(fetcher).toHaveBeenCalledTimes(2);
    expect(api().data.value).toBe('public');
    wrapper.unmount();
  });

  it('restart aborts the old request, clears the old data and loads again', async () => {
    const signals: AbortSignal[] = [];
    let release = (_v: string) => {};
    const fetcher = vi.fn((signal: AbortSignal) => {
      signals.push(signal);
      return signals.length === 1 ? Promise.resolve('first') : new Promise<string>(resolve => (release = resolve));
    });
    const { api, wrapper } = mountWith(fetcher);
    await flushPromises();
    expect(api().data.value).toBe('first');

    api().restart();
    await flush();
    expect(api().data.value).toBeNull();
    expect(api().loading.value).toBe(true);

    api().restart();
    await flush();
    expect(signals[1]!.aborted).toBe(true);

    release('late');
    await flushPromises();
    wrapper.unmount();
  });

  it('ignores a response that arrives after the request was aborted', async () => {
    let release = (_v: string) => {};
    const fetcher = vi.fn(() => new Promise<string>(resolve => (release = resolve)));
    const { api, wrapper } = mountWith(fetcher);
    await flushPromises();
    const stale = release;

    api().restart();
    await flush();
    stale('from the previous region');
    await flushPromises();

    expect(api().data.value).toBeNull();
    wrapper.unmount();
  });
});

describe('StaleBanner', () => {
  it('states the problem and when the data is from', () => {
    const wrapper = mount(StaleBanner, { props: { updatedAt: '2026-11-07T13:53:20.277207+00:00' } });

    expect(wrapper.text()).toContain('Data may be out of date');
    expect(wrapper.text()).toContain('Last updated');
    expect(wrapper.attributes('role')).toBe('status');
  });

  it('copes without a timestamp', () => {
    const wrapper = mount(StaleBanner, { props: { updatedAt: null } });

    expect(wrapper.text()).toBe('Data may be out of date.');
  });
});
