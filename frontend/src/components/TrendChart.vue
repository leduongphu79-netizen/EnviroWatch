<script setup lang="ts">
import 'uplot/dist/uPlot.min.css';
import uPlot from 'uplot';
import { onBeforeUnmount, onMounted, ref, watch } from 'vue';
import { CHART_HEIGHT, buildChartOptions, toChartData } from '../chart/options';
import type { ChartSeries } from '../chart/series';

const props = defineProps<{ series: ChartSeries; label: string; unit: string }>();

const container = ref<HTMLElement | null>(null);
let chart: uPlot | null = null;
let observer: ResizeObserver | null = null;

function create(): void {
  chart?.destroy();
  const width = container.value!.clientWidth || 600;
  chart = new uPlot(buildChartOptions(width, props.label, props.unit), toChartData(props.series), container.value!);
}

onMounted(() => {
  create();
  if (typeof ResizeObserver !== 'undefined') {
    observer = new ResizeObserver(() => {
      const width = container.value?.clientWidth;
      if (width) {
        chart?.setSize({ width, height: CHART_HEIGHT });
      }
    });
    observer.observe(container.value!);
  }
});

onBeforeUnmount(() => {
  observer?.disconnect();
  chart?.destroy();
  chart = null;
});

watch(() => props.series, series => chart?.setData(toChartData(series)));
// Doi metric thi nhan truc doi, phai dung lai bieu do.
watch(() => [props.label, props.unit], create);
</script>

<template>
  <div ref="container" class="trend-chart"></div>
</template>

<style scoped>
.trend-chart {
  width: 100%;
  min-height: 280px;
}
</style>
