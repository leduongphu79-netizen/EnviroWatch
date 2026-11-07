// One-shot console view: node src/cli.js [region] [scenario]
//   regions:   hcmc | hanoi | danang      scenarios: normal | pollution-humid | heatwave | storm | loud-event
import { createApp } from './app.js';
import { METRICS, METRIC_ORDER, classify, GROUPS } from './metrics.js';
import { SCENARIOS } from './scenarios.js';

const [regionId = 'hcmc', scenarioId = 'normal'] = process.argv.slice(2);
const app = createApp(process.env, { log: () => {} });
const region = app.regions.find((r) => r.id === regionId);
if (!region) { console.error(`Unknown region "${regionId}". Use: ${app.regions.map((r) => r.id).join(', ')}`); process.exit(1); }
if (!SCENARIOS[scenarioId]) { console.error(`Unknown scenario "${scenarioId}". Use: ${Object.keys(SCENARIOS).join(', ')}`); process.exit(1); }

app.scenarios.set(region.id, scenarioId);
const { status } = await app.ingestor.pollRegion(region, new Date());

const pad = (s, n) => String(s).padEnd(n);
console.log(`\nEnviroWatch prototype | mode=${app.mode} | ${region.name} | scenario=${scenarioId} (${SCENARIOS[scenarioId].label})\n`);
const current = app.store.current(region.id, METRIC_ORDER);
for (const g of GROUPS) {
  console.log(`  ${g.label.toUpperCase()}`);
  for (const c of current.filter((x) => METRICS[x.metric].group === g.id)) {
    const def = METRICS[c.metric];
    const cat = classify(c.metric, c.value);
    console.log(`    ${pad(def.label, 26)} ${pad(`${c.value.toFixed(def.decimals)} ${def.unit}`.trim(), 14)} ${pad(cat.label, 32)} [${c.source}]`);
  }
}

const active = app.tracker.activeFor(region.id);
console.log(`\n  ALERTS (${active.length})`);
if (!active.length) console.log('    none');
for (const a of active) {
  const cond = a.conditions.map((c) => `${METRICS[c.metric].short} ${c.op} ${c.value} (now ${c.actual})`).join('  AND  ');
  console.log(`    [${a.severity}] ${a.composite ? 'COMPOSITE ' : ''}${a.name}\n        when: ${cond}\n        advice: ${a.advice}`);
}

console.log('\n  DATA SOURCES');
for (const s of status) console.log(`    ${pad(s.adapter, 18)} ${s.ok ? 'ok' : 'FAILED'}  ${s.error ?? (s.count !== undefined ? `${s.count} readings` : s.scenario ?? '')}`);
console.log('');
