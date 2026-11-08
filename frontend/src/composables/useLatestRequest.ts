import { onBeforeUnmount, ref, shallowRef } from 'vue';

/** Moi lan chay huy lan truoc; phan hoi cu khong bao gio ghi de len phan hoi moi. */
export function useLatestRequest<Args extends unknown[], T>(fetcher: (signal: AbortSignal, ...args: Args) => Promise<T>) {
  const data = shallowRef<T | null>(null);
  const error = shallowRef<unknown>(null);
  const loading = ref(false);
  let current: AbortController | null = null;

  async function run(...args: Args): Promise<void> {
    current?.abort();
    const controller = new AbortController();
    current = controller;
    loading.value = true;
    error.value = null;

    try {
      const result = await fetcher(controller.signal, ...args);
      if (!controller.signal.aborted) {
        data.value = result;
      }
    } catch (failure) {
      if (!controller.signal.aborted) {
        data.value = null;
        error.value = failure;
      }
    } finally {
      if (!controller.signal.aborted) {
        loading.value = false;
      }
    }
  }

  onBeforeUnmount(() => current?.abort());
  return { data, error, loading, run };
}
