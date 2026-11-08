<script setup lang="ts">
import { computed } from 'vue';
import type { MapEntry } from '../api/types';
import { readableTextColor, safeColor } from '../data/color';
import { NO_VALUE, formatActiveAlerts } from '../data/format';
import { rankEntries } from '../data/ranking';

const props = defineProps<{ entries: readonly MapEntry[] }>();
defineEmits<{ showOnMap: [slug: string] }>();

const ranking = computed(() => rankEntries(props.entries));
const rows = computed(() => [
  ...ranking.value.ranked.map((entry, index) => ({ entry, rank: String(index + 1) })),
  ...ranking.value.unranked.map(entry => ({ entry, rank: NO_VALUE })),
]);

function chipStyle(entry: MapEntry) {
  const background = safeColor(entry.category.color);
  return { background, color: readableTextColor(background) };
}
</script>

<template>
  <table class="ranking">
    <caption>Regions ranked by air quality, most polluted first</caption>
    <thead>
      <tr>
        <th scope="col">#</th>
        <th scope="col">Region</th>
        <th scope="col">AQI</th>
        <th scope="col">Level</th>
        <th scope="col">Active alerts</th>
        <th scope="col"><span class="sr-only">Map</span></th>
      </tr>
    </thead>
    <tbody>
      <tr v-for="{ entry, rank } in rows" :key="entry.slug">
        <td>{{ rank }}</td>
        <th scope="row">
          <RouterLink :to="{ name: 'region', params: { slug: entry.slug } }">{{ entry.name }}</RouterLink>
          <span class="country">{{ entry.country }}</span>
        </th>
        <td>{{ entry.aqi === null ? NO_VALUE : Math.round(entry.aqi) }}</td>
        <td><span class="chip" :style="chipStyle(entry)">{{ entry.category.label }}</span></td>
        <td>{{ formatActiveAlerts(entry.activeAlerts) }}</td>
        <td>
          <button type="button" class="show-on-map" :aria-label="`Show ${entry.name} on the map`" @click="$emit('showOnMap', entry.slug)">Show</button>
        </td>
      </tr>
    </tbody>
  </table>
</template>

<style scoped>
.ranking {
  width: 100%;
  font-size: 13px;
  border-collapse: collapse;
}

caption {
  padding: 4px 0 8px;
  font-size: 12px;
  color: var(--muted);
  text-align: left;
}

th,
td {
  padding: 6px 4px;
  text-align: left;
  border-bottom: 1px solid var(--line);
}

thead th {
  font-size: 11px;
  color: var(--muted);
}

tbody th {
  font-weight: 400;
}

.country {
  display: block;
  font-size: 11px;
  color: var(--muted);
}

.chip {
  display: inline-block;
  padding: 1px 6px;
  font-size: 11px;
  font-weight: 650;
  border-radius: 4px;
}

.show-on-map {
  min-width: 24px;
  min-height: 24px;
  font: inherit;
  cursor: pointer;
  background: var(--card);
  border: 1px solid var(--line);
  border-radius: 4px;
}
</style>
