import type { RouteLocationRaw, RouteMeta } from 'vue-router';
import type { Role } from '../api/types';

export interface GuardSession {
  user: { role: Role };
}

/** Chi de an hien giao dien; server moi la ben quyet dinh (frontend-design §4.1). */
export function decideNavigation(to: { fullPath: string; meta: RouteMeta }, session: GuardSession | null): true | RouteLocationRaw {
  const { requiresAuth, roles } = to.meta;
  if ((requiresAuth === true || roles !== undefined) && session === null) {
    return { name: 'login', query: { redirect: to.fullPath } };
  }

  if (roles !== undefined && (session === null || !roles.includes(session.user.role))) {
    return { name: 'forbidden' };
  }

  return true;
}
