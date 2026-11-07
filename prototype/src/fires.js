// Simulated active-fire hotspots across the region.
// A real system would wire this to NASA FIRMS (https://firms.modaps.eosdis.nasa.gov/)
// which publishes CSV endpoints; FIRMS needs a free MAP_KEY and returns VIIRS / MODIS
// detections. For the prototype we scatter deterministic hotspots around biomass-burning
// hot zones so the layer is populated for demo and shape-wise matches what FIRMS gives.
import { hash, mulberry32 } from './adapters/simulated.js';

// (centreLat, centreLon, radiusDeg, hotspotCount, baseBrightness)
const HOT_ZONES = [
  { id: 'sumatra',    lat:  -0.5, lon: 102.0, r: 3.0, count: 14, bright: 345 },
  { id: 'kalimantan', lat:  -1.5, lon: 113.5, r: 3.5, count: 18, bright: 360 },
  { id: 'myanmar',    lat:  21.0, lon:  96.0, r: 2.5, count: 10, bright: 335 },
  { id: 'nlaos',      lat:  19.5, lon: 102.5, r: 2.0, count:  8, bright: 325 },
  { id: 'ncambodia',  lat:  13.2, lon: 104.5, r: 1.5, count:  6, bright: 320 },
  { id: 'cvietnam',   lat:  14.5, lon: 108.0, r: 1.2, count:  4, bright: 315 },
  { id: 'npakistan',  lat:  29.5, lon:  73.0, r: 2.0, count:  7, bright: 340 },
  { id: 'ngindia',    lat:  26.0, lon:  82.0, r: 2.5, count: 10, bright: 335 },
];

export function activeFires(now = new Date()) {
  // Reseed daily so the dots are stable through the session but shift day-to-day.
  const dayKey = Math.floor(now.getTime() / 86400e3);
  const out = [];
  for (const z of HOT_ZONES) {
    const rnd = mulberry32(hash(`${z.id}:${dayKey}`));
    for (let i = 0; i < z.count; i++) {
      const lat = z.lat + (rnd() - 0.5) * 2 * z.r;
      const lon = z.lon + (rnd() - 0.5) * 2 * z.r;
      const bright = Math.round(z.bright + (rnd() - 0.5) * 40);
      // frp: Fire Radiative Power (MW), the field FIRMS uses to size markers.
      const frp = Math.round(10 + rnd() * 90);
      out.push({ id: `${z.id}-${i}`, lat, lon, brightness: bright, frp, zone: z.id });
    }
  }
  return out;
}
