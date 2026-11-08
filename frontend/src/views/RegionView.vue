<script setup lang="ts">
import { computed, defineAsyncComponent, onMounted, ref, shallowRef, watch } from 'vue';
import { ApiError } from '../api/problem';
import type { CurrentMetric, MetricsResponse } from '../api/types';
import { setPageTitle } from '../app/routeAnnouncer';
import { useServices } from '../app/services';
import { buildSeries, formatValue, parseBucketMs, summarizeHistory } from '../chart/series';
import MetricCard from '../components/MetricCard.vue';
import ProblemMessage from '../components/ProblemMessage.vue';
import StaleBanner from '../components/StaleBanner.vue';
import { useLatestRequest } from '../composables/useLatestRequest';
import { usePolledResource } from '../composables/usePolledResource';
import { allMetricsStale, formatDateTime } from '../data/format';

// Chunk rieng: uPlot chi tai khi co bieu do de ve.
const TrendChart = defineAsyncComponent(() => import('../components/TrendChart.vue'));

const PERIODS = [
  { hours: 24, label: '24 hours' },
  { hours: 168, label: '7 days' },
  { hours: 720, label: '30 days' },
];

const props = defineProps<{ slug: string }>();
const { environmental, catalog } = useServices();

const { data: current, error: currentError, loading, restart, stop } = usePolledResource(signal => environmental.current(props.slug, signal));
const { data: history, error: historyError, loading: historyLoading, run: loadHistory } = useLatestRequest((signal, slug: string, metric: string, hours: number) =>
  environmental.history(slug, metric, hours, signal),
);

const selectedMetric = ref('aqi');
const hours = ref(24);
const showTable = ref(false);
const catalogMetrics = shallowRef<MetricsResponse | null>(null);

const notFound = computed(() => currentError.value instanceof ApiError && ['invalid-region', 'region-not-found'].includes(currentError.value.code));
const pageError = computed(() => (currentError.value instanceof ApiError && !notFound.value ? currentError.value : null));
const trendError = computed(() => (historyError.value instanceof ApiError && !notFound.value ? historyError.value : null));
const regionName = computed(() => current.value?.region.name ?? props.slug);
const metrics = computed<CurrentMetric[]>(() => current.value?.metrics ?? []);
const stale = computed(() => allMetricsStale(metrics.value));

const groupOf = (metric: string) => catalogMetrics.value?.metrics.find(info => info.metric === metric)?.group;
const groups = computed(() => {
  const known = catalogMetrics.value?.groups ?? [];
  const grouped = known.map(group => ({ id: group.id, label: group.label, items: metrics.value.filter(m => groupOf(m.metric) === group.id) })).filter(group => group.items.length > 0);
  return grouped.length > 0 ? grouped : [{ id: 'all', label: 'Measurements', items: metrics.value }];
});

const selected = computed(() => metrics.value.find(m => m.metric === selectedMetric.value));
const selectedInfo = computed(() => catalogMetrics.value?.metrics.find(info => info.metric === selectedMetric.value));
const decimals = computed(() => selectedInfo.value?.decimals ?? 1);
const unit = computed(() => history.value?.unit ?? selected.value?.unit ?? '');
const label = computed(() => selected.value?.label ?? selectedMetric.value);
const periodLabel = computed(() => PERIODS.find(period => period.hours === hours.value)?.label ?? `${hours.value} hours`);
const points = computed(() => history.value?.points ?? []);
const series = computed(() => buildSeries(points.value, parseBucketMs(history.value?.bucket ?? '') ?? 900_000));
const summary = computed(() => summarizeHistory(points.value, { label: label.value, unit: unit.value, decimals: decimals.value, regionName: regionName.value, periodLabel: periodLabel.value }));

onMounted(() => {
  catalog.metrics().then(
    response => {
      catalogMetrics.value = response;
    },
    () => undefined,
  );
});

watch(() => props.slug, () => {
  showTable.value = false;
  restart();
});

watch([() => props.slug, selectedMetric, hours], ([slug, metric, period]) => void loadHistory(slug, metric, period), { immediate: true });

