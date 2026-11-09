import type { Services } from './services';

/** Poller chi chay khi co phien (frontend-design §4.5, §5.1). */
export function wireUnreadPolling(services: Services): void {
  const { store, poller } = services;

  store.subscribe(change => {
    if (change.kind === 'signed-in') {
      poller.start();
    } else if (change.kind === 'signed-out') {
      poller.stop();
    } else if (change.kind === 'user-changed') {
      poller.stop();
      poller.start();
    }
  });

  if (store.read() !== null) {
    poller.start();
  }
}
