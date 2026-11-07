// In-memory time-series store (stand-in for the Environmental API Service's PostgreSQL tables,
// indexed by region + metric + timestamp).

// Which source wins when several report the same metric.
const PRIORITY = {
  aqi: ['scenario', 'waqi', 'open-meteo', 'simulated', 'simulated-noise', 'simulated-fallback'],
  default: ['scenario', 'open-meteo', 'simulated', 'simulated-noise', 'waqi', 'simulated-fallback'],
};

export class Store {
  constructor({ maxPoints = 1500 } = {}) {
    this.series = new Map(); // `${region}:${metric}` -> [{ t, v, source }]
    this.latest = new Map(); // `${region}:${metric}` -> Map(source -> { v, t })
    this.maxPoints = maxPoints;
  }

  addHistory(regionId, measurements, now) {
    for (const m of measurements) {
      const key = `${regionId}:${m.metric}`;
      let arr = this.series.get(key);
      if (!arr) this.series.set(key, (arr = []));
      arr.push({ t: now.getTime(), v: m.value, source: m.source });
      if (arr.length > this.maxPoints) arr.splice(0, arr.length - this.maxPoints);
    }
  }

  // History + replaces the "latest per source" snapshot for each metric in this batch.
  add(regionId, measurements, now) {
    this.addHistory(regionId, measurements, now);
    const byMetric = new Map();
    for (const m of measurements) {
      if (!byMetric.has(m.metric)) byMetric.set(m.metric, new Map());
      byMetric.get(m.metric).set(m.source, { v: m.value, t: now.getTime() });
    }
    for (const [metric, sources] of byMetric) this.latest.set(`${regionId}:${metric}`, sources);
  }

  #pick(metric, sources) {
    const order = PRIORITY[metric] ?? PRIORITY.default;
    for (const s of order) if (sources.has(s)) return s;
    return sources.keys().next().value;
  }

  // Preferred reading per metric plus the readings other sources gave for the same metric.
  current(regionId, metricOrder) {
    const out = [];
    for (const metric of metricOrder) {
      const sources = this.latest.get(`${regionId}:${metric}`);
      if (!sources || sources.size === 0) continue;
      const source = this.#pick(metric, sources);
      const { v, t } = sources.get(source);
      const alternatives = [...sources].filter(([s]) => s !== source).map(([s, x]) => ({ source: s, value: x.v }));
      out.push({ metric, value: v, source, t, alternatives });
    }
    return out;
  }

  currentValues(regionId, metricOrder) {
    return Object.fromEntries(this.current(regionId, metricOrder).map((c) => [c.metric, c.value]));
  }

  history(regionId, metric, hours = 24, maxPoints = 96) {
    const arr = this.series.get(`${regionId}:${metric}`) ?? [];
    const since = Date.now() - hours * 3600e3;
    const pts = arr.filter((p) => p.t >= since);
    if (pts.length <= maxPoints) return pts.map(({ t, v }) => ({ t, v }));
    const step = pts.length / maxPoints;
    return Array.from({ length: maxPoints }, (_, i) => pts[Math.floor(i * step)]).map(({ t, v }) => ({ t, v }));
  }
}
