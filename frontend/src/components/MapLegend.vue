<script setup lang="ts">
import type { MetricBand } from '../api/types';
import { safeColor } from '../data/color';

defineProps<{ bands: readonly MetricBand[] }>();
</script>

<template>
  <section class="legend" aria-label="Air quality levels">
    <h2>AQI levels</h2>
    <ul>
      <li v-for="band in bands" :key="band.label">
        <span class="swatch" :style="{ background: safeColor(band.color) }"></span>
        {{ band.label }}<span class="range">{{ band.upTo === null ? '' : ` up to ${band.upTo}` }}</span>
      </li>
    </ul>
  </section>
</template>

<style scoped>
ul {
  display: flex;
  flex-wrap: wrap;
  gap: 4px 14px;
  margin: 0;
  padding: 0;
  font-size: 12px;
  list-style: none;
}

.swatch {
  display: inline-block;
  width: 12px;
  height: 12px;
  margin-right: 4px;
  vertical-align: -2px;
  border-radius: 3px;
}

.range {
  color: var(--muted);
}
</style>
