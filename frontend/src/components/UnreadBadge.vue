<script setup lang="ts">
import { computed } from 'vue';
import { useUnread } from '../composables/useUnread';
import { badgeLabel, badgeText } from '../notifications/unreadTracker';

const { state, announcement } = useUnread();

const visible = computed(() => state.value.unread > 0 || state.value.capped);
const text = computed(() => badgeText(state.value));
const label = computed(() => badgeLabel(state.value));
</script>

<template>
  <RouterLink :to="{ name: 'notifications' }" class="inbox-link">
    Notifications
    <span v-if="visible" class="badge" role="img" :aria-label="label">{{ text }}</span>
  </RouterLink>
  <span class="sr-only" aria-live="polite">{{ announcement }}</span>
</template>

<style scoped>
.badge {
  display: inline-block;
  min-width: 18px;
  padding: 0 5px;
  margin-left: 4px;
  font-size: 11px;
  font-weight: 700;
  line-height: 18px;
  color: #000;
  text-align: center;
  background: #ffd54f;
  border-radius: 9px;
}
</style>
