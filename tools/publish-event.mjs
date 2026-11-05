#!/usr/bin/env node
// Publish thủ công một event của EnviroWatch.Contracts lên RabbitMQ qua Management HTTP API,
// bọc trong envelope MassTransit (application/vnd.masstransit+json) — để kiểm chứng Bước 3 mà không
// cần viết producer. Không phụ thuộc package nào (Node ≥ 18, dùng fetch có sẵn).
//
// KHÔNG chứa bí mật: user/pass RabbitMQ lấy từ biến môi trường RABBITMQ_USER / RABBITMQ_PASSWORD của
// shell (mặc định guest/guest như .env.example). Script KHÔNG đọc file .env và không bao giờ in mật khẩu.
//
// Ví dụ:
//   node tools/publish-event.mjs alert --region hanoi --rule aqi-unhealthy --value 162 --threshold 151
//   node tools/publish-event.mjs composite --region hanoi --rule respiratory-risk --cond aqi:162:101 --cond humidity:92:85
//   node tools/publish-event.mjs measurement --region hanoi --metric aqi --value 162
//   node tools/publish-event.mjs alert --region hanoi --rule aqi-unhealthy --value 162 --threshold 151 \
//        --timestamp 2026-11-05T08:15:00Z --repeat 3          # cùng payload, 3 message (MessageId khác nhau)
//   node tools/publish-event.mjs alert --json '{"regionId":"...","ruleId":"...",...}'   # payload tùy ý (camelCase)
//   thêm --dry-run để chỉ in envelope, không gửi.
//
// Các bảng dưới đây là BẢN SAO của dữ liệu đông cứng (RegionCatalog, AlertRuleIds). Test
// tests/EnviroWatch.IntegrationTests/PublishScriptTablesTests đỏ nếu chúng lệch nhau.

import { randomUUID } from 'node:crypto';

// ---- RegionCatalog: slug theo đúng thứ tự, Guid = b0000001-0000-4000-8000-0000000000NN (NN thập phân) ----
const REGION_SLUGS = [
  'hanoi', 'hcmc', 'danang', 'haiphong', 'cantho', 'hue', 'nhatrang', 'dalat', 'halong', 'vungtau',
  'quynhon', 'bmt', 'vinh', 'bangkok', 'jakarta', 'manila', 'kl', 'sg', 'pp', 'yangon',
  'hk', 'taipei', 'tokyo', 'seoul', 'beijing', 'delhi', 'lahore', 'dhaka',
];
const regionId = (slug) => {
  const i = REGION_SLUGS.indexOf(slug);
  if (i < 0) fail(`Region '${slug}' không có trong RegionCatalog. Có: ${REGION_SLUGS.join(', ')}`);
  return `b0000001-0000-4000-8000-${String(i + 1).padStart(12, '0')}`;
};

// ---- AlertRuleIds (code → Guid, severity mặc định, metric của luật đơn) ----
const RULES = {
  'aqi-unhealthy':      { id: 'a1000001-0000-4000-8000-000000000001', severity: 'warning', metric: 'aqi' },
  'aqi-very-unhealthy': { id: 'a1000001-0000-4000-8000-000000000002', severity: 'critical', metric: 'aqi' },
  'uv-very-high':       { id: 'a1000001-0000-4000-8000-000000000003', severity: 'warning', metric: 'uv' },
  'extreme-heat':       { id: 'a1000001-0000-4000-8000-000000000004', severity: 'warning', metric: 'temperature' },
  'harmful-noise':      { id: 'a1000001-0000-4000-8000-000000000005', severity: 'warning', metric: 'noise' },
  'strong-wind':        { id: 'a1000001-0000-4000-8000-000000000006', severity: 'warning', metric: 'wind' },
  'heavy-rain':         { id: 'a1000001-0000-4000-8000-000000000007', severity: 'warning', metric: 'rainfall' },
  'respiratory-risk':   { id: 'a1000002-0000-4000-8000-000000000001', severity: 'warning' },
  'heat-stress':        { id: 'a1000002-0000-4000-8000-000000000002', severity: 'warning' },
  'sun-and-heat':       { id: 'a1000002-0000-4000-8000-000000000003', severity: 'warning' },
  'storm':              { id: 'a1000002-0000-4000-8000-000000000004', severity: 'critical' },
};
const rule = (code) => RULES[code] ?? fail(`Luật '${code}' không có. Có: ${Object.keys(RULES).join(', ')}`);

const TYPES = {
  alert: 'AlertTriggered',
  composite: 'CompositeAlertTriggered',
  measurement: 'MeasurementRecorded',
};
const UNITS = { aqi: '', pm25: 'µg/m³', pm10: 'µg/m³', co: 'µg/m³', no2: 'µg/m³', so2: 'µg/m³', o3: 'µg/m³',
  temperature: '°C', humidity: '%', uv: '', rainfall: 'mm', wind: 'km/h', noise: 'dB' };

function fail(msg) {
  console.error(`error: ${msg}`);
  process.exit(2);
}

