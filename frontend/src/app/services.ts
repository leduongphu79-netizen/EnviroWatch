// Noi duy nhat lap rap cac doi tuong loi. Test goi buildServices voi bo gia.
import { inject, type InjectionKey } from 'vue';
import { ApiClient, createTransport } from '../api/client';
import { EnvironmentalApi } from '../api/environmental';
import { IdentityApi } from '../api/identity';
import { NotificationsApi } from '../api/notifications';
import { ApiError } from '../api/problem';
import type { LoginRequest } from '../api/types';
import { systemClock, type Clock } from '../auth/clock';
import { chooseLockProvider, type LockManagerLike, type LockProvider } from '../auth/locks';
import { RefreshCoordinator, type Transport } from '../auth/refresh';
import { SessionStore, UserScope, isTokenResponse, sessionFromTokens, type StorageChange, type StorageLike } from '../auth/session';
import { Catalog } from '../data/catalog';
import { documentVisibility, type VisibilitySource } from '../data/visiblePoller';
import { LeaseLeader, WebLocksLeader, type LeaderLock } from '../notifications/leader';
import { UnreadPoller, type ChannelLike } from '../notifications/unreadPoller';
import { UnreadTracker } from '../notifications/unreadTracker';
import { RateLimitBlocks } from '../ratelimit/blocks';

export interface Services {
  clock: Clock;
  store: SessionStore;
  coordinator: RefreshCoordinator;
  blocks: RateLimitBlocks;
  client: ApiClient;
  userScope: UserScope;
  identity: IdentityApi;
  environmental: EnvironmentalApi;
  catalog: Catalog;
  notifications: NotificationsApi;
  unread: UnreadTracker;
  poller: UnreadPoller;
  signIn(body: LoginRequest): Promise<void>;
  /** Router dang ky sau khi tao, vi client phai co truoc router. */
  setSessionEndedHandler(handler: () => void): void;
}

export interface ServiceDeps {
  transport: Transport;
  clock: Clock;
  locks: LockProvider;
  storage: StorageLike | null;
  listenStorage?: (fn: (change: StorageChange) => void) => () => void;
  visibility: VisibilitySource;
  leader: LeaderLock;
  createChannel: (name: string) => ChannelLike | null;
  random?: () => number;
}

export function buildServices(deps: ServiceDeps): Services {
  const store = new SessionStore({ storage: deps.storage, ...(deps.listenStorage ? { listenStorage: deps.listenStorage } : {}) });
  const coordinator = new RefreshCoordinator({ store, locks: deps.locks, transport: deps.transport, clock: deps.clock });
  const blocks = new RateLimitBlocks(deps.storage, deps.clock);
  const userScope = new UserScope(store);
  userScope.register(() => blocks.clearUserScopes());

  let sessionEnded: () => void = () => undefined;
  const client = new ApiClient({
    transport: deps.transport,
    store,
    coordinator,
    blocks,
    clock: deps.clock,
    onSessionEnded: () => sessionEnded(),
  });

  const identity = new IdentityApi(client);
  const environmental = new EnvironmentalApi(client);
  const notifications = new NotificationsApi(client);
  const unread = new UnreadTracker();
  const poller = new UnreadPoller({
    fetchCount: signal => notifications.unreadCount(signal),
    tracker: unread,
    clock: deps.clock,
    visibility: deps.visibility,
    leader: deps.leader,
    createChannel: deps.createChannel,
    storage: deps.storage,
    blocks,
    userId: () => store.read()?.user.id ?? null,
    ...(deps.random ? { random: deps.random } : {}),
  });
  userScope.register(() => {
    unread.reset();
    poller.forgetLastPoll();
  });

  return {
    clock: deps.clock,
    store,
    coordinator,
    blocks,
    client,
    userScope,
    identity,
    environmental,
    catalog: new Catalog(environmental, identity),
    notifications,
    unread,
    poller,
    async signIn(body) {
      const tokens = await identity.login(body);
      if (!isTokenResponse(tokens)) {
        throw new ApiError({ status: 0, code: 'unknown' });
      }

      store.write(sessionFromTokens(tokens, deps.clock.now()));
    },
    setSessionEndedHandler(handler) {
      sessionEnded = handler;
    },
  };
}

function browserStorage(): StorageLike | null {
  try {
    return window.localStorage;
  } catch {
    return null;
  }
}

export function createBrowserServices(baseUrl: string): Services {
  const storage = browserStorage();
  // crypto.randomUUID chi co trong secure context, dung la luc phuong an lease duoc dung.
  const tabId = `${Date.now().toString(36)}-${Math.random().toString(36).slice(2)}`;
  const manager = (navigator as unknown as { locks?: LockManagerLike }).locks;

  return buildServices({
    transport: createTransport({ baseUrl }),
    clock: systemClock,
    locks: chooseLockProvider({ manager, storage: storage ?? noStorage, clock: systemClock, tabId }),
    visibility: documentVisibility(document),
    leader: manager !== undefined ? new WebLocksLeader(manager) : new LeaseLeader({ storage: storage ?? noStorage, clock: systemClock, tabId }),
    createChannel: name => (typeof BroadcastChannel !== 'undefined' ? (new BroadcastChannel(name) as unknown as ChannelLike) : null),
    storage,
    listenStorage: fn => {
      const listener = (event: StorageEvent) => fn({ key: event.key, newValue: event.newValue });
      window.addEventListener('storage', listener);
      return () => window.removeEventListener('storage', listener);
    },
  });
}

const noStorageData = new Map<string, string>();
/** Khong co localStorage thi chi con mot tab, lease trong bo nho van dung. */
const noStorage: StorageLike = {
  getItem: key => noStorageData.get(key) ?? null,
  setItem: (key, value) => {
    noStorageData.set(key, value);
  },
  removeItem: key => {
    noStorageData.delete(key);
  },
};

export const ServicesKey: InjectionKey<Services> = Symbol('services');

export function useServices(): Services {
  const services = inject(ServicesKey);
  if (services === undefined) {
    throw new Error('Services were not provided');
  }

  return services;
}
