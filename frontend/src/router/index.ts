import { createRouter, type RouteRecordRaw, type Router, type RouterHistory } from 'vue-router';
import type { Role } from '../api/types';
import ErrorView from '../views/ErrorView.vue';
import ForbiddenView from '../views/ForbiddenView.vue';
import NotFoundView from '../views/NotFoundView.vue';
import SessionEndedView from '../views/SessionEndedView.vue';
import { decideNavigation, type GuardSession } from './guards';

declare module 'vue-router' {
  interface RouteMeta {
    requiresAuth?: boolean;
    roles?: Role[];
    title?: string;
  }
}

export const appRoutes: RouteRecordRaw[] = [
  { path: '/', name: 'map', component: () => import('../views/MapView.vue'), meta: { title: 'Air quality map' } },
  { path: '/regions/:slug', name: 'region', component: () => import('../views/RegionView.vue'), props: true, meta: { title: 'Region' } },
  { path: '/login', name: 'login', component: () => import('../views/LoginView.vue'), meta: { title: 'Sign in' } },
  { path: '/register', name: 'register', component: () => import('../views/RegisterView.vue'), meta: { title: 'Register' } },
  { path: '/subscriptions', name: 'subscriptions', component: () => import('../views/SubscriptionsView.vue'), meta: { title: 'Alert subscriptions', requiresAuth: true } },
  { path: '/notifications', name: 'notifications', component: () => import('../views/NotificationsView.vue'), meta: { title: 'Notifications', requiresAuth: true } },
  { path: '/account', name: 'account', component: () => import('../views/AccountView.vue'), meta: { title: 'Account', requiresAuth: true } },
  { path: '/admin/users', name: 'admin-users', component: () => import('../views/AdminUsersView.vue'), meta: { title: 'User administration', requiresAuth: true, roles: ['admin'] } },
  { path: '/forbidden', name: 'forbidden', component: ForbiddenView, meta: { title: 'Not allowed' } },
  { path: '/session-ended', name: 'session-ended', component: SessionEndedView, meta: { title: 'Session ended' } },
  { path: '/error', name: 'error', component: ErrorView, meta: { title: 'Something went wrong' } },
  { path: '/:pathMatch(.*)*', name: 'not-found', component: NotFoundView, meta: { title: 'Page not found' } },
];

export function createAppRouter(history: RouterHistory, getSession: () => GuardSession | null, routes: RouteRecordRaw[] = appRoutes): Router {
  const router = createRouter({ history, routes });
  router.beforeEach(to => decideNavigation(to, getSession()));
  // Mat mang luc tai chunk cua mot route: dung o trang loi thay vi man hinh trang.
  router.onError(() => {
    void router.replace({ name: 'error' });
  });
  return router;
}
