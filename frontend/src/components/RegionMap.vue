<script setup lang="ts">
import 'leaflet/dist/leaflet.css';
import '../map/map.css';
import { onBeforeUnmount, onMounted, ref, watch } from 'vue';
import type { FireHotspot, MapEntry } from '../api/types';
import { RegionMapController } from '../map/mapController';

const props = defineProps<{
  entries: readonly MapEntry[];
  fires: readonly FireHotspot[];
  showFires: boolean;
  showWind: boolean;
  focus: { slug: string } | null;
}>();

const emit = defineEmits<{ openRegion: [slug: string] }>();

const container = ref<HTMLElement | null>(null);
let controller: RegionMapController | null = null;

function prefersReducedMotion(): boolean {
  return typeof window.matchMedia === 'function' && window.matchMedia('(prefers-reduced-motion: reduce)').matches;
}

onMounted(() => {
  controller = new RegionMapController(container.value!, {
    onOpenRegion: slug => emit('openRegion', slug),
    prefersReducedMotion,
  });
  controller.updateRegions(props.entries);
  controller.updateFires(props.fires);
  controller.setLayerVisible('fires', props.showFires);
  controller.setLayerVisible('wind', props.showWind);
});

onBeforeUnmount(() => {
  controller?.destroy();
  controller = null;
});

watch(() => props.entries, entries => controller?.updateRegions(entries));
watch(() => props.fires, fires => controller?.updateFires(fires));
watch(() => props.showFires, visible => controller?.setLayerVisible('fires', visible));
watch(() => props.showWind, visible => controller?.setLayerVisible('wind', visible));
watch(
  () => props.focus,
  focus => {
    if (focus !== null) {
      controller?.focusRegion(focus.slug);
    }
  },
);
</script>

<template>
  <div ref="container" class="region-map" role="region" aria-label="Map of monitored regions"></div>
</template>

<style scoped>
.region-map {
  width: 100%;
  height: 100%;
  min-height: 420px;
  background: #aad3df;
  border-radius: var(--radius);
}
</style>
