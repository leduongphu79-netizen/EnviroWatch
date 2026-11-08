import { onBeforeUnmount, onMounted, ref, shallowRef } from 'vue';
import { useServices } from '../app/services';
import { SessionEndedError } from '../auth/refresh';
import { VisiblePoller, documentVisibility } from '../data/visiblePoller';

/** Du lieu tu dong lam moi khi tab hien va thanh phan con song. Huy request khi roi man hinh. */
export function usePolledResource<T>(fetcher: (signal: AbortSignal) => Promise<T>) {
  const { clock } = useServices();
  const data = shallowRef<T | null>(null);
  const error = shallowRef<unknown>(null);
  const loading = ref(true);

  async function fetchOnce(signal: AbortSignal): Promise<T> {
    try {
      return await fetcher(signal);
    } catch (failure) {
      // Du lieu cong khai: phien vua het thi goi lai se la an danh, nguoi dung van thay trang.
      if (failure instanceof SessionEndedError && !signal.aborted) {
        return fetcher(signal);
      }

      throw failure;
    }
  }

  const poller = new VisiblePoller(
    async signal => {
      const result = await fetchOnce(signal);
      if (!signal.aborted) {
        data.value = result;
        error.value = null;
        loading.value = false;
      }
    },
    {
      clock,
      visibility: documentVisibility(document),
      onError(failure) {
        // Giu du lieu cu tren man hinh; loi chi la bao hieu.
        error.value = failure;
        loading.value = false;
      },
    },
  );

  onMounted(() => poller.start());
  onBeforeUnmount(() => poller.stop());

  /** Khi tham so doi (vung khac): huy request cu, xoa du lieu cu. */
  function restart(): void {
    poller.stop();
    data.value = null;
    error.value = null;
    loading.value = true;
    poller.start();
  }

  return { data, error, loading, restart, stop: () => poller.stop() };
}
