import http from 'node:http';
import { readFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { createApp } from './app.js';
import { METRICS, METRIC_ORDER, GROUPS, classify } from './metrics.js';
import { SCENARIOS } from './scenarios.js';
import { RULES } from './alerts.js';
import { SimulatedAdapter } from './adapters/simulated.js';
import { activeFires } from './fires.js';

const PORT = Number(process.env.PORT || 3000);
const app = createApp();
const pollSeconds = Number(process.env.POLL_SECONDS || (app.mode === 'live' ? 60 : 5));
const publicDir = path.join(path.dirname(fileURLToPath(import.meta.url)), '..', 'public');

const MIME = { '.html': 'text/html; charset=utf-8', '.js': 'text/javascript', '.css': 'text/css', '.json': 'application/json' };

const send = (res, status, body, headers = {}) => {
  const isObj = typeof body === 'object' && !Buffer.isBuffer(body);
  res.writeHead(status, { 'Content-Type': isObj ? 'application/json' : 'text/plain', 'Access-Control-Allow-Origin': '*', ...headers });
  res.end(isObj ? JSON.stringify(body) : body);
};

const readBody = (req) => new Promise((resolve, reject) => {
  let data = '';
  req.on('data', (c) => { data += c; if (data.length > 1e5) reject(new Error('body too large')); });
  req.on('end', () => { try { resolve(data ? JSON.parse(data) : {}); } catch (e) { reject(e); } });
});

function regionFrom(url) {
  const id = url.searchParams.get('region') || app.regions[0].id;
  return app.regions.find((r) => r.id === id);
}

function currentPayload(region) {
  const metrics = app.store.current(region.id, METRIC_ORDER).map((c) => {
    const def = METRICS[c.metric];
    return {
      metric: c.metric, label: def.label, short: def.short, group: def.group, unit: def.unit,
      value: c.value, display: c.value.toFixed(def.decimals),
      category: classify(c.metric, c.value), source: c.source, alternatives: c.alternatives,
    };
  });
  return {
    region: { id: region.id, name: region.name }, mode: app.mode, scenario: app.scenarios.get(region.id) || 'normal',
    updatedAt: Math.max(0, ...app.store.current(region.id, METRIC_ORDER).map((c) => c.t)),
    metrics, alerts: app.tracker.activeFor(region.id),
  };
}

const server = http.createServer(async (req, res) => {
  const url = new URL(req.url, `http://${req.headers.host}`);
  try {
    if (req.method === 'OPTIONS') return send(res, 204, '');
    if (url.pathname === '/api/regions') return send(res, 200, app.regions.map(({ id, name, country, lat, lon }) => ({ id, name, country, lat, lon })));

    if (url.pathname === '/api/map') {
      // Compact per-region snapshot for the map: coordinates + current AQI + category + alert count.
      const out = [];
      for (const r of app.regions) {
        const cur = app.store.current(r.id, METRIC_ORDER);
        const byMetric = Object.fromEntries(cur.map((c) => [c.metric, c]));
        const aqi = byMetric.aqi?.value ?? null;
        const cat = aqi !== null ? classify('aqi', aqi) : { label: 'No data', level: 0 };
        out.push({
          id: r.id, name: r.name, country: r.country, lat: r.lat, lon: r.lon,
          aqi, category: cat,
          pm25: byMetric.pm25?.value ?? null,
          temperature: byMetric.temperature?.value ?? null,
          humidity: byMetric.humidity?.value ?? null,
          wind: byMetric.wind?.value ?? null,
          windDirection: SimulatedAdapter.windDirectionFor(r),
          alerts: app.tracker.activeFor(r.id).length,
        });
      }
      return send(res, 200, out);
    }

    if (url.pathname === '/api/fires') {
      // Simulated FIRMS-style hotspots. See src/fires.js for the real-world mapping notes.
      return send(res, 200, activeFires(new Date()));
    }
    if (url.pathname === '/api/metrics') return send(res, 200, { groups: GROUPS, metrics: METRICS });
    if (url.pathname === '/api/rules') return send(res, 200, RULES);
    if (url.pathname === '/api/scenarios') return send(res, 200, Object.entries(SCENARIOS).map(([id, s]) => ({ id, label: s.label, description: s.description })));

    if (url.pathname === '/api/current') {
      const region = regionFrom(url);
      if (!region) return send(res, 404, { error: 'unknown region' });
      return send(res, 200, currentPayload(region));
    }
    if (url.pathname === '/api/history') {
      const region = regionFrom(url);
      if (!region) return send(res, 404, { error: 'unknown region' });
      const hours = Number(url.searchParams.get('hours') || 24);
      const only = url.searchParams.get('metric');
      const metrics = only ? [only] : METRIC_ORDER;
      return send(res, 200, Object.fromEntries(metrics.map((m) => [m, app.store.history(region.id, m, hours)])));
    }
    if (url.pathname === '/api/alerts') {
      const id = url.searchParams.get('region');
      return send(res, 200, { active: id ? app.tracker.activeFor(id) : [...app.tracker.active.values()], events: app.tracker.recent(id) });
    }
    if (url.pathname === '/api/sources') {
      const region = regionFrom(url);
      return send(res, 200, app.ingestor.status.get(region?.id) ?? []);
    }
    if (url.pathname === '/api/scenario' && req.method === 'POST') {
      const { region: id, scenario } = await readBody(req);
      const region = app.regions.find((r) => r.id === id);
      if (!region || !SCENARIOS[scenario]) return send(res, 400, { error: 'unknown region or scenario' });
      app.scenarios.set(region.id, scenario);
      await app.ingestor.pollRegion(region); // apply immediately so the demo reacts at once
      return send(res, 200, { region: region.id, scenario });
    }

    // static files
    const file = url.pathname === '/' ? 'index.html' : url.pathname.slice(1);
    const full = path.join(publicDir, path.normalize(file));
    if (!full.startsWith(publicDir)) return send(res, 403, 'forbidden');
    const buf = await readFile(full);
    return send(res, 200, buf, { 'Content-Type': MIME[path.extname(full)] || 'application/octet-stream' });
  } catch (err) {
    if (err.code === 'ENOENT') return send(res, 404, 'not found');
    return send(res, 500, { error: err.message });
  }
});

await app.backfill();
await app.ingestor.pollAll(app.regions);
setInterval(() => { app.ingestor.pollAll(app.regions).catch((e) => console.error('poll failed:', e.message)); }, pollSeconds * 1000);

server.listen(PORT, () => {
  console.log(`EnviroWatch prototype (${app.mode} mode) -> http://localhost:${PORT}  | polling every ${pollSeconds}s`);
});
