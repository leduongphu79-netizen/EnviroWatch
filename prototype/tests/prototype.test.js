import test from 'node:test';
import assert from 'node:assert/strict';
import { classify, pm25ToAqi, METRIC_ORDER } from '../src/metrics.js';
import { evaluate, AlertTracker, RULES } from '../src/alerts.js';
import { OpenMeteoAdapter } from '../src/adapters/openMeteo.js';
import { WaqiAdapter } from '../src/adapters/waqi.js';
import { SimulatedAdapter } from '../src/adapters/simulated.js';
import { Ingestor } from '../src/ingestor.js';
import { Store } from '../src/store.js';
import { REGIONS } from '../src/regions.js';

const region = REGIONS[0];

test('classify uses inclusive upper bounds', () => {
  assert.equal(classify('aqi', 50).label, 'Good');
  assert.equal(classify('aqi', 51).label, 'Moderate');
  assert.equal(classify('aqi', 181).label, 'Unhealthy');
  assert.equal(classify('aqi', 999).label, 'Hazardous');
  assert.equal(classify('uv', 8).label, 'Very high');
  assert.equal(classify('rainfall', 0).label, 'No rain');
  assert.equal(classify('noise', 90).label, 'Very loud (harmful)');
});

test('pm25ToAqi follows EPA breakpoints', () => {
  assert.equal(pm25ToAqi(0), 0);
  assert.equal(pm25ToAqi(9.0), 50);
  assert.equal(pm25ToAqi(35.4), 100);
  assert.equal(pm25ToAqi(55.5), 151);
  assert.equal(pm25ToAqi(98), 181);
});

test('single-metric and composite rules', () => {
  const t = evaluate({ aqi: 162, humidity: 92 });
  const ids = t.map((a) => a.ruleId);
  assert.deepEqual(ids.sort(), ['aqi-unhealthy', 'respiratory-risk']);
  assert.equal(t.find((a) => a.ruleId === 'respiratory-risk').composite, true);
  assert.equal(t.find((a) => a.ruleId === 'aqi-unhealthy').composite, false);
});

test('composite rule needs ALL conditions; missing metric never triggers', () => {
  assert.equal(evaluate({ aqi: 162, humidity: 60 }).some((a) => a.ruleId === 'respiratory-risk'), false);
  assert.equal(evaluate({ aqi: 162 }).some((a) => a.ruleId === 'respiratory-risk'), false);
  assert.equal(evaluate({ wind: 40, rainfall: 3 }).some((a) => a.ruleId === 'storm'), true);
});

test('tracker deduplicates a continuing alert and emits resolved', () => {
  const raised = [];
  const tr = new AlertTracker({ onRaised: (e) => raised.push(e) });
  const hot = evaluate({ aqi: 170 });
  tr.update(region, hot); tr.update(region, hot); tr.update(region, hot);
  assert.equal(raised.length, 1, 'only one notification for the same ongoing alert');
  tr.update(region, evaluate({ aqi: 40 }));
  assert.equal(tr.activeFor(region.id).length, 0);
  assert.equal(tr.recent()[0].type, 'resolved');
  tr.update(region, hot);
  assert.equal(raised.length, 2, 'alert can be raised again after it resolved');
});

test('OpenMeteoAdapter maps weather + air-quality fields', async () => {
  const fake = async (url) => ({
    ok: true,
    json: async () => url.includes('air-quality')
      ? { current: { us_aqi: 88, pm2_5: 28.1, pm10: 40, carbon_monoxide: 300, nitrogen_dioxide: 20, sulphur_dioxide: 5, ozone: 60, uv_index: 7.2 } }
      : { current: { temperature_2m: 31.2, relative_humidity_2m: 74, precipitation: 0.4, wind_speed_10m: 12.5 } },
  });
  const out = await new OpenMeteoAdapter({ fetchImpl: fake }).fetch(region);
  const by = Object.fromEntries(out.map((m) => [m.metric, m.value]));
  assert.equal(by.aqi, 88); assert.equal(by.pm25, 28.1); assert.equal(by.uv, 7.2);
  assert.equal(by.temperature, 31.2); assert.equal(by.humidity, 74); assert.equal(by.rainfall, 0.4); assert.equal(by.wind, 12.5);
  assert.equal(out.length, 12);
});

