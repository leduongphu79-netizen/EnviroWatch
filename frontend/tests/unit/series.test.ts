import { describe, expect, it } from 'vitest';
import { buildChartOptions, toChartData } from '../../src/chart/options';
import { GAP_FACTOR, buildSeries, formatValue, parseBucketMs, summarizeHistory } from '../../src/chart/series';
import type { HistoryPoint } from '../../src/api/types';

const BUCKET = 900_000;
const start = Date.UTC(2026, 10, 7, 13, 0, 0);
const at = (ms: number, avg = 100, min = avg - 1, max = avg + 1): HistoryPoint => ({ t: new Date(start + ms).toISOString(), avg, min, max, count: 1 });
const seconds = (ms: number) => (start + ms) / 1000;

describe('parseBucketMs', () => {
  it.each([
    ['PT15M', 900_000],
    ['PT30M', 1_800_000],
    ['PT1H', 3_600_000],
    ['PT3H', 10_800_000],
    ['PT6H', 21_600_000],
  ])('reads %s', (bucket, ms) => {
    expect(parseBucketMs(bucket)).toBe(ms);
  });

  it.each([[''], ['15m'], ['P1D'], ['PT1S'], ['PTM']])('rejects %j', bucket => {
    expect(parseBucketMs(bucket)).toBeNull();
  });
});

describe('buildSeries', () => {
  it('uses 1.5 times the bucket as the gap threshold', () => {
    expect(GAP_FACTOR).toBe(1.5);
  });

  it('converts to Unix seconds and keeps the values', () => {
    const series = buildSeries([at(0, 101, 98, 104)], BUCKET);

    expect(series).toEqual({ t: [seconds(0)], avg: [101], min: [98], max: [104] });
  });

  it('inserts nothing for consecutive buckets', () => {
    expect(buildSeries([at(0), at(BUCKET), at(2 * BUCKET)], BUCKET).avg).not.toContain(null);
  });

  it('inserts nothing at exactly 1.5 times the bucket', () => {
    expect(buildSeries([at(0), at(1.5 * BUCKET)], BUCKET).avg).not.toContain(null);
  });

  it('inserts a null just above 1.5 times the bucket', () => {
    const series = buildSeries([at(0), at(1.5 * BUCKET + 1)], BUCKET);

    expect(series.avg).toEqual([100, null, 100]);
  });

  it('breaks every series at the same place, one bucket after the last point', () => {
    const series = buildSeries([at(0), at(4 * BUCKET)], BUCKET);

    expect(series.t).toEqual([seconds(0), seconds(BUCKET), seconds(4 * BUCKET)]);
    expect(series.avg[1]).toBeNull();
    expect(series.min[1]).toBeNull();
    expect(series.max[1]).toBeNull();
  });

  it('handles several gaps', () => {
    const series = buildSeries([at(0), at(3 * BUCKET), at(4 * BUCKET), at(9 * BUCKET)], BUCKET);

    expect(series.avg.filter(v => v === null)).toHaveLength(2);
  });

  it('scales the threshold with the bucket', () => {
    expect(buildSeries([at(0), at(3_600_000)], 3_600_000).avg).not.toContain(null);
    expect(buildSeries([at(0), at(3_600_000)], BUCKET).avg).toContain(null);
  });

  it('sorts points that arrive out of order', () => {
    expect(buildSeries([at(BUCKET, 2), at(0, 1)], BUCKET).avg).toEqual([1, 2]);
  });

  it('returns empty series for no points', () => {
    expect(buildSeries([], BUCKET)).toEqual({ t: [], avg: [], min: [], max: [] });
  });

  it('keeps a real zero', () => {
    expect(buildSeries([at(0, 0, 0, 0)], BUCKET).avg).toEqual([0]);
  });
});

describe('summarizeHistory', () => {
  const info = { label: 'AQI', unit: '', decimals: 0, regionName: 'Hanoi', periodLabel: '24 hours' };

  it('states the lowest, highest and latest values', () => {
    const text = summarizeHistory([at(0, 101, 98, 104), at(BUCKET, 95, 90, 120), at(2 * BUCKET, 97, 96, 99)], info);

    expect(text).toBe('AQI in Hanoi over the last 24 hours: lowest 90, highest 120, latest 97.');
  });

  it('takes latest from the most recent point even if out of order', () => {
    expect(summarizeHistory([at(BUCKET, 50), at(0, 200)], info)).toContain('latest 50');
  });

  it('adds the unit and rounds to the metric decimals', () => {
    const text = summarizeHistory([at(0, 28.59, 28.14, 29.06)], { ...info, label: 'Temperature', unit: '°C', decimals: 1 });

    expect(text).toContain('lowest 28.1 °C');
    expect(text).toContain('highest 29.1 °C');
    expect(text).toContain('latest 28.6 °C');
  });

  it('leaves no stray space for an empty unit', () => {
    expect(summarizeHistory([at(0, 5, 5, 5)], { ...info, decimals: 1 })).toContain('lowest 5.0,');
  });

  it('says so when there is no data', () => {
    expect(summarizeHistory([], info)).toBe('AQI in Hanoi: no data for the last 24 hours.');
  });
});

describe('formatValue', () => {
  it('applies decimals and unit', () => {
    expect(formatValue(101.33333333333333, 0, '')).toBe('101');
    expect(formatValue(48.16, 1, 'µg/m³')).toBe('48.2 µg/m³');
  });
});

describe('buildChartOptions', () => {
  it('uses a time axis and never bridges gaps', () => {
    const options = buildChartOptions(600, 'AQI', '');

    expect(options.scales?.['x']?.time).toBe(true);
    for (const series of options.series.slice(1)) {
      expect(series.spanGaps).toBe(false);
    }
  });

  it('draws the band between highest and lowest', () => {
    expect(buildChartOptions(600, 'AQI', '').bands?.[0]?.series).toEqual([3, 2]);
  });

  it('labels the axis with the unit only when there is one', () => {
    expect(buildChartOptions(600, 'AQI', '').axes?.[1]?.label).toBe('AQI');
    expect(buildChartOptions(600, 'PM2.5', 'µg/m³').axes?.[1]?.label).toBe('PM2.5 (µg/m³)');
  });

  it('orders the data to match the series', () => {
    expect(toChartData({ t: [1], avg: [2], min: [3], max: [4] })).toEqual([[1], [2], [3], [4]]);
  });
});
