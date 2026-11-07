import { METRIC_ORDER } from './metrics.js';
import { evaluate } from './alerts.js';
import { scenarioMeasurements } from './scenarios.js';

// Data Ingestion Service (prototype): polls every adapter, isolates failures, fills gaps with a
// fallback adapter, applies the demo scenario overlay, stores readings and evaluates alerts.
export class Ingestor {
  constructor({ adapters, fallbackAdapter = null, store, tracker, scenarios = new Map() }) {
    this.adapters = adapters;
    this.fallbackAdapter = fallbackAdapter;
    this.store = store;
    this.tracker = tracker;
    this.scenarios = scenarios; // regionId -> scenario id
    this.status = new Map();    // regionId -> [{ adapter, ok, ms, count | error }]
  }

  async pollRegion(region, now = new Date()) {
    const status = [];
    const collected = [];

    for (const adapter of this.adapters) {
      const t0 = Date.now();
      try {
        const ms = await adapter.fetch(region, { now });
        collected.push(...ms.map((m) => ({ ...m, source: m.source ?? adapter.name })));
        status.push({ adapter: adapter.name, ok: true, ms: Date.now() - t0, count: ms.length });
      } catch (err) {
        // One failing source must not stop the others (resilience requirement).
        status.push({ adapter: adapter.name, ok: false, ms: Date.now() - t0, error: err.message });
      }
    }

    if (this.fallbackAdapter) {
      const have = new Set(collected.map((m) => m.metric));
      const missing = METRIC_ORDER.filter((m) => !have.has(m));
      if (missing.length) {
        const fb = await this.fallbackAdapter.fetch(region, { now });
        collected.push(...fb.filter((m) => missing.includes(m.metric)).map((m) => ({ ...m, source: 'simulated-fallback' })));
        status.push({ adapter: 'fallback', ok: true, ms: 0, count: missing.length, filled: missing });
      }
    }

    const scenarioId = this.scenarios.get(region.id);
    if (scenarioId && scenarioId !== 'normal') {
      collected.push(...scenarioMeasurements(scenarioId, now, region));
      status.push({ adapter: 'scenario', ok: true, ms: 0, scenario: scenarioId });
    }

    this.store.add(region.id, collected, now);
    this.status.set(region.id, status);

    const latest = this.store.currentValues(region.id, METRIC_ORDER);
    this.tracker.update(region, evaluate(latest), now);
    return { collected, status };
  }

  async pollAll(regions, now = new Date()) {
    for (const region of regions) await this.pollRegion(region, now);
  }
}
