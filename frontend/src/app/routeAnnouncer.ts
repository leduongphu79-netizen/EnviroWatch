// Doi route trong SPA khong tu bao cho trinh doc man hinh: dat title va chuyen focus toi <h1> (frontend-design §3.6).
import { nextTick } from 'vue';
import type { Router } from 'vue-router';

const APP_NAME = 'EnviroWatch';

export function setPageTitle(title: string | undefined): void {
  document.title = title === undefined || title === '' ? APP_NAME : `${title} · ${APP_NAME}`;
}

export function focusMainHeading(): void {
  const heading = document.querySelector<HTMLElement>('main h1');
  if (heading !== null) {
    heading.setAttribute('tabindex', '-1');
    heading.focus();
  }
}

export function installRouteAnnouncer(router: Router): void {
  let first = true;
  router.afterEach((to, from, failure) => {
    if (failure) {
      return;
    }

    setPageTitle(to.meta.title);

    // Lan tai dau trinh duyet da doc trang tu dau; chi doi query thi van la trang cu.
    if (first) {
      first = false;
      return;
    }

    if (to.path !== from.path) {
      void nextTick(focusMainHeading);
    }
  });
}
