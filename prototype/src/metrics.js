// Metric catalogue: unit, display precision and category bands.
// bands: [upperBoundInclusive, label, level]; level 0 (best) .. 5 (worst) drives the colour.
// Sources of the bands (illustrative, to be reviewed before final submission):
//   AQI            - US EPA AQI categories
//   PM2.5 / PM10   - US EPA breakpoints
//   NO2, SO2, O3   - European Air Quality Index (hourly) bands
//   CO             - illustrative bands (no single hourly standard)
//   UV             - WHO UV index categories
//   Temperature, humidity, rainfall, wind, noise - common comfort / intensity scales

const INF = Infinity;

export const METRICS = {
  aqi:  { label: 'Air Quality Index (US)', short: 'AQI', unit: '', group: 'air', decimals: 0,
          bands: [[50, 'Good', 0], [100, 'Moderate', 1], [150, 'Unhealthy for sensitive groups', 2], [200, 'Unhealthy', 3], [300, 'Very unhealthy', 4], [INF, 'Hazardous', 5]] },
  pm25: { label: 'PM2.5', short: 'PM2.5', unit: 'µg/m³', group: 'air', decimals: 1,
          bands: [[9.0, 'Good', 0], [35.4, 'Moderate', 1], [55.4, 'Unhealthy for sensitive groups', 2], [125.4, 'Unhealthy', 3], [225.4, 'Very unhealthy', 4], [INF, 'Hazardous', 5]] },
  pm10: { label: 'PM10', short: 'PM10', unit: 'µg/m³', group: 'air', decimals: 1,
          bands: [[54, 'Good', 0], [154, 'Moderate', 1], [254, 'Unhealthy for sensitive groups', 2], [354, 'Unhealthy', 3], [424, 'Very unhealthy', 4], [INF, 'Hazardous', 5]] },
  co:   { label: 'Carbon monoxide (CO)', short: 'CO', unit: 'µg/m³', group: 'air', decimals: 0,
          bands: [[4000, 'Good', 0], [10000, 'Moderate', 1], [15000, 'Poor', 2], [30000, 'Very poor', 3], [INF, 'Extremely poor', 4]] },
  no2:  { label: 'Nitrogen dioxide (NO₂)', short: 'NO₂', unit: 'µg/m³', group: 'air', decimals: 1,
          bands: [[40, 'Good', 0], [90, 'Fair', 1], [120, 'Moderate', 2], [230, 'Poor', 3], [340, 'Very poor', 4], [INF, 'Extremely poor', 5]] },
  so2:  { label: 'Sulphur dioxide (SO₂)', short: 'SO₂', unit: 'µg/m³', group: 'air', decimals: 1,
          bands: [[100, 'Good', 0], [200, 'Fair', 1], [350, 'Moderate', 2], [500, 'Poor', 3], [750, 'Very poor', 4], [INF, 'Extremely poor', 5]] },
  o3:   { label: 'Ozone (O₃)', short: 'O₃', unit: 'µg/m³', group: 'air', decimals: 1,
          bands: [[50, 'Good', 0], [100, 'Fair', 1], [130, 'Moderate', 2], [240, 'Poor', 3], [380, 'Very poor', 4], [INF, 'Extremely poor', 5]] },
  temperature: { label: 'Temperature', short: 'Temp', unit: '°C', group: 'weather', decimals: 1,
          bands: [[15, 'Cool', 0], [28, 'Comfortable', 0], [33, 'Warm', 1], [38, 'Hot', 3], [INF, 'Extreme heat', 5]] },
  humidity: { label: 'Relative humidity', short: 'Humidity', unit: '%', group: 'weather', decimals: 0,
          bands: [[30, 'Dry', 1], [60, 'Comfortable', 0], [80, 'Humid', 1], [INF, 'Very humid', 2]] },
  uv:   { label: 'UV index', short: 'UV', unit: '', group: 'weather', decimals: 1,
          bands: [[2.9, 'Low', 0], [5.9, 'Moderate', 1], [7.9, 'High', 2], [10.9, 'Very high', 3], [INF, 'Extreme', 5]] },
  rainfall: { label: 'Rainfall', short: 'Rain', unit: 'mm', group: 'weather', decimals: 1,
          bands: [[0, 'No rain', 0], [2.5, 'Light', 1], [7.6, 'Moderate', 2], [50, 'Heavy', 3], [INF, 'Violent', 5]] },
  wind: { label: 'Wind speed', short: 'Wind', unit: 'km/h', group: 'weather', decimals: 1,
          bands: [[19.9, 'Light', 0], [38.9, 'Moderate', 1], [61.9, 'Strong', 2], [88.9, 'Gale', 4], [INF, 'Storm', 5]] },
  noise: { label: 'Noise level', short: 'Noise', unit: 'dB', group: 'noise', decimals: 0,
          bands: [[55, 'Quiet', 0], [70, 'Moderate', 1], [85, 'Loud', 2], [100, 'Very loud (harmful)', 4], [INF, 'Dangerous', 5]] },
};

export const METRIC_ORDER = Object.keys(METRICS);

export const GROUPS = [
  { id: 'air', label: 'Air quality' },
  { id: 'weather', label: 'Weather & sun' },
  { id: 'noise', label: 'Noise' },
];

export function round(value, decimals) {
  const f = 10 ** decimals;
  return Math.round(value * f) / f;
}

export function classify(metric, value) {
  const def = METRICS[metric];
  if (!def || typeof value !== 'number' || Number.isNaN(value)) return { label: 'Unknown', level: 0 };
  for (const [max, label, level] of def.bands) {
    if (value <= max) return { label, level };
  }
  const last = def.bands[def.bands.length - 1];
  return { label: last[1], level: last[2] };
}

// US EPA AQI computed from PM2.5 (2024 breakpoints). Used by the simulator so AQI and PM2.5 stay consistent.
const PM25_BREAKPOINTS = [
  [0.0, 9.0, 0, 50], [9.1, 35.4, 51, 100], [35.5, 55.4, 101, 150],
  [55.5, 125.4, 151, 200], [125.5, 225.4, 201, 300], [225.5, 325.4, 301, 500],
];

export function pm25ToAqi(concentration) {
  const c = Math.floor(Math.max(0, concentration) * 10) / 10; // truncate to 0.1 as EPA does
  for (const [cLo, cHi, iLo, iHi] of PM25_BREAKPOINTS) {
    if (c <= cHi) return Math.round(((iHi - iLo) / (cHi - cLo)) * (c - cLo) + iLo);
  }
  return 500;
}
