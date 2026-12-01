<script setup lang="ts">
import { inject } from 'vue';
import { useRouter } from 'vue-router';
import { useServices } from './app/services';
import { SessionNoticeKey } from './app/sessionNotice';
import DataAttribution from './components/DataAttribution.vue';
import UnreadBadge from './components/UnreadBadge.vue';
import { useSession } from './composables/useSession';

const { coordinator } = useServices();
const { session } = useSession();
const router = useRouter();
const notice = inject(SessionNoticeKey, null);

function skipToContent(): void {
  document.getElementById('main')?.focus();
}

async function signOut(): Promise<void> {
  await coordinator.logout();
  await router.push({ name: 'map' });
}
</script>

<template>
  <a class="skip-link" href="#main" @click.prevent="skipToContent">Skip to content</a>
  <header class="site-header">
    <RouterLink class="brand" :to="{ name: 'map' }">EnviroWatch</RouterLink>
    <nav aria-label="Main">
      <RouterLink :to="{ name: 'map' }">Map</RouterLink>
      <template v-if="session">
        <RouterLink :to="{ name: 'subscriptions' }">Subscriptions</RouterLink>
        <UnreadBadge />
        <RouterLink :to="{ name: 'account' }">Account</RouterLink>
        <RouterLink v-if="session.user.role === 'admin'" :to="{ name: 'admin-users' }">Admin</RouterLink>
        <span class="who">{{ session.user.displayName }}</span>
        <button type="button" class="link-button" @click="signOut">Sign out</button>
      </template>
      <template v-else>
        <RouterLink :to="{ name: 'login' }">Sign in</RouterLink>
        <RouterLink :to="{ name: 'register' }">Register</RouterLink>
      </template>
    </nav>
  </header>
  <p v-if="notice" class="banner banner-warn" role="status">
    Your session has ended. <RouterLink :to="{ name: 'login' }">Sign in again</RouterLink> to continue.
  </p>
  <main id="main" tabindex="-1">
    <RouterView />
  </main>
  <DataAttribution />
</template>
