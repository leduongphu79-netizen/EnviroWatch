// Kieu viet tay tu DTO cua backend (ResponseModels.cs / RequestModels.cs) va docs/frontend-handoff.md.
// Backend khong co OpenAPI. tests/fixtures/handoff.ts ep cac vi du da goi that phai khop cac kieu nay luc build.

export type Role = 'user' | 'developer' | 'admin';
export type Severity = 'warning' | 'critical';
export type AccountStatus = 'active' | 'disabled';

// ---- Identity ----

export interface Profile {
  id: string;
  email: string;
  displayName: string;
  role: Role;
  createdAt: string;
}

export interface TokenResponse {
  accessToken: string;
  tokenType: 'Bearer';
  expiresIn: number;
  accessTokenExpiresAt: string;
  refreshToken: string;
  refreshTokenExpiresAt: string;
  user: Profile;
}

export interface RegisterRequest {
  email: string;
  password: string;
  displayName: string;
}

export interface LoginRequest {
  email: string;
  password: string;
}

export interface ChangePasswordRequest {
  currentPassword: string;
  newPassword: string;
}

export interface RegionRef {
  id: string;
  slug: string;
  name: string;
  country: string;
}

export interface RuleRef {
  id: string;
  code: string;
  name: string;
  severity: Severity;
}

export interface RuleCondition {
  metric: string;
  comparator: string;
  threshold: number;
}

export interface AlertRule {
  id: string;
  code: string;
  name: string;
  severity: Severity;
  kind: 'single' | 'composite';
  conditions: RuleCondition[];
}

export interface Subscription {
  region: RegionRef;
  minSeverity: Severity;
  /** `null` nghia la moi luat. */
  rules: RuleRef[] | null;
  enabled: boolean;
  createdAt: string;
  updatedAt: string;
}

export interface SubscriptionRequest {
  minSeverity?: Severity;
  /** Thieu hoac `null` nghia la moi luat; `[]` bi server tu choi. */
  rules?: string[] | null;
  enabled?: boolean;
}

export interface ApiKeyInfo {
  id: string;
  name: string;
  prefix: string;
  scopes: string[];
  createdAt: string;
  lastUsedAt: string | null;
  revokedAt: string | null;
}

export interface CreatedApiKey {
  id: string;
  name: string;
  prefix: string;
  /** Chi xuat hien o phan hoi luc tao. Khong bao gio luu vao storage. */
  key: string;
  scopes: string[];
  createdAt: string;
}

export interface AdminUser {
  id: string;
  email: string;
  displayName: string;
  role: Role;
  status: AccountStatus;
  createdAt: string;
  disabledAt: string | null;
  disabledBy: string | null;
  disabledReason: string | null;
}

export interface Page<T> {
  items: T[];
  page: number;
  pageSize: number;
  total: number;
}

// ---- Environmental ----

export interface Region extends RegionRef {
  lat: number;
  lon: number;
}

export interface Category {
  label: string;
  /** `null` chi voi "No data". */
  level: number | null;
  color: string;
}

export interface MetricBand {
  /** `null` la vo cung. */
  upTo: number | null;
  label: string;
  level: number;
  color: string;
}

export interface MetricGroup {
  id: string;
  label: string;
}

export interface MetricInfo {
  metric: string;
  label: string;
  short: string;
  /** Chuoi rong voi `aqi` va `uv`. */
  unit: string;
  group: string;
  decimals: number;
  standard: string;
  illustrative: boolean;
  note: string | null;
  bands: MetricBand[];
}

export interface MetricsResponse {
  groups: MetricGroup[];
  metrics: MetricInfo[];
}

export interface CurrentMetric {
  metric: string;
  label: string;
  short: string;
  unit: string;
  value: number | null;
  display: string | null;
  recordedAt: string | null;
  source: string | null;
  stale: boolean | null;
  category: Category | null;
}

export interface CurrentResponse {
  region: RegionRef;
  updatedAt: string | null;
  metrics: CurrentMetric[];
}

export interface HistoryPoint {
  t: string;
  avg: number;
  min: number;
  max: number;
  count: number;
}

export interface HistoryResponse {
  region: RegionRef;
  metric: string;
  unit: string;
  hours: number;
  bucket: string;
  from: string;
  to: string;
  points: HistoryPoint[];
}

export interface MapEntry extends Region {
  aqi: number | null;
  aqiRecordedAt: string | null;
  category: Category;
  pm25: number | null;
  temperature: number | null;
  humidity: number | null;
  wind: number | null;
  windDirection: { degrees: number; simulated: true };
  /** Hien luon `null`: chua co so, khong phai 0. */
  activeAlerts: number | null;
}

export interface FireHotspot {
  id: string;
  lat: number;
  lon: number;
  brightness: number;
  frp: number;
  zone: string;
}

export interface FiresResponse {
  generatedFor: string;
  hotspots: FireHotspot[];
  simulated: true;
  source: string;
}

// ---- Notifications ----

export interface NotificationCondition {
  metric: string;
  name: string;
  unit: string;
  value: number;
  threshold: number;
  comparator: string;
}

export interface NotificationItem {
  id: string;
  kind: 'single' | 'composite';
  severity: Severity;
  title: string;
  /** Van ban thuan nhieu dong. */
  body: string;
  region: { slug: string; name: string; country: string };
  rule: { id: string; code: string; name: string };
  conditions: NotificationCondition[];
  advice: string;
  since: string;
  createdAt: string;
  readAt: string | null;
}

export interface NotificationPage {
  items: NotificationItem[];
  nextCursor: string | null;
}

export interface UnreadCount {
  unread: number;
  capped: boolean;
}

export interface MarkAllReadResponse {
  marked: number;
}
