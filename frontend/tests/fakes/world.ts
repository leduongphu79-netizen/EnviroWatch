// Dung nhieu "tab" tren cung mot the gioi gia.
import { LeaseLockProvider, WebLocksProvider, type LockProvider } from '../../src/auth/locks';
import { RefreshCoordinator } from '../../src/auth/refresh';
import { SessionStore, sessionFromTokens, type Session } from '../../src/auth/session';
import type { TokenResponse } from '../../src/api/types';
import { FakeClock, FakeIdentity, FakeLockManager, FakeStorage } from './index';

export type LockKind = 'web-locks' | 'lease';

export interface Tab {
  store: SessionStore;
  locks: LockProvider;
  coordinator: RefreshCoordinator;
}

export class World {
  readonly clock = new FakeClock();
  readonly storage = new FakeStorage();
  readonly lockManager = new FakeLockManager();
  readonly identity = new FakeIdentity();
  private tabCount = 0;

  constructor(readonly lockKind: LockKind = 'web-locks') {}

  openTab(): Tab {
    const storage = this.storage.tab();
    const store = new SessionStore({ storage, listenStorage: storage.listen });
    const tabId = `tab-${++this.tabCount}`;
    const locks: LockProvider =
      this.lockKind === 'web-locks'
        ? new WebLocksProvider(this.lockManager.manager, this.clock)
        : new LeaseLockProvider({ storage, clock: this.clock, tabId, random: () => 0.5 });
    const coordinator = new RefreshCoordinator({ store, locks, transport: this.identity.transport, clock: this.clock });
    return { store, locks, coordinator };
  }

  /** Dang nhap va luu phien nhu luong login that. */
  signIn(tab: Tab, tokens: TokenResponse = this.identity.login()): Session {
    const session = sessionFromTokens(tokens, this.clock.now());
    tab.store.write(session);
    return session;
  }
}
