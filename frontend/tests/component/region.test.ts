// @vitest-environment jsdom
import { flushPromises, mount } from '@vue/test-utils';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { nextTick } from 'vue';
import { createMemoryHistory } from 'vue-router';
import type { CurrentMetric, CurrentResponse, HistoryResponse, MetricsResponse } from '../../src/api/types';
import { ServicesKey } from '../../src/app/services';
import MetricCard from '../../src/components/MetricCard.vue';
import TrendChart from '../../src/components/TrendChart.vue';
import { createAppRouter } from '../../src/router';
import RegionView from '../../src/views/RegionView.vue';
import { current as currentFixture, history as historyFixture } from '../fixtures/handoff';
import { jsonResponse, makeServices, type Call, type Handler } from '../helpers/services';

interface FakeChart {
  options: { axes: Array<{ label?: string }> };
  data: unknown[];
  destroyed: boolean;
  setData: ReturnType<typeof vi.fn>;
  setSize: ReturnType<typeof vi.fn>;
}

const charts = vi.hoisted(() => [] as unknown[]);

// jsdom khong co canvas nen uPlot that khong chay duoc o day. Ve that kiem o Buoc 3b.
vi.mock('uplot', () => ({
  default: class {
    options: unknown;
    data: unknown[];
    destroyed = false;
    setData = vi.fn();
    setSize = vi.fn();

    constructor(options: unknown, data: unknown[]) {
      this.options = options;
      this.data = data;
      charts.push(this);
    }

    destroy() {
      this.destroyed = true;
    }
  },
}));

const lastChart = () => charts.at(-1) as FakeChart;

const base = currentFixture.metrics[0]!;
const metric = (over: Partial<CurrentMetric> = {}): CurrentMetric => ({ ...base, ...over });
const noReading = metric({ value: null, display: null, recordedAt: null, source: null, stale: null, category: null });

const XSS = '<img src=x onerror="window.__pwned=1">';
const NAMES = ['aqi', 'pm25', 'pm10', 'co', 'no2', 'so2', 'o3', 'temperature', 'humidity', 'uv', 'rainfall', 'wind', 'noise'];
const allMetrics = (stale: boolean): CurrentMetric[] => NAMES.map(name => metric({ metric: name, label: name.toUpperCase(), stale }));
const currentOf = (metrics: CurrentMetric[], name = 'Hanoi'): CurrentResponse => ({ ...currentFixture, region: { ...currentFixture.region, name }, metrics });
const catalogResponse: MetricsResponse = {
  groups: [{ id: 'air', label: 'Air quality' }, { id: 'weather', label: 'Weather & sun' }],
  metrics: NAMES.map((name, i) => ({ metric: name, label: name, short: name, unit: '', group: i < 7 ? 'air' : 'weather', decimals: name === 'rainfall' ? 1 : 0, standard: 's', illustrative: false, note: name === 'rainfall' ? 'Approximately the average mm per hour; not total rainfall.' : null, bands: [] })),
};
const problem = (code: string, status: number) => jsonResponse({ type: `https://envirowatch.local/problems/${code}`, title: code, status, detail: 'd', traceId: 't' }, status);

function route(over: { current?: () => Response | Promise<Response>; history?: (path: string) => Response | Promise<Response> } = {}): Handler {
  return path => {
    if (path.includes('/history')) {
      return over.history ? over.history(path) : jsonResponse(historyFixture);
    }

    if (path.endsWith('/current')) {
      return over.current ? over.current() : jsonResponse(currentOf(allMetrics(false)));
    }

    return jsonResponse(catalogResponse);
  };
}

async function mountRegion(handler: Handler, slug = 'hanoi') {
  const t = makeServices(handler);
  const router = createAppRouter(createMemoryHistory(), () => null);
  await router.push(`/regions/${slug}`);
  await router.isReady();
  const wrapper = mount(RegionView, { attachTo: document.body, props: { slug }, global: { plugins: [router], provide: { [ServicesKey as symbol]: t.services } } });
  await flushPromises();
  return { ...t, wrapper };
}

const historyCalls = (calls: Call[]) => calls.filter(c => c.path.includes('/history'));

beforeEach(() => {
  charts.length = 0;
});

afterEach(() => {
  document.body.innerHTML = '';
});

