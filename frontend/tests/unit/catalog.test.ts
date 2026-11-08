import { describe, expect, it, vi } from 'vitest';
import type { EnvironmentalApi } from '../../src/api/environmental';
import type { IdentityApi } from '../../src/api/identity';
import { Catalog } from '../../src/data/catalog';
import { NO_VALUE, allMetricsStale, formatActiveAlerts } from '../../src/data/format';
import { alertRule, current, region } from '../fixtures/handoff';

function build() {
  const regions = vi.fn(async () => [region]);
  const metrics = vi.fn(async () => ({ groups: [], metrics: [] }));
  const alertRules = vi.fn(async () => [alertRule]);
  const catalog = new Catalog({ regions, metrics } as unknown as EnvironmentalApi, { alertRules } as unknown as IdentityApi);
  return { catalog, regions, metrics, alertRules };
}

describe('Catalog', () => {
  it('loads each list once per page session', async () => {
    const { catalog, regions, metrics, alertRules } = build();

    await catalog.regions();
    await catalog.regions();
    await catalog.metrics();
    await catalog.metrics();
    await catalog.alertRules();
    await catalog.alertRules();

    expect(regions).toHaveBeenCalledTimes(1);
    expect(metrics).toHaveBeenCalledTimes(1);
    expect(alertRules).toHaveBeenCalledTimes(1);
  });

  it('shares one request between concurrent callers', async () => {
    const { catalog, regions } = build();

    await Promise.all([catalog.regions(), catalog.regions()]);

    expect(regions).toHaveBeenCalledTimes(1);
  });

  it('returns the data', async () => {
    const { catalog } = build();

    await expect(catalog.regions()).resolves.toEqual([region]);
  });

  it('does not remember a failure', async () => {
    const { catalog, regions } = build();
    regions.mockRejectedValueOnce(new Error('offline'));

    await expect(catalog.regions()).rejects.toThrow('offline');
    await expect(catalog.regions()).resolves.toEqual([region]);

    expect(regions).toHaveBeenCalledTimes(2);
  });
});

describe('formatActiveAlerts', () => {
  it('shows a dash for null, never 0', () => {
    expect(formatActiveAlerts(null)).toBe(NO_VALUE);
    expect(formatActiveAlerts(null)).not.toBe('0');
  });

  it('shows real numbers, including a real zero', () => {
    expect(formatActiveAlerts(3)).toBe('3');
    expect(formatActiveAlerts(0)).toBe('0');
  });
});

describe('allMetricsStale', () => {
  const metric = current.metrics[0]!;
  const noReading = { ...metric, value: null, display: null, recordedAt: null, source: null, stale: null, category: null };

  it('is true when all 13 are stale', () => {
    expect(allMetricsStale(Array.from({ length: 13 }, () => metric))).toBe(true);
  });

  it('is false when any one is fresh', () => {
    expect(allMetricsStale([...Array.from({ length: 12 }, () => metric), { ...metric, stale: false }])).toBe(false);
  });

  it('ignores metrics without a reading', () => {
    expect(allMetricsStale([metric, noReading])).toBe(true);
  });

  it('is false with no readings at all', () => {
    expect(allMetricsStale([noReading, noReading])).toBe(false);
    expect(allMetricsStale([])).toBe(false);
  });
});
