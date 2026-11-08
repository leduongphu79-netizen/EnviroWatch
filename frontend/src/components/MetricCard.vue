<script setup lang="ts">
import { computed } from 'vue';
import type { CurrentMetric } from '../api/types';
import { readableTextColor, safeColor } from '../data/color';
import { NO_VALUE, formatDateTime } from '../data/format';

const props = defineProps<{ metric: CurrentMetric }>();

const hasReading = computed(() => props.metric.value !== null);
const color = computed(() => safeColor(props.metric.category?.color));
const chipStyle = computed(() => ({ background: color.value, color: readableTextColor(color.value) }));
const recordedAt = computed(() => (props.metric.recordedAt !== null ? formatDateTime(props.metric.recordedAt) : null));
</script>

<template>
  <article class="card" :style="{ '--level': color }">
    <h3 class="name">{{ metric.label }}</h3>
    <p class="value">
      {{ hasReading ? metric.display : NO_VALUE }}<span v-if="hasReading && metric.unit !== ''" class="unit">{{ metric.unit }}</span>
    </p>
    <p class="meta">
      <span class="chip" :style="chipStyle">{{ metric.category?.label ?? 'No data' }}</span>
      <span v-if="metric.stale === true" class="stale">Out of date</span>
    </p>
    <p v-if="hasReading" class="source">{{ metric.source }}<template v-if="recordedAt"> · {{ recordedAt }}</template></p>
  </article>
</template>

<style scoped>
.card {
  padding: 11px 13px 9px;
  background: var(--card);
  border: 1px solid var(--line);
  border-left: 5px solid var(--level);
  border-radius: var(--radius);
}

.name {
  margin: 0;
  font-size: 12px;
  font-weight: 400;
  color: var(--muted);
}

.value {
  margin: 2px 0;
  font-size: 26px;
  font-weight: 650;
}

.unit {
  margin-left: 3px;
  font-size: 12px;
  font-weight: 500;
  color: var(--muted);
}

.meta {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
  align-items: center;
  margin: 0;
}

.chip {
  padding: 1px 7px;
  font-size: 11px;
  font-weight: 650;
  border-radius: 4px;
}

.stale {
  font-size: 11px;
  font-weight: 650;
  color: var(--warn-ink);
}

.source {
  margin: 4px 0 0;
  font-size: 11px;
  color: var(--muted);
}
</style>
