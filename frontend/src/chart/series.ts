// Bien doi du lieu lich su cho bieu do va tom tat a11y. Khong phu thuoc uPlot de test duoc tren Node.
import type { HistoryPoint } from '../api/types';

/** Server bo bucket rong: khoang cach lon hon muc nay nghia la thieu du lieu, khong duoc noi thang. */
export const GAP_FACTOR = 1.5;

export interface ChartSeries {
  /** Giay Unix, tang dan. */
  t: number[];
  avg: (number | null)[];
  min: (number | null)[];
  max: (number | null)[];
}

/** Doc chu ky ISO-8601 cua `bucket`: PT15M, PT30M, PT1H, PT3H, PT6H. */
export function parseBucketMs(bucket: string): number | null {
  const match = /^PT(\d+)([MH])$/.exec(bucket);
  if (match === null) {
    return null;
  }

  const amount = Number(match[1]);
  return amount * (match[2] === 'H' ? 3_600_000 : 60_000);
}

function byTime(points: readonly HistoryPoint[]): HistoryPoint[] {
  return [...points].sort((a, b) => Date.parse(a.t) - Date.parse(b.t));
}

export function buildSeries(points: readonly HistoryPoint[], bucketMs: number): ChartSeries {
  const series: ChartSeries = { t: [], avg: [], min: [], max: [] };
  let previous: number | null = null;

  for (const point of byTime(points)) {
    const time = Date.parse(point.t);
    if (previous !== null && time - previous > GAP_FACTOR * bucketMs) {
      series.t.push((previous + bucketMs) / 1000);
      series.avg.push(null);
      series.min.push(null);
      series.max.push(null);
    }

    series.t.push(time / 1000);
    series.avg.push(point.avg);
    series.min.push(point.min);
    series.max.push(point.max);
    previous = time;
  }

  return series;
}

export interface SummaryInfo {
  label: string;
  unit: string;
  decimals: number;
  regionName: string;
  periodLabel: string;
}

export function formatValue(value: number, decimals: number, unit: string): string {
  const text = value.toFixed(decimals);
  return unit === '' ? text : `${text} ${unit}`;
}

/** Noi dung cua `aria-label`: nguoi khong thay bieu do van co duoc dieu chinh yeu. */
export function summarizeHistory(points: readonly HistoryPoint[], info: SummaryInfo): string {
  const subject = `${info.label} in ${info.regionName}`;
  const ordered = byTime(points);
  const last = ordered.at(-1);
  if (last === undefined) {
    return `${subject}: no data for the last ${info.periodLabel}.`;
  }

  const lowest = Math.min(...ordered.map(point => point.min));
  const highest = Math.max(...ordered.map(point => point.max));
  const format = (value: number) => formatValue(value, info.decimals, info.unit);
  return `${subject} over the last ${info.periodLabel}: lowest ${format(lowest)}, highest ${format(highest)}, latest ${format(last.avg)}.`;
}