describe('MetricCard', () => {
  it('shows the formatted display value, unit, category, source', () => {
    const wrapper = mount(MetricCard, { props: { metric: metric({ value: 48.16, display: '48.2', unit: 'µg/m³', label: 'PM10', stale: false }) } });

    expect(wrapper.find('.value').text()).toBe('48.2µg/m³');
    expect(wrapper.text()).not.toContain('48.16');
    expect(wrapper.find('.chip').text()).toBe('Moderate');
    expect(wrapper.text()).toContain('simulated');
    expect(wrapper.find('h3').text()).toBe('PM10');
  });

  it('renders no unit element for an empty unit', () => {
    const wrapper = mount(MetricCard, { props: { metric: metric({ unit: '' }) } });

    expect(wrapper.find('.unit').exists()).toBe(false);
    expect(wrapper.find('.value').text()).toBe('95');
  });

  it('shows a dash and No data for a null value', () => {
    const wrapper = mount(MetricCard, { props: { metric: { ...noReading, unit: 'µg/m³' } } });

    expect(wrapper.find('.value').text()).toBe('—');
    expect(wrapper.find('.unit').exists()).toBe(false);
    expect(wrapper.find('.chip').text()).toBe('No data');
    expect(wrapper.find('.source').exists()).toBe(false);
  });

  it('shows a real zero, not a dash', () => {
    const wrapper = mount(MetricCard, { props: { metric: metric({ value: 0, display: '0' }) } });

    expect(wrapper.find('.value').text()).toBe('0');
  });

  it('flags stale readings', () => {
    expect(mount(MetricCard, { props: { metric: metric({ stale: true }) } }).find('.stale').exists()).toBe(true);
    expect(mount(MetricCard, { props: { metric: metric({ stale: false }) } }).find('.stale').exists()).toBe(false);
    expect(mount(MetricCard, { props: { metric: noReading } }).find('.stale').exists()).toBe(false);
  });

  it.each([
    ['#2e7d32', 'rgb(255, 255, 255)'],
    ['#b78900', 'rgb(0, 0, 0)'],
    ['#e65100', 'rgb(0, 0, 0)'],
    ['#c62828', 'rgb(255, 255, 255)'],
    ['#6a1b9a', 'rgb(255, 255, 255)'],
    ['#4e342e', 'rgb(255, 255, 255)'],
    ['#9e9e9e', 'rgb(0, 0, 0)'],
  ])('uses readable text on the server colour %s', (color, text) => {
    const wrapper = mount(MetricCard, { props: { metric: metric({ category: { label: 'x', level: 1, color } }) } });
    const chip = wrapper.find('.chip').element as HTMLElement;

    expect(chip.style.color).toBe(text);
    expect(chip.style.background).not.toBe('');
  });

  it('renders hostile server text as text', () => {
    const wrapper = mount(MetricCard, { props: { metric: metric({ label: XSS, source: XSS, category: { label: XSS, level: 1, color: '#b78900' } }) } });

    expect(wrapper.find('img').exists()).toBe(false);
    expect(wrapper.text()).toContain(XSS);
  });
});

describe('TrendChart', () => {
  const series = { t: [1, 2], avg: [1, 2], min: [1, 2], max: [1, 2] };

  it('creates the chart with the data and destroys it on unmount', () => {
    const wrapper = mount(TrendChart, { props: { series, label: 'AQI', unit: '' } });

    expect(lastChart().data).toEqual([[1, 2], [1, 2], [1, 2], [1, 2]]);

    wrapper.unmount();
    expect(lastChart().destroyed).toBe(true);
  });

  it('updates in place when only the data changes', async () => {
    const wrapper = mount(TrendChart, { props: { series, label: 'AQI', unit: '' } });
    const chart = lastChart();

    await wrapper.setProps({ series: { t: [5], avg: [5], min: [5], max: [5] } });

    expect(charts).toHaveLength(1);
    expect(chart.setData).toHaveBeenCalledWith([[5], [5], [5], [5]]);
    wrapper.unmount();
  });

  it('rebuilds when the axis label changes', async () => {
    const wrapper = mount(TrendChart, { props: { series, label: 'AQI', unit: '' } });
    const first = lastChart();

    await wrapper.setProps({ label: 'PM2.5', unit: 'µg/m³' });

    expect(charts).toHaveLength(2);
    expect(first.destroyed).toBe(true);
    expect(lastChart().options.axes[1]!.label).toBe('PM2.5 (µg/m³)');
    wrapper.unmount();
  });
});

