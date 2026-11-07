import { derivePollutants, hash, mulberry32 } from './adapters/simulated.js';
import { round, METRICS } from './metrics.js';

// Demo scenarios: force a set of metrics to a known situation so alert rules can be shown on demand.
export const SCENARIOS = {
  normal:            { label: 'Normal day', description: 'Baseline data, no override.', set: null },
  'pollution-humid': { label: 'Pollution + high humidity', description: 'PM2.5 98 µg/m³ with 93% humidity.', set: { pm25: 98, temperature: 29, humidity: 93, wind: 4 } },
  heatwave:          { label: 'Heatwave', description: '38 °C, UV 11.5, humid.', set: { temperature: 38, humidity: 72, uv: 11.5 } },
  storm:             { label: 'Storm', description: 'Strong wind and heavy rain.', set: { wind: 64, rainfall: 14, humidity: 96, temperature: 24 } },
  'loud-event':      { label: 'Loud event', description: 'Noise at 93 dB.', set: { noise: 93 } },
};

export function scenarioMeasurements(id, now, region) {
  const sc = SCENARIOS[id];
  if (!sc || !sc.set) return [];
  const rnd = mulberry32(hash(`${region.id}:${id}:${Math.floor(now.getTime() / 1000)}`));
  const jitter = (v) => v * (1 + (rnd() - 0.5) * 0.04); // ±2 % so charts are not flat
  const values = {};
  for (const [metric, v] of Object.entries(sc.set)) values[metric] = jitter(v);
  if (values.pm25 !== undefined) Object.assign(values, derivePollutants(values.pm25, rnd));
  return Object.entries(values).map(([metric, value]) => ({
    metric,
    value: round(value, METRICS[metric].decimals + 1),
    source: 'scenario',
  }));
}
