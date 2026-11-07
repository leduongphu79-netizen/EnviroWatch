import { REGIONS } from './regions.js';
import { Store } from './store.js';
import { AlertTracker } from './alerts.js';
import { Ingestor } from './ingestor.js';
import { SimulatedAdapter } from './adapters/simulated.js';
import { OpenMeteoAdapter } from './adapters/openMeteo.js';
import { WaqiAdapter } from './adapters/waqi.js';

// MODE=simulated (default): every metric comes from the simulator, 24 h of history is back-filled.
// MODE=live: Open-Meteo (+ WAQI if WAQI_TOKEN is set) + simulated noise; anything missing falls back to the simulator.
export function createApp(env = process.env, { log = console.log } = {}) {
  const mode = (env.MODE || 'simulated').toLowerCase();
  const store = new Store();
  const tracker = new AlertTracker({
    onRaised: (ev) => log(`[ALERT ${ev.severity.toUpperCase()}] ${ev.regionName}: ${ev.name}${ev.composite ? ' (composite)' : ''} -> would be sent by Notification Service`),
  });
  const scenarios = new Map();
  const sim = new SimulatedAdapter();

  let adapters;
  if (mode === 'live') {
    adapters = [new OpenMeteoAdapter()];
    if (env.WAQI_TOKEN) adapters.push(new WaqiAdapter({ token: env.WAQI_TOKEN }));
    adapters.push(new SimulatedAdapter({ name: 'simulated-noise', only: ['noise'] }));
  } else {
    adapters = [sim];
  }

  const ingestor = new Ingestor({
    adapters,
    fallbackAdapter: mode === 'live' ? sim : null,
    store, tracker, scenarios,
  });

  async function backfill(hours = 24, stepMinutes = 15) {
    if (mode !== 'simulated') return; // never mix simulated history into live charts
    const end = Date.now();
    for (let t = end - hours * 3600e3; t < end; t += stepMinutes * 60e3) {
      const at = new Date(t);
      for (const region of REGIONS) store.addHistory(region.id, await sim.fetch(region, { now: at }), at);
    }
  }

  return { mode, regions: REGIONS, store, tracker, scenarios, ingestor, backfill };
}
