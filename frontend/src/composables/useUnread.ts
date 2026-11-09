import { onScopeDispose, ref, shallowRef } from 'vue';
import { useServices } from '../app/services';
import { badgeLabel } from '../notifications/unreadTracker';

export function useUnread() {
  const { unread } = useServices();
  const state = shallowRef(unread.current);
  /** Chi doi khi so TANG: giam hay giu nguyen thi trinh doc man hinh khong phai noi gi. */
  const announcement = ref('');

  onScopeDispose(
    unread.subscribe(change => {
      state.value = change.state;
      if (change.increased) {
        announcement.value = badgeLabel(change.state);
      }
    }),
  );

  return { state, announcement };
}
