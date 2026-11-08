<script setup lang="ts">
import { computed } from 'vue';
import { useRoute } from 'vue-router';
import { safeRedirect } from '../auth/redirect';

const route = useRoute();
const signInTarget = computed(() => {
  const raw = route.query['redirect'];
  const redirect = safeRedirect(typeof raw === 'string' ? raw : null);
  return { name: 'login', ...(redirect !== null ? { query: { redirect } } : {}) };
});
</script>

<template>
  <h1>Session ended</h1>
  <p>Your session has ended. Please sign in again.</p>
  <p><RouterLink :to="signInTarget">Sign in</RouterLink></p>
</template>
