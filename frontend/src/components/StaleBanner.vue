<script setup lang="ts">
import { computed } from 'vue';
import { formatDateTime } from '../data/format';

const props = defineProps<{ updatedAt: string | null }>();
const when = computed(() => (props.updatedAt !== null ? formatDateTime(props.updatedAt) : null));
</script>

<template>
  <p class="banner banner-warn stale-banner" role="status">
    Data may be out of date.
    <template v-if="when">Last updated {{ when }}.</template>
  </p>
</template>

<style scoped>
.stale-banner {
  margin-bottom: 14px;
  padding: 8px 12px;
  border-radius: 6px;
}
</style>
