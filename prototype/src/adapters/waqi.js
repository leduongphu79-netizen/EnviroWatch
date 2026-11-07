// WAQI (World Air Quality Index): real monitoring stations. Needs a free token: https://aqicn.org/data-platform/token/
// We only take the overall AQI plus temperature / humidity / wind from the station.
// (WAQI's per-pollutant "iaqi" values are sub-indices, not concentrations, so they are not mixed with Open-Meteo's µg/m³.)

export class WaqiAdapter {
  constructor({ token, fetchImpl = globalThis.fetch, timeoutMs = 8000 } = {}) {
    if (!token) throw new Error('WaqiAdapter requires a token (WAQI_TOKEN)');
    this.name = 'waqi';
    this.token = token;
    this.fetchImpl = fetchImpl;
    this.timeoutMs = timeoutMs;
  }

  async fetch(region) {
    const url = `https://api.waqi.info/feed/geo:${region.lat};${region.lon}/?token=${encodeURIComponent(this.token)}`;
    const ctrl = new AbortController();
    const timer = setTimeout(() => ctrl.abort(), this.timeoutMs);
    try {
      const res = await this.fetchImpl(url, { signal: ctrl.signal });
      if (!res.ok) throw new Error(`HTTP ${res.status} from api.waqi.info`);
      return WaqiAdapter.parse(await res.json());
    } finally {
      clearTimeout(timer);
    }
  }

  static parse(body) {
    if (body?.status !== 'ok') throw new Error(`WAQI error: ${typeof body?.data === 'string' ? body.data : 'unexpected response'}`);
    const d = body.data;
    const num = (v) => (typeof v === 'number' && Number.isFinite(v) ? v : null);
    const out = [];
    const push = (metric, value) => { if (value !== null) out.push({ metric, value, source: 'waqi' }); };
    push('aqi', num(typeof d.aqi === 'string' ? Number(d.aqi) : d.aqi));
    push('temperature', num(d.iaqi?.t?.v));
    push('humidity', num(d.iaqi?.h?.v));
    const windMs = num(d.iaqi?.w?.v);
    push('wind', windMs === null ? null : windMs * 3.6); // m/s -> km/h
    return out;
  }
}