watch(notFound, value => {
  if (value) {
    stop();
    setPageTitle('Region not found');
  }
});

watch(regionName, name => setPageTitle(name), { immediate: true });
</script>

<template>
  <template v-if="notFound">
    <h1>Region not found</h1>
    <p>No monitored region matches “{{ slug }}”.</p>
    <p><RouterLink :to="{ name: 'map' }">Back to the map</RouterLink></p>
  </template>

  <template v-else>
    <h1>{{ regionName }}</h1>
    <p v-if="current" class="muted">{{ current.region.country }}</p>
    <ProblemMessage v-if="pageError" :error="pageError" />
    <p v-if="loading" class="muted" role="status">Loading…</p>
    <StaleBanner v-if="current && stale" :updated-at="current.updatedAt" />

    <section v-for="group in groups" :key="group.id" :aria-label="group.label">
      <h2 v-if="metrics.length > 0">{{ group.label }}</h2>
      <div class="grid">
        <MetricCard v-for="metric in group.items" :key="metric.metric" :metric="metric" />
      </div>
    </section>

    <section class="trend" aria-labelledby="trend-heading">
      <h2 id="trend-heading">Trend</h2>
      <div class="controls">
        <label>
          Measurement
          <select v-model="selectedMetric">
            <option v-if="metrics.length === 0" value="aqi">AQI</option>
            <option v-for="metric in metrics" :key="metric.metric" :value="metric.metric">{{ metric.label }}</option>
          </select>
        </label>
        <label>
          Period
          <select v-model.number="hours">
            <option v-for="period in PERIODS" :key="period.hours" :value="period.hours">{{ period.label }}</option>
          </select>
        </label>
      </div>

      <ProblemMessage v-if="trendError" :error="trendError" />
      <p v-if="historyLoading" class="muted" role="status">Loading chart…</p>

      <figure class="chart" role="img" :aria-label="summary">
        <TrendChart v-if="points.length > 0" :series="series" :label="label" :unit="unit" />
        <p v-else-if="!historyLoading" class="muted">No data for this period.</p>
      </figure>
      <p v-if="selectedInfo?.note" class="muted">{{ selectedInfo.note }}</p>

      <button type="button" class="button button-quiet" :aria-expanded="showTable" @click="showTable = !showTable">{{ showTable ? 'Hide table' : 'View as table' }}</button>

      <table v-if="showTable" class="data-table">
        <caption>{{ summary }}</caption>
        <thead>
          <tr>
            <th scope="col">Time</th>
            <th scope="col">Average</th>
            <th scope="col">Lowest</th>
            <th scope="col">Highest</th>
            <th scope="col">Samples</th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="point in points" :key="point.t">
            <th scope="row">{{ formatDateTime(point.t) }}</th>
            <td>{{ formatValue(point.avg, decimals, unit) }}</td>
            <td>{{ formatValue(point.min, decimals, unit) }}</td>
            <td>{{ formatValue(point.max, decimals, unit) }}</td>
            <td>{{ point.count }}</td>
          </tr>
        </tbody>
      </table>
    </section>
  </template>
</template>

<style scoped>
.grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(210px, 1fr));
  gap: var(--gap);
}

.controls {
  display: flex;
  flex-wrap: wrap;
  gap: 12px;
  margin-bottom: 10px;
}

select {
  min-height: 32px;
  margin-left: 4px;
  font: inherit;
}

.chart {
  margin: 0 0 10px;
  padding: 10px;
  background: var(--card);
  border: 1px solid var(--line);
  border-radius: var(--radius);
}

.data-table {
  width: 100%;
  margin-top: 10px;
  font-size: 13px;
  background: var(--card);
  border-collapse: collapse;
}

.data-table caption {
  padding: 6px 0;
  text-align: left;
}

.data-table th,
.data-table td {
  padding: 5px 6px;
  text-align: left;
  border-bottom: 1px solid var(--line);
}

@media (max-width: 820px) {
  .grid {
    grid-template-columns: 1fr;
  }
}
</style>
