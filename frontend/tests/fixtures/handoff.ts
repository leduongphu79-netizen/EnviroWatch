// Vi du da goi that qua Gateway, sao tu docs/frontend-handoff.md (nhan [da kiem]). Token la cho giu cho, khong phai token that.
// `satisfies` lam cac vi du nay thanh kiem tra kieu: types.ts lech khoi hinh dang that thi `vue-tsc` do.
import type {
  AdminUser,
  AlertRule,
  ApiKeyInfo,
  CreatedApiKey,
  CurrentResponse,
  FiresResponse,
  HistoryResponse,
  MapEntry,
  MarkAllReadResponse,
  NotificationItem,
  NotificationPage,
  Profile,
  Region,
  Subscription,
  TokenResponse,
  UnreadCount,
} from '../../src/api/types';

export const profile = {
  id: '0973c197-e975-4835-b1ab-818a091ecabb',
  email: 'fe-doc1@test.invalid',
  displayName: 'FE Doc',
  role: 'user',
  createdAt: '2026-11-08T16:41:14.260942+00:00',
} satisfies Profile;

export const tokenResponse = {
  accessToken: '<access-token>',
  tokenType: 'Bearer',
  expiresIn: 900,
  accessTokenExpiresAt: '2026-11-08T16:56:14.7539875+00:00',
  refreshToken: 'ewr_placeholder',
  refreshTokenExpiresAt: '2026-11-15T16:41:14.7539875+00:00',
  user: profile,
} satisfies TokenResponse;

export const subscriptionAllRules = {
  region: { id: 'b0000001-0000-4000-8000-000000000003', slug: 'danang', name: 'Da Nang', country: 'Vietnam' },
  minSeverity: 'warning',
  rules: null,
  enabled: true,
  createdAt: '2026-11-08T16:41:41.290992+00:00',
  updatedAt: '2026-11-08T16:41:41.290992+00:00',
} satisfies Subscription;

export const subscriptionWithRules = {
  ...subscriptionAllRules,
  rules: [
    { id: 'a1000001-0000-4000-8000-000000000001', code: 'aqi-unhealthy', name: 'Unhealthy air quality', severity: 'warning' },
    { id: 'a1000002-0000-4000-8000-000000000001', code: 'respiratory-risk', name: 'Respiratory risk (polluted + humid air)', severity: 'warning' },
  ],
  updatedAt: '2026-11-08T16:41:41.437673+00:00',
} satisfies Subscription;

export const alertRule = {
  id: 'a1000001-0000-4000-8000-000000000001',
  code: 'aqi-unhealthy',
  name: 'Unhealthy air quality',
  severity: 'warning',
  kind: 'single',
  conditions: [{ metric: 'aqi', comparator: '>=', threshold: 151 }],
} satisfies AlertRule;

export const apiKey = {
  id: '2f2a0190-7617-4353-8d38-3773539b7968',
  name: 'docs key',
  prefix: 'ewk_placeholder',
  scopes: ['read'],
  createdAt: '2026-11-08T16:45:24.482442+00:00',
  lastUsedAt: null,
  revokedAt: null,
} satisfies ApiKeyInfo;

export const createdApiKey = {
  id: '2f2a0190-7617-4353-8d38-3773539b7968',
  name: 'docs key',
  prefix: 'ewk_placeholder',
  key: 'ewk_placeholder.secret-placeholder',
  scopes: ['read'],
  createdAt: '2026-11-08T16:45:24.4824421+00:00',
} satisfies CreatedApiKey;

export const adminUser = {
  id: 'b2cd51bd-6a2e-48b4-afad-09f87b74c4ea',
  email: 'fe-doc3@test.invalid',
  displayName: 'FE Doc Three',
  role: 'user',
  status: 'disabled',
  createdAt: '2026-11-08T16:45:34.965318+00:00',
  disabledAt: '2026-11-08T16:45:35.693256+00:00',
  disabledBy: '137401d5-aac8-479a-b604-64643e6822f5',
  disabledReason: 'docs test',
} satisfies AdminUser;

export const region = {
  id: 'b0000001-0000-4000-8000-000000000001',
  slug: 'hanoi',
  name: 'Hanoi',
  country: 'Vietnam',
  lat: 21.0285,
  lon: 105.8542,
} satisfies Region;

export const current = {
  region: { id: 'b0000001-0000-4000-8000-000000000001', slug: 'hanoi', name: 'Hanoi', country: 'Vietnam' },
  updatedAt: '2026-11-07T13:53:20.277207+00:00',
  metrics: [
    {
      metric: 'aqi',
      label: 'Air Quality Index (US)',
      short: 'AQI',
      unit: '',
      value: 95,
      display: '95',
      recordedAt: '2026-11-07T13:53:20.277207+00:00',
      source: 'simulated',
      stale: true,
      category: { label: 'Moderate', level: 1, color: '#b78900' },
    },
  ],
} satisfies CurrentResponse;

export const history = {
  region: { id: 'b0000001-0000-4000-8000-000000000001', slug: 'hanoi', name: 'Hanoi', country: 'Vietnam' },
  metric: 'aqi',
  unit: '',
  hours: 48,
  bucket: 'PT15M',
  from: '2026-11-06T16:43:22.261149+00:00',
  to: '2026-11-08T16:43:22.261149+00:00',
  points: [
    { t: '2026-11-07T13:00:00+00:00', avg: 101, min: 98, max: 104, count: 2 },
    { t: '2026-11-07T13:15:00+00:00', avg: 101.33333333333333, min: 98, max: 104, count: 6 },
  ],
} satisfies HistoryResponse;

