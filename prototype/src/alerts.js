// Alert rules: single-metric and composite (several conditions must hold at once).
// In the full system these live in the Alert Service and are evaluated on every MeasurementRecorded event.

const OPS = {
  '>=': (a, b) => a >= b,
  '>': (a, b) => a > b,
  '<=': (a, b) => a <= b,
  '<': (a, b) => a < b,
};

export const RULES = [
  // ---- single-metric ----
  { id: 'aqi-unhealthy',   name: 'Unhealthy air quality',   severity: 'warning',  all: [{ metric: 'aqi', op: '>=', value: 151 }],
    advice: 'Limit prolonged outdoor activity; sensitive groups should stay indoors.' },
  { id: 'aqi-very-unhealthy', name: 'Very unhealthy air quality', severity: 'critical', all: [{ metric: 'aqi', op: '>=', value: 201 }],
    advice: 'Avoid outdoor activity and wear a certified mask if you must go out.' },
  { id: 'uv-very-high',    name: 'Very high UV index',      severity: 'warning',  all: [{ metric: 'uv', op: '>=', value: 8 }],
    advice: 'Use sunscreen, a hat and sunglasses; avoid midday sun.' },
  { id: 'extreme-heat',    name: 'Extreme heat',            severity: 'warning',  all: [{ metric: 'temperature', op: '>=', value: 35 }],
    advice: 'Stay hydrated and avoid strenuous outdoor work.' },
  { id: 'harmful-noise',   name: 'Harmful noise level',     severity: 'warning',  all: [{ metric: 'noise', op: '>=', value: 85 }],
    advice: 'Prolonged exposure can damage hearing; use ear protection.' },
  { id: 'strong-wind',     name: 'Strong wind',             severity: 'warning',  all: [{ metric: 'wind', op: '>=', value: 62 }],
    advice: 'Secure loose objects and avoid exposed areas.' },
  { id: 'heavy-rain',      name: 'Heavy rain',              severity: 'warning',  all: [{ metric: 'rainfall', op: '>=', value: 7.6 }],
    advice: 'Expect flooding on low-lying roads; allow extra travel time.' },

  // ---- composite (cross-metric) ----
  { id: 'respiratory-risk', name: 'Respiratory risk (polluted + humid air)', severity: 'warning',
    all: [{ metric: 'aqi', op: '>=', value: 101 }, { metric: 'humidity', op: '>=', value: 85 }],
    advice: 'Humid, polluted air is harder on the lungs; people with asthma or COPD should stay indoors.' },
  { id: 'heat-stress',      name: 'Heat stress (hot + humid)', severity: 'warning',
    all: [{ metric: 'temperature', op: '>=', value: 33 }, { metric: 'humidity', op: '>=', value: 70 }],
    advice: 'Sweat evaporates poorly in humid heat; rest in shade and drink water often.' },
  { id: 'sun-and-heat',     name: 'Outdoor exertion risk (strong sun + heat)', severity: 'warning',
    all: [{ metric: 'uv', op: '>=', value: 8 }, { metric: 'temperature', op: '>=', value: 33 }],
    advice: 'Postpone outdoor exercise until the evening.' },
  { id: 'storm',            name: 'Storm conditions (wind + rain)', severity: 'critical',
    all: [{ metric: 'wind', op: '>=', value: 38 }, { metric: 'rainfall', op: '>=', value: 2.5 }],
    advice: 'Avoid travelling if possible; stay away from trees and signs.' },
];

// latest: { metric: value }. Returns the rules whose conditions all hold.
export function evaluate(latest, rules = RULES) {
  const triggered = [];
  for (const rule of rules) {
    const results = rule.all.map((c) => {
      const actual = latest[c.metric];
      return { ...c, actual, met: typeof actual === 'number' && OPS[c.op](actual, c.value) };
    });
    if (results.every((r) => r.met)) {
      triggered.push({
        ruleId: rule.id,
        name: rule.name,
        severity: rule.severity,
        composite: rule.all.length > 1,
        advice: rule.advice,
        conditions: results.map(({ metric, op, value, actual }) => ({ metric, op, value, actual })),
      });
    }
  }
  return triggered;
}

// Tracks which alerts are active per region so a continuing condition raises ONE event (deduplication),
// and emits a "resolved" event when it clears. Mirrors what AlertTriggered would carry over RabbitMQ.
export class AlertTracker {
  constructor({ onRaised = () => {}, maxEvents = 200 } = {}) {
    this.active = new Map(); // `${region}:${ruleId}` -> alert
    this.events = [];
    this.seq = 0;
    this.onRaised = onRaised;
    this.maxEvents = maxEvents;
  }

  update(region, triggered, now = new Date()) {
    const seen = new Set();
    for (const alert of triggered) {
      const key = `${region.id}:${alert.ruleId}`;
      seen.add(key);
      const existing = this.active.get(key);
      if (existing) {
        existing.conditions = alert.conditions; // refresh actual values, no new event
      } else {
        const record = { ...alert, region: region.id, regionName: region.name, since: now.getTime() };
        this.active.set(key, record);
        const ev = { id: ++this.seq, type: 'raised', ts: now.getTime(), ...record };
        this.#push(ev);
        this.onRaised(ev);
      }
    }
    for (const [key, alert] of [...this.active]) {
      if (alert.region === region.id && !seen.has(key)) {
        this.active.delete(key);
        this.#push({ id: ++this.seq, type: 'resolved', ts: now.getTime(), ...alert });
      }
    }
  }

  activeFor(regionId) {
    return [...this.active.values()].filter((a) => a.region === regionId);
  }

  recent(regionId = null, limit = 30) {
    return this.events.filter((e) => !regionId || e.region === regionId).slice(0, limit);
  }

  #push(ev) {
    this.events.unshift(ev);
    if (this.events.length > this.maxEvents) this.events.length = this.maxEvents;
  }
}
