import type { CurrentMetric } from '../api/types';

/** Dong "—": `null` nghia la chua co so, khong phai 0 (handoff §7.3). */
export const NO_VALUE = '—';

export function formatActiveAlerts(count: number | null): string {
  return count === null ? NO_VALUE : String(count);
}

export function formatDateTime(iso: string): string {
  return new Intl.DateTimeFormat(undefined, {
    month: 'short',
    day: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
    timeZoneName: 'short',
  }).format(new Date(iso));
}

/** Moi so do hien co deu cu. Metric chua co so (`stale: null`) khong tinh; khong co so nao thi khong phai "cu" ma la "chua co". */
export function allMetricsStale(metrics: readonly CurrentMetric[]): boolean {
  const withReading = metrics.filter(metric => metric.value !== null);
  return withReading.length > 0 && withReading.every(metric => metric.stale === true);
}
