<script setup lang="ts">
import { computed, defineAsyncComponent, onMounted, ref, shallowRef } from 'vue';
import { useRouter } from 'vue-router';
import { ApiError } from '../api/problem';
import type { FiresResponse, MetricBand } from '../api/types';
import { useServices } from '../app/services';
import MapLegend from '../components/MapLegend.vue';
import ProblemMessage from '../components/ProblemMessage.vue';
import RankingList from '../components/RankingList.vue';
import { usePolledResource } from '../composables/usePolledResource';

// Chunk rieng: danh sach xep hang van dung duoc khi Leaflet chua tai xong hoac tai loi.
const RegionMap = defineAsyncComponent(() => import('../components/RegionMap.vue'));

const { environmental, catalog } = useServices();
const router = useRouter();

const { data, error, loading } = usePolledResource(async signal => {
  const [entries, fires] = await Promise.all([
    environmental.map(signal),
    // Diem chay chi la lop phu: loi thi khong keo ca trang xuong.
    environmental.fires(signal).catch((): FiresResponse | null => null),
  ]);
  return { entries, fires };
});

const showFires = ref(false);
const showWind = ref(false);
const focus = shallowRef<{ slug: string } | null>(null);
const bands = ref<MetricBand[]>([]);

const apiError = computed(() => (error.value instanceof ApiError ? error.value : null));
const entries = computed(() => data.value?.entries ?? []);
const fires = computed(() => data.value?.fires?.hotspots ?? []);

onMounted(() => {
  catalog
    .metrics()
    .then(response => {
      bands.value = response.metrics.find(metric => metric.metric === 'aqi')?.bands ?? [];
    })
    .catch(() => undefined);
});

function openRegion(slug: string): void {
  void router.push({ name: 'region', params: { slug } });
}

function showOnMap(slug: string): void {
  focus.value = { slug };
}
</script>

<template>
  <h1>Air quality map</h1>
  <ProblemMessage v-if="apiError" :error="apiError" />
  <p v-if="loading" class="muted" role="status">Loading…</p>

  <div class="toolbar" role="group" aria-label="Map layers">
    <button type="button" class="button button-quiet" :aria-pressed="showFires" @click="showFires = !showFires">Fires (simulated)</button>
    <button type="button" class="button button-quiet" :aria-pressed="showWind" @click="showWind = !showWind">Wind direction (simulated)</button>
  </div>

  <div class="layout">
    <div class="map-pane">
      <RegionMap
        v-if="entries.length > 0"
        :entries="entries"
        :fires="fires"
        :show-fires="showFires"
        :show-wind="showWind"
        :focus="focus"
        @open-region="openRegion"
      />
    </div>
    <div class="list-pane">
      <RankingList v-if="entries.length > 0" :entries="entries" @show-on-map="showOnMap" />
    </div>
  </div>

  <MapLegend v-if="bands.length > 0" :bands="bands" />
</template>

<style scoped>
.toolbar {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  margin-bottom: 12px;
}

.toolbar [aria-pressed='true'] {
  color: var(--on-brand);
  background: var(--brand);
  border-color: var(--brand);
}

.layout {
  display: grid;
  grid-template-columns: 1fr 380px;
  gap: 14px;
}

.map-pane {
  min-height: 520px;
}

.list-pane {
  max-height: 520px;
  overflow: auto;
}

@media (max-width: 820px) {
  .layout {
    grid-template-columns: 1fr;
  }

  .map-pane {
    min-height: 360px;
  }

  .list-pane {
    max-height: none;
  }
}
</style>
