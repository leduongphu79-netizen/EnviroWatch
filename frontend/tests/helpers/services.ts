// Dich vu that tren the gioi gia, cho test thanh phan.
import { buildServices, type Services } from '../../src/app/services';
import { WebLocksProvider } from '../../src/auth/locks';
import type { Transport } from '../../src/auth/refresh';
import { sessionFromTokens } from '../../src/auth/session';
import { WebLocksLeader } from '../../src/notifications/leader';
import { FakeBroadcastHub, FakeVisibility } from '../fakes';
import { World } from '../fakes/world';

export type Handler = (path: string, init: RequestInit) => Response | Promise<Response>;

export interface Call {
  path: string;
  init: RequestInit;
}

export function jsonResponse(body: unknown, status = 200, headers: Record<string, string> = {}): Response {
  return new Response(body === null ? null : JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json', ...headers } });
}

export interface TestServices {
  world: World;
  services: Services;
  calls: Call[];
  setHandler(handler: Handler): void;
  signIn(role?: 'user' | 'developer' | 'admin'): void;
  visibility: FakeVisibility;
  hub: FakeBroadcastHub;
}

export function makeServices(initial: Handler = () => jsonResponse({}), sharedHub?: FakeBroadcastHub): TestServices {
  const world = new World();
  const tab = world.storage.tab();
  const calls: Call[] = [];
  const visibility = new FakeVisibility();
  const hub = sharedHub ?? new FakeBroadcastHub();
  let handler = initial;

  const transport: Transport = async (path, init) => {
    if (path.endsWith('/auth/refresh') || path.endsWith('/auth/logout')) {
      return world.identity.transport(path, init);
    }

    calls.push({ path, init });
    if (init.signal?.aborted) {
      throw new DOMException('Aborted', 'AbortError');
    }

    return handler(path, init);
  };

  const services = buildServices({
    transport,
    clock: world.clock,
    locks: new WebLocksProvider(world.lockManager.manager, world.clock),
    storage: tab,
    listenStorage: tab.listen,
    visibility,
    leader: new WebLocksLeader(world.lockManager.manager),
    createChannel: name => hub.channel(name),
    random: () => 0,
  });

  return {
    world,
    services,
    calls,
    visibility,
    hub,
    setHandler(next) {
      handler = next;
    },
    signIn(role = 'user') {
      const tokens = world.identity.login();
      services.store.write(sessionFromTokens({ ...tokens, user: { ...tokens.user, role } }, world.clock.now()));
    },
  };
}
