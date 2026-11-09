<script setup lang="ts">
import { computed, nextTick, onMounted, watch } from 'vue';
import type { NotificationItem } from '../api/types';
import { focusMainHeading } from '../app/routeAnnouncer';
import { useServices } from '../app/services';
import FeedbackBlock from '../components/FeedbackBlock.vue';
import { useFeedback } from '../composables/useFeedback';
import { useInbox } from '../composables/useInbox';
import { formatDateTime } from '../data/format';

const { clock } = useServices();
const feedback = useFeedback(clock);
const { items, nextCursor, unreadOnly, loading, loadingMore, newCount, loadFirst, loadMore, markRead, markAllRead } = useInbox(
  (error, source) => feedback.report(error, source),
  source => feedback.resolve(source),
);

onMounted(() => void loadFirst());
watch(unreadOnly, () => void loadFirst());

const busy = computed(() => loading.value || loadingMore.value);
const newLabel = computed(() => `${newCount.value} new notification${newCount.value === 1 ? '' : 's'} — Refresh`);

async function showNew(): Promise<void> {
  await loadFirst();
  // Nut vua bien mat: dua focus ve dau trang thay vi de roi ve body.
  await nextTick();
  focusMainHeading();
}

function severityLabel(item: NotificationItem): string {
  return item.severity === 'critical' ? 'Critical' : 'Warning';
}
</script>

<template>
  <h1>Notifications</h1>
  <FeedbackBlock :problem="feedback.problem.value" :notice="feedback.notice.value" :remaining="feedback.remaining.value" />

  <div class="toolbar">
    <label><input v-model="unreadOnly" type="checkbox" /> Unread only</label>
    <button type="button" class="button button-quiet" :disabled="items.length === 0 || feedback.blocked.value" @click="markAllRead">Mark all as read</button>
  </div>

  <div class="new-items" aria-live="polite">
    <button v-if="newCount > 0" type="button" class="button" @click="showNew">{{ newLabel }}</button>
  </div>

  <p v-if="loading" class="muted" role="status">Loading…</p>
  <p v-else-if="items.length === 0" class="muted">No notifications.</p>

  <ul class="inbox">
    <li v-for="item in items" :key="item.id" :class="{ unread: item.readAt === null }">
      <article>
        <h2 class="title">{{ item.title }}</h2>
        <p class="meta">
          <span class="severity" :class="item.severity">{{ severityLabel(item) }}</span>
          {{ item.region.name }}, {{ item.region.country }} · {{ formatDateTime(item.createdAt) }}
          <span v-if="item.readAt === null" class="state">Unread</span>
        </p>
        <p class="body">{{ item.body }}</p>
        <button v-if="item.readAt === null" type="button" class="button button-quiet" :disabled="feedback.blocked.value" @click="markRead(item)">Mark as read</button>
      </article>
    </li>
  </ul>

  <button v-if="nextCursor !== null" type="button" class="button button-quiet" :disabled="busy || feedback.blocked.value" :aria-busy="busy" @click="loadMore">Load more</button>
</template>

<style scoped>
.toolbar {
  display: flex;
  flex-wrap: wrap;
  gap: 12px;
  align-items: center;
  justify-content: space-between;
  margin-bottom: 12px;
}

.new-items {
  margin-bottom: 12px;
}

.inbox {
  margin: 0 0 12px;
  padding: 0;
  list-style: none;
}

.inbox li {
  margin-bottom: 10px;
  padding: 12px;
  background: var(--card);
  border: 1px solid var(--line);
  border-left: 4px solid var(--line);
  border-radius: var(--radius);
}

.inbox li.unread {
  border-left-color: var(--brand);
}

.title {
  margin: 0 0 4px;
  font-size: 15px;
  letter-spacing: 0;
  color: var(--ink);
  text-transform: none;
}

.meta {
  margin: 0 0 6px;
  font-size: 12px;
  color: var(--muted);
}

.severity {
  font-weight: 700;
}

.severity.critical {
  color: var(--error);
}

.state {
  margin-left: 6px;
  font-weight: 700;
  color: var(--brand);
}

.body {
  margin: 0 0 8px;
  white-space: pre-wrap;
}
</style>
