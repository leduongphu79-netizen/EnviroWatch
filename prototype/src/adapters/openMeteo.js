// Open-Meteo: free, no API key. Two endpoints: weather forecast API and air-quality API.
// Docs: https://open-meteo.com/en/docs and https://open-meteo.com/en/docs/air-quality-api

const WEATHER_URL = 'https://api.open-meteo.com/v1/forecast';
const AIR_URL = 'https://air-quality-api.open-meteo.com/v1/air-quality';

const WEATHER_MAP = {
  temperature_2m: 'temperature',
  relative_humidity_2m: 'humidity',
  precipitation: 'rainfall',
  wind_speed_10m: 'wind', // km/h by default
};

const AIR_MAP = {
  us_aqi: 'aqi',
  pm2_5: 'pm25',
  pm10: 'pm10',
  carbon_monoxide: 'co',
  nitrogen_dioxide: 'no2',
  sulphur_dioxide: 'so2',
  ozone: 'o3',
  uv_index: 'uv',
};

export class OpenMeteoAdapter {
  constructor({ fetchImpl = globalThis.fetch, timeoutMs = 8000 } = {}) {
    this.name = 'open-meteo';
    this.fetchImpl = fetchImpl;
    this.timeoutMs = timeoutMs;
  }

  async #getJson(url) {
    const ctrl = new AbortController();
    const timer = setTimeout(() => ctrl.abort(), this.timeoutMs);
    try {
      const res = await this.fetchImpl(url, { signal: ctrl.signal });
      if (!res.ok) throw new Error(`HTTP ${res.status} from ${new URL(url).host}`);
      return await res.json();
    } finally {
      clearTimeout(timer);
    }
  }

  async fetch(region) {
    const loc = `latitude=${region.lat}&longitude=${region.lon}&timezone=auto`;
    const [weather, air] = await Promise.allSettled([
      this.#getJson(`${WEATHER_URL}?${loc}&current=${Object.keys(WEATHER_MAP).join(',')}&wind_speed_unit=kmh`),
      this.#getJson(`${AIR_URL}?${loc}&current=${Object.keys(AIR_MAP).join(',')}`),
    ]);
    if (weather.status === 'rejected' && air.status === 'rejected') {
      throw new Error(`weather: ${weather.reason.message}; air: ${air.reason.message}`);
    }
    const out = [];
    if (weather.status === 'fulfilled') out.push(...OpenMeteoAdapter.parse(weather.value, WEATHER_MAP));
    if (air.status === 'fulfilled') out.push(...OpenMeteoAdapter.parse(air.value, AIR_MAP));
    return out;
  }

  static parse(body, map) {
    const cur = body?.current ?? {};
    const out = [];
    for (const [field, metric] of Object.entries(map)) {
      const value = cur[field];
      if (typeof value === 'number' && Number.isFinite(value)) out.push({ metric, value, source: 'open-meteo' });
    }
    return out;
  }
}
