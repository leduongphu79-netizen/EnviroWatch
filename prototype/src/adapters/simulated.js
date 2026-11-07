import { METRIC_ORDER, pm25ToAqi, round, METRICS } from '../metrics.js';

// Deterministic pseudo-random helpers so the same region + minute always gives the same reading.
export function hash(str) {
  let h = 2166136261;
  for (let i = 0; i < str.length; i++) { h ^= str.charCodeAt(i); h = Math.imul(h, 16777619); }
  return h >>> 0;
}
export function mulberry32(seed) {
  let a = seed >>> 0;
  return () => {
    a = (a + 0x6D2B79F5) >>> 0;
    let t = a;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

const clamp = (v, lo, hi) => Math.min(hi, Math.max(lo, v));
// Baseline PM2.5 (µg/m³) per region — rough long-term averages so the map shows realistic variation.
const BASE_PM25 = {
  // Vietnam
  hanoi: 38, hcmc: 22, haiphong: 28, danang: 12, hue: 10, nhatrang: 8, dalat: 7,
  cantho: 18, halong: 20, vungtau: 11, quynhon: 10, bmt: 9, vinh: 24,
  // SE Asia + nearby
  bangkok: 26, jakarta: 32, manila: 20, kl: 15, sg: 11, pp: 24, yangon: 30,
  hk: 17, taipei: 14, tokyo: 10, seoul: 24, beijing: 55, delhi: 95, lahore: 110, dhaka: 85,
};
const DEFAULT_PM25 = 20;

// Pollutants derived from PM2.5 so that AQI / PM10 / CO / NO2 / SO2 move together.
export function derivePollutants(pm25, rnd = Math.random) {
  const j = () => 1 + (rnd() - 0.5) * 0.1;
  return {
    pm25,
    pm10: pm25 * 1.5 * j(),
    co: (250 + pm25 * 9) * j(),
    no2: (8 + pm25 * 0.55) * j(),
    so2: (2 + pm25 * 0.12) * j(),
    aqi: pm25ToAqi(pm25),
  };
}

// Adapter contract (mirrors the future C# IDataSourceAdapter):
//   name: string
//   fetch(region, { now }) -> Promise<Array<{ metric, value, source? }>>
// Shared stash of the most recent wind direction per region, for the map's wind-arrow layer.
// The main store only holds classified metrics; direction has no bands, so it lives here.
export const WIND_DIRECTIONS = new Map(); // regionId -> degrees

export class SimulatedAdapter {
  constructor({ name = 'simulated', only = null } = {}) {
    this.name = name;
    this.only = only;
  }

  // Pure helper the map uses to compute a stable wind direction for any region at any time,
  // regardless of adapter mode. Not called from fetch().
  static windDirectionFor(region, now = new Date()) {
    const local = new Date(now.getTime() + 7 * 3600e3);
    const h = local.getUTCHours() + local.getUTCMinutes() / 60;
    return Math.round(((hash(region.id) % 360) + (h * 7) + 360) % 360);
  }

  async fetch(region, { now = new Date() } = {}) {
    const local = new Date(now.getTime() + 7 * 3600e3); // Vietnam time (UTC+7)
    const h = local.getUTCHours() + local.getUTCMinutes() / 60;
    const rnd = mulberry32(hash(`${region.id}:${Math.floor(now.getTime() / 60000)}`));

    const rush = Math.exp(-((h - 8) ** 2) / 4) + Math.exp(-((h - 18) ** 2) / 4); // morning + evening peaks
    const pm25 = round((BASE_PM25[region.id] ?? DEFAULT_PM25) * (0.8 + 0.5 * rush) * (1 + (rnd() - 0.5) * 0.12), 1);
    const air = derivePollutants(pm25, rnd);

    const temperature = 28 + 4.5 * Math.sin(((h - 9) / 24) * 2 * Math.PI) + (rnd() - 0.5);
    const humidity = clamp(78 - (temperature - 24) * 3.2 + (rnd() - 0.5) * 3, 35, 98);
    const sun = Math.max(0, Math.sin(((h - 6) / 12) * Math.PI));
    const uv = h >= 6 && h <= 18 ? 11 * sun * (0.9 + 0.1 * rnd()) : 0;
    const o3 = 12 + 60 * sun + rnd() * 4;
    const wind = Math.max(1, 8 + 4 * Math.sin((h / 24) * 2 * Math.PI) + rnd() * 3);
    // Wind direction (degrees, meteorological: direction wind blows FROM; 0=N, 90=E).
    // We stash it as a non-metric extra so the map can draw arrows; metrics tests ignore it.
    this.lastWindDirection = Math.round(((hash(region.id) % 360) + (h * 7) + (rnd() - 0.5) * 20 + 360) % 360);
    const noise = 46 + 18 * clamp(Math.sin(((h - 5) / 17) * Math.PI), 0, 1) + 6 * rush + (rnd() - 0.5) * 4;

    WIND_DIRECTIONS.set(region.id, this.lastWindDirection);

    const values = { ...air, o3, temperature, humidity, uv, rainfall: 0, wind, noise };
    return METRIC_ORDER
      .filter((m) => !this.only || this.only.includes(m))
      .map((metric) => ({ metric, value: round(values[metric], METRICS[metric].decimals + 1), source: this.name }));
  }
}