describe('RegionView', () => {
  it('shows 13 cards grouped by the catalogue, with the region as h1', async () => {
    const { wrapper } = await mountRegion(route());

    expect(wrapper.find('h1').text()).toBe('Hanoi');
    expect(wrapper.findAll('article')).toHaveLength(13);
    expect(wrapper.findAll('h2').map(h => h.text())).toEqual(['Air quality', 'Weather & sun', 'Trend']);
    wrapper.unmount();
  });

  it('sets the document title to the region', async () => {
    const { wrapper } = await mountRegion(route());

    expect(document.title).toBe('Hanoi · EnviroWatch');
    wrapper.unmount();
  });

  it('still shows the cards when the catalogue is unavailable', async () => {
    const handler = route();
    const { wrapper } = await mountRegion(path => (path.endsWith('/metrics') ? problem('upstream-unavailable', 502) : handler(path, {})));

    expect(wrapper.findAll('article')).toHaveLength(13);
    wrapper.unmount();
  });

  it('shows the out-of-date banner when all 13 are stale', async () => {
    const { wrapper } = await mountRegion(route({ current: () => jsonResponse(currentOf(allMetrics(true))) }));

    expect(wrapper.find('.stale-banner').text()).toContain('Data may be out of date');
    wrapper.unmount();
  });

  it('shows no banner when one metric is fresh', async () => {
    const metrics = allMetrics(true);
    metrics[0] = metric({ metric: 'aqi', stale: false });
    const { wrapper } = await mountRegion(route({ current: () => jsonResponse(currentOf(metrics)) }));

    expect(wrapper.find('.stale-banner').exists()).toBe(false);
    wrapper.unmount();
  });

  it.each([
    ['region-not-found', 404, 'nowhere'],
    ['invalid-region', 400, 'Hanoi'],
  ])('shows a contextual not-found page for %s', async (code, status, slug) => {
    const { wrapper } = await mountRegion(route({ current: () => problem(code, status), history: () => problem(code, status) }), slug);

    expect(wrapper.find('h1').text()).toBe('Region not found');
    expect(wrapper.text()).toContain(slug);
    expect(wrapper.find('a').attributes('href')).toBe('/');
    expect(wrapper.find('article').exists()).toBe(false);
    expect(wrapper.find('[role="alert"]').exists()).toBe(false);
    expect(document.title).toBe('Region not found · EnviroWatch');
    wrapper.unmount();
  });

  it('stops polling a region that does not exist', async () => {
    const { wrapper, world, calls } = await mountRegion(route({ current: () => problem('region-not-found', 404) }), 'nowhere');
    const before = calls.filter(c => c.path.endsWith('/current')).length;

    await world.clock.advance(5 * 60_000);

    expect(calls.filter(c => c.path.endsWith('/current')).length).toBe(before);
    wrapper.unmount();
  });

  it('renders a hostile slug as text', async () => {
    const { wrapper } = await mountRegion(route({ current: () => problem('invalid-region', 400) }), encodeURIComponent(XSS));

    expect(wrapper.find('img').exists()).toBe(false);
    wrapper.unmount();
  });

  it('encodes the slug in the request path', async () => {
    const { wrapper, calls } = await mountRegion(route({ current: () => problem('invalid-region', 400) }), 'a/b');

    expect(calls.some(c => c.path === '/api/environmental/regions/a%2Fb/current')).toBe(true);
    wrapper.unmount();
  });

  it('shows other errors with a reference', async () => {
    const { wrapper } = await mountRegion(route({ current: () => problem('upstream-unavailable', 502) }));

    expect(wrapper.find('[role="alert"]').text()).toContain('not reachable');
    wrapper.unmount();
  });

  it('requests AQI for 24 hours first', async () => {
    const { wrapper, calls } = await mountRegion(route());

    expect(historyCalls(calls)[0]!.path).toBe('/api/environmental/regions/hanoi/history?metric=aqi&hours=24');
    wrapper.unmount();
  });

  it('requests one metric at a time when the selector changes', async () => {
    const { wrapper, calls } = await mountRegion(route());
    await wrapper.findAll('select')[0]!.setValue('pm25');
    await flushPromises();

    expect(historyCalls(calls).at(-1)!.path).toBe('/api/environmental/regions/hanoi/history?metric=pm25&hours=24');
    expect(historyCalls(calls)).toHaveLength(2);
    wrapper.unmount();
  });

  it('requests the chosen period', async () => {
    const { wrapper, calls } = await mountRegion(route());

    await wrapper.findAll('select')[1]!.setValue('720');
    await flushPromises();

    expect(historyCalls(calls).at(-1)!.path).toContain('hours=720');
    wrapper.unmount();
  });

  it('offers exactly the three periods', async () => {
    const { wrapper } = await mountRegion(route());

    expect(wrapper.findAll('select')[1]!.findAll('option').map(o => o.attributes('value'))).toEqual(['24', '168', '720']);
    wrapper.unmount();
  });

  it('aborts the previous history request when the selection changes', async () => {
    const t = await mountRegion(route({ history: () => new Promise(() => undefined) }));
    const first = historyCalls(t.calls)[0]!.init.signal as AbortSignal;

    await t.wrapper.findAll('select')[0]!.setValue('pm25');

    expect(first.aborted).toBe(true);
    t.wrapper.unmount();
  });

  it('ignores a late answer for the previous selection', async () => {
    let releaseFirst = (_r: Response) => {};
    let n = 0;
    const later: HistoryResponse = { ...historyFixture, metric: 'pm25', points: [{ t: '2026-11-07T13:00:00+00:00', avg: 7, min: 7, max: 7, count: 1 }] };
    const t = await mountRegion(route({
      history: () => {
        n++;
        return n === 1 ? new Promise<Response>(resolve => (releaseFirst = resolve)) : jsonResponse(later);
      },
    }));

    await t.wrapper.findAll('select')[0]!.setValue('pm25');
    await flushPromises();
    releaseFirst(jsonResponse(historyFixture));
    await flushPromises();

    expect(t.wrapper.find('figure').attributes('aria-label')).toContain('latest 7');
    t.wrapper.unmount();
  });

  it('aborts in-flight requests when leaving the route', async () => {
    const t = await mountRegion(route({ history: () => new Promise(() => undefined), current: () => new Promise(() => undefined) }));
    const signals = t.calls.filter(c => /current|history/.test(c.path)).map(c => c.init.signal as AbortSignal);

    t.wrapper.unmount();

    expect(signals.length).toBeGreaterThanOrEqual(2);
    expect(signals.every(signal => signal.aborted)).toBe(true);
  });

  it('reloads and clears when the slug changes', async () => {
    const t = await mountRegion(route());

    await t.wrapper.setProps({ slug: 'hcmc' });
    await flushPromises();

    expect(t.calls.some(c => c.path === '/api/environmental/regions/hcmc/current')).toBe(true);
    expect(historyCalls(t.calls).at(-1)!.path).toContain('/regions/hcmc/');
    t.wrapper.unmount();
  });

  it('labels the chart figure with a summary', async () => {
    const { wrapper } = await mountRegion(route());
    const figure = wrapper.find('figure');

    expect(figure.attributes('role')).toBe('img');
    expect(figure.attributes('aria-label')).toMatch(/in Hanoi over the last 24 hours: lowest 98, highest 104, latest 101\./);
    wrapper.unmount();
  });

  it('draws the chart with a null where a bucket is missing', async () => {
    const gappy: HistoryResponse = {
      ...historyFixture,
      bucket: 'PT15M',
      points: [
        { t: '2026-11-07T13:00:00+00:00', avg: 1, min: 1, max: 1, count: 1 },
        { t: '2026-11-07T14:00:00+00:00', avg: 2, min: 2, max: 2, count: 1 },
      ],
    };
    const { wrapper } = await mountRegion(route({ history: () => jsonResponse(gappy) }));

    await vi.waitFor(() => expect(charts.length).toBeGreaterThan(0));

    expect((lastChart().data[1] as Array<number | null>)).toEqual([1, null, 2]);
    wrapper.unmount();
  });

  it('says so instead of drawing when the period is empty', async () => {
    const { wrapper } = await mountRegion(route({ history: () => jsonResponse({ ...historyFixture, points: [] }) }));

    expect(wrapper.find('figure').text()).toContain('No data for this period');
    expect(wrapper.find('figure').attributes('aria-label')).toContain('no data');
    expect(charts).toHaveLength(0);
    wrapper.unmount();
  });

  it('shows a real table on demand, with the same summary and rounded values', async () => {
    const { wrapper } = await mountRegion(route());
    const button = wrapper.findAll('button').find(b => b.text() === 'View as table')!;
    expect(button.attributes('aria-expanded')).toBe('false');
    expect(wrapper.find('table').exists()).toBe(false);

    await button.trigger('click');

    expect(button.text()).toBe('Hide table');
    expect(button.attributes('aria-expanded')).toBe('true');
    const table = wrapper.find('table');
    expect(table.find('caption').text()).toBe(wrapper.find('figure').attributes('aria-label'));
    expect(table.findAll('thead th').map(th => th.text())).toEqual(['Time', 'Average', 'Lowest', 'Highest', 'Samples']);
    expect(table.findAll('tbody tr')).toHaveLength(2);
    expect(table.findAll('tbody tr')[1]!.findAll('td').map(td => td.text())).toEqual(['101', '98', '104', '6']);
    wrapper.unmount();
  });

  it('shows the note of the selected metric', async () => {
    const { wrapper } = await mountRegion(route());
    expect(wrapper.text()).not.toContain('not total rainfall');

    await wrapper.findAll('select')[0]!.setValue('rainfall');
    await flushPromises();
    await nextTick();

    expect(wrapper.text()).toContain('not total rainfall');
    wrapper.unmount();
  });
});
