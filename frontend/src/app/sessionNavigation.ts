// Noi su kien phien voi dieu huong (frontend-design §4.4, §4.5).
import { shallowRef, type ShallowRef } from 'vue';
import type { Router } from 'vue-router';
import type { Services } from './services';

export interface SessionNavigation {
  /** Phien vua ket thuc khi nguoi dung dang o trang cong khai: chi bao, khong day ho khoi trang. */
  notice: ShallowRef<boolean>;
}

function needsSignIn(router: Router): boolean {
  const { meta } = router.currentRoute.value;
  return meta.requiresAuth === true || meta.roles !== undefined;
}

export function wireSessionNavigation(services: Services, router: Router, reload: () => void): SessionNavigation {
  const notice = shallowRef(false);

  services.setSessionEndedHandler(() => {
    if (needsSignIn(router)) {
      void router.replace({ name: 'session-ended', query: { redirect: router.currentRoute.value.fullPath } });
    } else {
      notice.value = true;
    }
  });

  services.store.subscribe(change => {
    if (change.session !== null) {
      notice.value = false;
    }

    if (change.origin !== 'remote') {
      return;
    }

    if (change.kind === 'user-changed') {
      // Nguoi khac vua dang nhap o tab kia: tai lai de khong con gi cua nguoi truoc tren man hinh.
      reload();
    } else if (change.kind === 'signed-out' && needsSignIn(router)) {
      void router.replace({ name: 'login', query: { redirect: router.currentRoute.value.fullPath } });
    }
  });

  return { notice };
}