function parseArgs(argv) {
  const [type, ...rest] = argv;
  const opts = { cond: [] };
  for (let i = 0; i < rest.length; i++) {
    const a = rest[i];
    if (!a.startsWith('--')) fail(`Tham số lạ '${a}'`);
    const key = a.slice(2);
    if (key === 'dry-run' || key === 'help') { opts[key] = true; continue; }
    const value = rest[++i];
    if (value === undefined) fail(`Thiếu giá trị cho --${key}`);
    if (key === 'cond') opts.cond.push(value); else opts[key] = value;
  }
  return { type, opts };
}

function num(name, v) {
  const n = Number(v);
  if (v === undefined || !Number.isFinite(n)) fail(`--${name} phải là số (nhận '${v}')`);
  return n;
}

function buildMessage(type, o) {
  if (o.json) {
    try { return JSON.parse(o.json); } catch (e) { fail(`--json không phải JSON hợp lệ: ${e.message}`); }
  }
  const timestamp = o.timestamp ? new Date(o.timestamp) : new Date();
  if (Number.isNaN(timestamp.getTime())) fail(`--timestamp không hợp lệ: '${o.timestamp}'`);
  const region = regionId(o.region ?? fail('Thiếu --region <slug>'));

  if (type === 'measurement') {
    const metric = o.metric ?? fail('Thiếu --metric');
    if (!(metric in UNITS)) fail(`Metric '${metric}' không có trong EnviroMetrics`);
    return { regionId: region, metric, value: num('value', o.value), unit: o.unit ?? UNITS[metric],
      source: o.source ?? 'manual', timestamp: timestamp.toISOString() };
  }

  const r = rule(o.rule ?? fail('Thiếu --rule <code>'));
  const severity = o.severity ?? r.severity;

  if (type === 'alert') {
    return { regionId: region, ruleId: r.id, severity, metric: o.metric ?? r.metric ?? fail('Luật composite: dùng lệnh composite'),
      value: num('value', o.value), threshold: num('threshold', o.threshold), timestamp: timestamp.toISOString() };
  }

  if (o.cond.length === 0) fail('Composite cần ít nhất một --cond metric:value:threshold[:comparator]');
  const conditions = o.cond.map((c) => {
    const [metric, value, threshold, comparator = '>='] = c.split(':');
    return { metric, value: num('cond value', value), threshold: num('cond threshold', threshold), comparator };
  });
  return { regionId: region, ruleId: r.id, severity, conditions, advice: o.advice ?? '', timestamp: timestamp.toISOString() };
}

function envelope(messageType, message, host) {
  const messageId = randomUUID();
  return {
    messageId,
    conversationId: randomUUID(),
    sourceAddress: `rabbitmq://${host}/tools_publish_event`,
    destinationAddress: `rabbitmq://${host}/${messageType}`,
    messageType: [`urn:message:${messageType}`],
    message,
    sentTime: new Date().toISOString(),
    headers: {},
    host: { machineName: 'tools', processName: 'publish-event.mjs', frameworkVersion: process.version },
  };
}

async function main() {
  const { type, opts } = parseArgs(process.argv.slice(2));
  if (!type || opts.help || !(type in TYPES)) {
    console.log('usage: node tools/publish-event.mjs <alert|composite|measurement> [options]  (xem đầu file)');
    process.exit(type && !opts.help ? 2 : 0);
  }

  const messageType = `EnviroWatch.Contracts.Events:${TYPES[type]}`;
  const message = buildMessage(type, opts);
  const repeat = opts.repeat ? Math.trunc(num('repeat', opts.repeat)) : 1;
  const api = (opts.api ?? process.env.RABBITMQ_MGMT_URL ?? 'http://localhost:15672').replace(/\/$/, '');
  const vhost = opts.vhost ?? '/';
  const user = process.env.RABBITMQ_USER ?? 'guest';
  const pass = process.env.RABBITMQ_PASSWORD ?? 'guest';
  const auth = 'Basic ' + Buffer.from(`${user}:${pass}`).toString('base64');
  const url = `${api}/api/exchanges/${encodeURIComponent(vhost)}/${encodeURIComponent(messageType)}/publish`;

  console.log(`exchange=${messageType} vhost=${vhost} repeat=${repeat}`);
  console.log(`message=${JSON.stringify(message)}`);

  for (let n = 1; n <= repeat; n++) {
    const env = envelope(messageType, message, new URL(api).hostname);
    if (opts['dry-run']) {
      console.log(JSON.stringify(env, null, 2));
      continue;
    }
    const res = await fetch(url, {
      method: 'POST',
      headers: { 'content-type': 'application/json', authorization: auth },
      body: JSON.stringify({
        properties: { content_type: 'application/vnd.masstransit+json', delivery_mode: 2, message_id: env.messageId },
        routing_key: '',
        payload: JSON.stringify(env),
        payload_encoding: 'string',
      }),
    });
    if (res.status === 404) fail(`Exchange '${messageType}' chưa tồn tại ở vhost '${vhost}' (consumer chưa từng khởi động?)`);
    if (!res.ok) fail(`HTTP ${res.status} từ Management API`);
    const body = await res.json();
    console.log(`#${n} messageId=${env.messageId} routed=${body.routed}`);
    if (!body.routed) process.exitCode = 1;
  }
}

main().catch((e) => fail(e.message));
