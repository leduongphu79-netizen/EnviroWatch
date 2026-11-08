import { onScopeDispose, shallowRef } from 'vue';
import { useServices } from '../app/services';

export function useSession() {
  const { store } = useServices();
  const session = shallowRef(store.read());
  const stop = store.subscribe(change => {
    session.value = change.session;
  });
  onScopeDispose(stop);
  return { session };
}
