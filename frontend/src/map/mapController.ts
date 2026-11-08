import { divIcon, layerGroup, map as leafletMap, marker as leafletMarker, tileLayer, type LayerGroup, type Map as LeafletMap, type Marker } from 'leaflet';
import type { FireHotspot, MapEntry } from '../api/types';
import { createAqiMarkerElement, createFireElement, createFirePopupElement, createPopupElement, createWindElement } from './elements';

export const TILE_URL = 'https://tile.openstreetmap.org/{z}/{x}/{y}.png';
// Chuoi co dinh trong ma, khong co du lieu server. Chinh sach OSM bat buoc ghi cong hien thi ro.
export const TILE_ATTRIBUTION = '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a> contributors';

export type MapLayerName = 'fires' | 'wind';

export interface MapControllerOptions {
  onOpenRegion: (slug: string) => void;
  prefersReducedMotion: () => boolean;
}

const MARKER_SIZE = 34;
const FOCUS_ZOOM = 7;

export class RegionMapController {
  private readonly map: LeafletMap;
  private readonly aqiLayer: LayerGroup = layerGroup();
  private readonly windLayer: LayerGroup = layerGroup();
  private readonly fireLayer: LayerGroup = layerGroup();
  private readonly markers = new Map<string, Marker>();
  private entries = new Map<string, MapEntry>();

  constructor(
    container: HTMLElement,
    private readonly options: MapControllerOptions,
  ) {
    this.map = leafletMap(container, { worldCopyJump: true }).setView([15.5, 108], 4);
    tileLayer(TILE_URL, { attribution: TILE_ATTRIBUTION, maxZoom: 12 }).addTo(this.map);
    this.aqiLayer.addTo(this.map);
  }

  updateRegions(entries: readonly MapEntry[]): void {
    this.entries = new Map(entries.map(entry => [entry.slug, entry]));

    for (const entry of entries) {
      const icon = divIcon({ html: createAqiMarkerElement(entry), className: '', iconSize: [MARKER_SIZE, MARKER_SIZE], iconAnchor: [MARKER_SIZE / 2, MARKER_SIZE / 2] });
      const popup = createPopupElement(entry, this.options.onOpenRegion);
      const existing = this.markers.get(entry.slug);
      if (existing !== undefined) {
        existing.setIcon(icon);
        existing.setPopupContent(popup);
      } else {
        const marker = leafletMarker([entry.lat, entry.lon], { icon, title: entry.name }).bindPopup(popup);
        marker.addTo(this.aqiLayer);
        this.markers.set(entry.slug, marker);
      }
    }

    this.windLayer.clearLayers();
    for (const entry of entries) {
      const icon = divIcon({ html: createWindElement(entry.windDirection.degrees, entry.wind), className: '', iconSize: [30, 30], iconAnchor: [15, 15] });
      leafletMarker([entry.lat, entry.lon], { icon, interactive: false, keyboard: false }).addTo(this.windLayer);
    }
  }

  updateFires(fires: readonly FireHotspot[]): void {
    this.fireLayer.clearLayers();
    for (const fire of fires) {
      const icon = divIcon({ html: createFireElement(fire.frp), className: '', iconSize: [14, 14], iconAnchor: [7, 7] });
      leafletMarker([fire.lat, fire.lon], { icon, title: 'Fire detection (simulated)' }).bindPopup(createFirePopupElement(fire)).addTo(this.fireLayer);
    }
  }

  setLayerVisible(name: MapLayerName, visible: boolean): void {
    const layer = name === 'fires' ? this.fireLayer : this.windLayer;
    if (visible) {
      layer.addTo(this.map);
    } else {
      this.map.removeLayer(layer);
    }
  }

  focusRegion(slug: string): void {
    const entry = this.entries.get(slug);
    if (entry === undefined) {
      return;
    }

    if (this.options.prefersReducedMotion()) {
      this.map.setView([entry.lat, entry.lon], FOCUS_ZOOM, { animate: false });
    } else {
      this.map.flyTo([entry.lat, entry.lon], FOCUS_ZOOM, { duration: 0.6 });
    }

    this.markers.get(slug)?.openPopup();
  }

  destroy(): void {
    this.map.remove();
  }
}