test('OpenMeteoAdapter survives one endpoint failing, throws if both fail', async () => {
  const half = async (url) => url.includes('air-quality')
    ? { ok: false, status: 500 }
    : { ok: true, json: async () => ({ current: { temperature_2m: 30 } }) };
  const out = await new OpenMeteoAdapter({ fetchImpl: half }).fetch(region);
  assert.deepEqual(out.map((m) => m.metric), ['temperature']);
  await assert.rejects(new OpenMeteoAdapter({ fetchImpl: async () => ({ ok: false, status: 503 }) }).fetch(region), /weather/);
});

test('WaqiAdapter parses station data and converts wind m/s to km/h', () => {
  const out = WaqiAdapter.parse({ status: 'ok', data: { aqi: 120, iaqi: { t: { v: 30 }, h: { v: 70 }, w: { v: 2 } } } });
  const by = Object.fromEntries(out.map((m) => [m.metric, m.value]));
  assert.equal(by.aqi, 120); assert.equal(by.temperature, 30); assert.equal(by.humidity, 70); assert.ok(Math.abs(by.wind - 7.2) < 1e-9);
  assert.throws(() => WaqiAdapter.parse({ status: 'error', data: 'Invalid key' }), /Invalid key/);
  assert.throws(() => new WaqiAdapter({}), /token/);
});

test('simulator is deterministic, covers every metric and keeps AQI consistent with PM2.5', async () => {
  const now = new Date('2026-11-01T05:00:00Z');
  const a = await new SimulatedAdapter().fetch(region, { now });
  const b = await new SimulatedAdapter().fetch(region, { now });
  assert.deepEqual(a, b);
  assert.deepEqual(a.map((m) => m.metric), METRIC_ORDER);
  const by = Object.fromEntries(a.map((m) => [m.metric, m.value]));
  assert.ok(Math.abs(by.aqi - pm25ToAqi(by.pm25)) <= 1);
});

test('ingestor isolates a failing adapter and fills gaps from the fallback', async () => {
  const store = new Store();
  const tracker = new AlertTracker();
  const broken = { name: 'open-meteo', fetch: async () => { throw new Error('network down'); } };
  const ing = new Ingestor({ adapters: [broken], fallbackAdapter: new SimulatedAdapter(), store, tracker });
  const { status } = await ing.pollRegion(region);
  assert.equal(status[0].ok, false);
  assert.match(status[0].error, /network down/);
  const cur = store.current(region.id, METRIC_ORDER);
  assert.equal(cur.length, METRIC_ORDER.length);
  assert.ok(cur.every((c) => c.source === 'simulated-fallback'));
});

test('store prefers WAQI for AQI and Open-Meteo for the rest, keeping the other as an alternative', () => {
  const store = new Store();
  store.add('x', [
    { metric: 'aqi', value: 90, source: 'open-meteo' }, { metric: 'aqi', value: 110, source: 'waqi' },
    { metric: 'temperature', value: 30, source: 'open-meteo' }, { metric: 'temperature', value: 31, source: 'waqi' },
  ], new Date());
  const cur = Object.fromEntries(store.current('x', ['aqi', 'temperature']).map((c) => [c.metric, c]));
  assert.equal(cur.aqi.source, 'waqi'); assert.deepEqual(cur.aqi.alternatives, [{ source: 'open-meteo', value: 90 }]);
  assert.equal(cur.temperature.source, 'open-meteo');
});

test('every rule references a known metric', () => {
  for (const r of RULES) for (const c of r.all) assert.ok(METRIC_ORDER.includes(c.metric), `${r.id}: ${c.metric}`);
});
