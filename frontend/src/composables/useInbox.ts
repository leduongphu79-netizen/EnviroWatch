import { onBeforeUnmount, onScopeDispose, ref, shallowRef } from 'vue';
import { ApiError } from '../api/problem';
import type { NotificationItem } from '../api/types';
import { useServices } from '../app/services';

export const PAGE_SIZE = 20;

const isCode = (error: unknown, code: string) => error instanceof ApiError && error.code === code;

/** Nguon loi cua viec tai danh sach (trang dau va "Load more"); loi cua thao tac khong mang nguon. */
export const INBOX_LIST = 'inbox-list';

export function useInbox(onFailure: (error: unknown, source?: string) => void, onLoaded: (source: string) => void = () => undefined) {
  const { notifications, unread, poller } = useServices();
  const items = shallowRef<NotificationItem[]>([]);
  const nextCursor = ref<string | null>(null);
  const unreadOnly = ref(false);
  const loading = ref(false);
  const loadingMore = ref(false);
  /** So thong bao moi ke tu lan tai danh sach gan nhat. Danh sach chi lam moi khi nguoi dung bam. */
  const newCount = ref(0);
  let lastUnread = unread.current.unread;
  let controller: AbortController | null = null;

  function freshSignal(): AbortSignal {
    controller?.abort();
    controller = new AbortController();
    return controller.signal;
  }

  async function loadFirst(): Promise<void> {
    const signal = freshSignal();
    loading.value = true;
    try {
      // Song song, va lam moc: neu cho lan tham do dau, thong bao den trong khoang do se nam luon trong moc (frontend-design §17.5).
      // Khong co so thi van hien danh sach; lan tham do dau se lam moc nhu truoc.
      const [page, count] = await Promise.all([notifications.list({ limit: PAGE_SIZE, unreadOnly: unreadOnly.value }, signal), notifications.unreadCount(signal).catch(() => null)]);
      if (!signal.aborted) {
        items.value = page.items;
        nextCursor.value = page.nextCursor;
        if (count !== null) {
          poller.applyBaseline(count);
        }

        newCount.value = 0;
        onLoaded(INBOX_LIST);
      }
    } catch (error) {
      if (!signal.aborted) {
        onFailure(error, INBOX_LIST);
      }
    } finally {
      if (!signal.aborted) {
        loading.value = false;
      }
    }
  }

  async function loadMore(): Promise<void> {
    // Dang tai lai thi bo qua: freshSignal() ben duoi se huy lan tai do, danh sach cu o lai va `loading` khong bao gio ha (frontend-design §17.7).
    if (nextCursor.value === null || loadingMore.value || loading.value) {
      return;
    }

    const signal = freshSignal();
    loadingMore.value = true;
    try {
      const page = await notifications.list({ limit: PAGE_SIZE, unreadOnly: unreadOnly.value, cursor: nextCursor.value }, signal);
      if (!signal.aborted) {
        items.value = [...items.value, ...page.items];
        nextCursor.value = page.nextCursor;
        onLoaded(INBOX_LIST);
      }
    } catch (error) {
      if (signal.aborted) {
        return;
      }

      if (isCode(error, 'invalid-cursor')) {
        await loadFirst();
      } else {
        onFailure(error, INBOX_LIST);
      }
    } finally {
      loadingMore.value = false;
    }
  }

  async function markRead(item: NotificationItem): Promise<void> {
    try {
      const updated = await notifications.markRead(item.id);
      items.value = items.value.map(existing => (existing.id === updated.id ? updated : existing));
      if (item.readAt === null) {
        poller.decreaseLocally(1);
      }
    } catch (error) {
      if (isCode(error, 'notification-not-found')) {
        await loadFirst();
      } else {
        onFailure(error);
      }
    }
  }

  /** Moc la thong bao moi nhat DANG HIEN THI: thong bao den sau, nguoi dung chua thay, khong bi danh dau nham. */
  async function markAllRead(): Promise<void> {
    const newest = items.value[0];
    if (newest === undefined) {
      return;
    }

    try {
      const result = await notifications.markAllRead(newest.id);
      poller.decreaseLocally(result.marked);
      await loadFirst();
    } catch (error) {
      if (isCode(error, 'notification-not-found')) {
        await loadFirst();
      } else {
        onFailure(error);
      }
    }
  }

  onScopeDispose(
    unread.subscribe(change => {
      if (change.increased) {
        // Khi cham tran so that khong doi, nhung van co it nhat mot thong bao moi.
        newCount.value += Math.max(1, change.state.unread - lastUnread);
      }

      lastUnread = change.state.unread;
    }),
  );

  onBeforeUnmount(() => controller?.abort());

  return { items, nextCursor, unreadOnly, loading, loadingMore, newCount, loadFirst, loadMore, markRead, markAllRead };
}
