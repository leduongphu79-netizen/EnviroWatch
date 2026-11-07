// Regions on the map. Coordinates are used by Open-Meteo and WAQI geo lookups,
// and to place a marker on /map. country is just a short label for the popup / ranking list.
export const REGIONS = [
  // Vietnam
  { id: 'hanoi',    name: 'Hanoi',             country: 'Vietnam',     lat: 21.0285, lon: 105.8542 },
  { id: 'hcmc',     name: 'Ho Chi Minh City',  country: 'Vietnam',     lat: 10.8231, lon: 106.6297 },
  { id: 'danang',   name: 'Da Nang',           country: 'Vietnam',     lat: 16.0544, lon: 108.2022 },
  { id: 'haiphong', name: 'Hai Phong',         country: 'Vietnam',     lat: 20.8449, lon: 106.6881 },
  { id: 'cantho',   name: 'Can Tho',           country: 'Vietnam',     lat: 10.0452, lon: 105.7469 },
  { id: 'hue',      name: 'Hue',               country: 'Vietnam',     lat: 16.4637, lon: 107.5909 },
  { id: 'nhatrang', name: 'Nha Trang',         country: 'Vietnam',     lat: 12.2388, lon: 109.1967 },
  { id: 'dalat',    name: 'Da Lat',            country: 'Vietnam',     lat: 11.9404, lon: 108.4583 },
  { id: 'halong',   name: 'Ha Long',           country: 'Vietnam',     lat: 20.9510, lon: 107.0787 },
  { id: 'vungtau',  name: 'Vung Tau',          country: 'Vietnam',     lat: 10.3460, lon: 107.0843 },
  { id: 'quynhon',  name: 'Quy Nhon',          country: 'Vietnam',     lat: 13.7829, lon: 109.2196 },
  { id: 'bmt',      name: 'Buon Ma Thuot',     country: 'Vietnam',     lat: 12.6667, lon: 108.0500 },
  { id: 'vinh',     name: 'Vinh',              country: 'Vietnam',     lat: 18.6792, lon: 105.6811 },
  // Southeast Asia + nearby
  { id: 'bangkok',  name: 'Bangkok',           country: 'Thailand',    lat: 13.7563, lon: 100.5018 },
  { id: 'jakarta',  name: 'Jakarta',           country: 'Indonesia',   lat: -6.2088, lon: 106.8456 },
  { id: 'manila',   name: 'Manila',            country: 'Philippines', lat: 14.5995, lon: 120.9842 },
  { id: 'kl',       name: 'Kuala Lumpur',      country: 'Malaysia',    lat: 3.1390,  lon: 101.6869 },
  { id: 'sg',       name: 'Singapore',         country: 'Singapore',   lat: 1.3521,  lon: 103.8198 },
  { id: 'pp',       name: 'Phnom Penh',        country: 'Cambodia',    lat: 11.5564, lon: 104.9282 },
  { id: 'yangon',   name: 'Yangon',            country: 'Myanmar',     lat: 16.8661, lon: 96.1951 },
  { id: 'hk',       name: 'Hong Kong',         country: 'China',       lat: 22.3193, lon: 114.1694 },
  { id: 'taipei',   name: 'Taipei',            country: 'Taiwan',      lat: 25.0330, lon: 121.5654 },
  { id: 'tokyo',    name: 'Tokyo',             country: 'Japan',       lat: 35.6762, lon: 139.6503 },
  { id: 'seoul',    name: 'Seoul',             country: 'South Korea', lat: 37.5665, lon: 126.9780 },
  { id: 'beijing',  name: 'Beijing',           country: 'China',       lat: 39.9042, lon: 116.4074 },
  { id: 'delhi',    name: 'Delhi',             country: 'India',       lat: 28.7041, lon: 77.1025 },
  { id: 'lahore',   name: 'Lahore',            country: 'Pakistan',    lat: 31.5204, lon: 74.3587 },
  { id: 'dhaka',    name: 'Dhaka',             country: 'Bangladesh',  lat: 23.8103, lon: 90.4125 },
];

export const regionById = (id) => REGIONS.find((r) => r.id === id);