export const mapEntry = {
  id: 'b0000001-0000-4000-8000-000000000001',
  slug: 'hanoi',
  name: 'Hanoi',
  country: 'Vietnam',
  lat: 21.0285,
  lon: 105.8542,
  aqi: 95,
  aqiRecordedAt: '2026-11-07T13:53:20.277207+00:00',
  category: { label: 'Moderate', level: 1, color: '#b78900' },
  pm25: 32.7,
  temperature: 28.59,
  humidity: 62.5,
  wind: 7.09,
  windDirection: { degrees: 326, simulated: true },
  activeAlerts: null,
} satisfies MapEntry;

export const fires = {
  generatedFor: '2026-11-08',
  hotspots: [{ id: 'sumatra-0', lat: -1.419825374148786, lon: 102.41645881533623, brightness: 347, frp: 30, zone: 'sumatra' }],
  simulated: true,
  source: 'simulated-firms',
} satisfies FiresResponse;

export const notification = {
  id: 'a1bec449-2332-42de-b276-35189b1e1923',
  kind: 'single',
  severity: 'warning',
  title: '[EnviroWatch] WARNING: Unhealthy air quality in Da Nang',
  body: 'Unhealthy air quality has been detected in Da Nang, Vietnam.\n\n  Severity:  Warning\n  Since:     2026-11-08 10:10 UTC\n  Reading:   AQI 170 (threshold >= 151)\n\nWhat to do: Limit prolonged outdoor activity; sensitive groups should stay indoors.',
  region: { slug: 'danang', name: 'Da Nang', country: 'Vietnam' },
  rule: { id: 'a1000001-0000-4000-8000-000000000001', code: 'aqi-unhealthy', name: 'Unhealthy air quality' },
  conditions: [{ metric: 'aqi', name: 'AQI', unit: '', value: 170, threshold: 151, comparator: '>=' }],
  advice: 'Limit prolonged outdoor activity; sensitive groups should stay indoors.',
  since: '2026-11-08T10:10:00Z',
  createdAt: '2026-11-08T16:42:02.360474Z',
  readAt: null,
} satisfies NotificationItem;

export const notificationPage = { items: [notification], nextCursor: null } satisfies NotificationPage;
export const unreadCount = { unread: 3, capped: false } satisfies UnreadCount;
export const markAllRead = { marked: 2 } satisfies MarkAllReadResponse;

const problemBase = 'https://envirowatch.local/problems/';

/** Than loi nguyen van tu cac lan goi that. */
export const problems = {
  invalidRegion: {
    type: `${problemBase}invalid-region`,
    title: 'Invalid region',
    status: 400,
    detail: "Region must be a lowercase slug (for example 'hanoi') or a GUID in the form xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx.",
    traceId: '0HNPTMSAPAL0U:00000009',
  },
  tooManyRequests: {
    type: `${problemBase}too-many-requests`,
    title: 'Too many requests',
    status: 429,
    detail: 'Too many requests. Wait for the number of seconds in the Retry-After header before trying again.',
    traceId: 'eca5bf84b49e4e7db12097e1a13805ad',
  },
  tooManyAttempts: {
    type: `${problemBase}too-many-attempts`,
    title: 'Too many attempts',
    status: 429,
    detail: 'Too many attempts. Wait before trying again.',
    traceId: '0HNPTMSAN4M78:0000001B',
  },
  gatewayUnauthorized: {
    type: `${problemBase}unauthorized`,
    title: 'Unauthorized',
    status: 401,
    detail: 'The supplied credentials are missing, invalid or expired.',
    traceId: 'cadf4d2f5bfa46e3861b6bbf12e46647',
  },
  identityUnauthorized: {
    type: `${problemBase}unauthorized`,
    title: 'Unauthorized',
    status: 401,
    detail: 'A valid access token is required.',
    traceId: '0HNPTMSAN4M78:00000008',
  },
  invalidRefreshToken: {
    type: `${problemBase}invalid-refresh-token`,
    title: 'Invalid refresh token',
    status: 401,
    detail: 'The refresh token is invalid, expired or revoked. Sign in again.',
    traceId: '0HNPTMSAN4M78:00000006',
  },
  invalidCredentials: {
    type: `${problemBase}invalid-credentials`,
    title: 'Invalid credentials',
    status: 401,
    detail: 'Email or password is incorrect.',
    traceId: '0HNPTMSAN4M78:0000001F',
  },
  forbidden: {
    type: `${problemBase}forbidden`,
    title: 'Forbidden',
    status: 403,
    detail: 'Your role does not allow this operation.',
    traceId: '3a2d993dc6f048de931fe8a0e1963b66',
  },
  notificationNotFound: {
    type: `${problemBase}notification-not-found`,
    title: 'Notification not found',
    status: 404,
    detail: 'You have no notification with this identifier.',
    traceId: '0HNPTMSAR7UHN:00000008',
  },
  credentialNotAccepted: {
    type: `${problemBase}credential-not-accepted`,
    title: 'Credential not accepted',
    status: 401,
    detail: 'API keys are only accepted on the environmental data endpoints. Use a bearer token here.',
    traceId: '0bd8f5cc1ff04013bb603557910666fa',
  },
} as const;
