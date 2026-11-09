// @vitest-environment jsdom
import { flushPromises, mount, type VueWrapper } from '@vue/test-utils';
import { afterEach, describe, expect, it } from 'vitest';
import { createMemoryHistory } from 'vue-router';
import type { AlertRule, MetricInfo, Subscription } from '../../src/api/types';
import { ServicesKey } from '../../src/app/services';
import { createAppRouter } from '../../src/router';
import { describeRule, pruneSelection, selectableRules, toSubscriptionRequest } from '../../src/views/subscriptionForm';
import SubscriptionsView from '../../src/views/SubscriptionsView.vue';
import { alertRule, region, subscriptionAllRules, subscriptionWithRules } from '../fixtures/handoff';
import { jsonResponse, makeServices, type Call, type Handler } from '../helpers/services';

const critical: AlertRule = { ...alertRule, id: 'c', code: 'aqi-very-unhealthy', name: 'Very unhealthy air quality', severity: 'critical', conditions: [{ metric: 'aqi', comparator: '>=', threshold: 201 }] };
const composite: AlertRule = { ...alertRule, id: 'd', code: 'respiratory-risk', name: 'Respiratory risk', kind: 'composite', conditions: [{ metric: 'aqi', comparator: '>=', threshold: 101 }, { metric: 'humidity', comparator: '>=', threshold: 85 }] };
const RULES = [alertRule, critical, composite];
const pm: MetricInfo = { metric: 'aqi', label: 'AQI', short: 'AQI', unit: '', group: 'air', decimals: 0, standard: '', illustrative: false, note: null, bands: [] };
const humidity: MetricInfo = { ...pm, metric: 'humidity', short: 'Humidity', unit: '%' };
const problem = (code: string, status: number, headers: Record<string, string> = {}) => jsonResponse({ type: `https://envirowatch.local/problems/${code}`, title: code, status, detail: 'd', traceId: 't' }, status, headers);

function api(over: { list?: () => Subscription[]; put?: (path: string, init: RequestInit) => Response; del?: () => Response } = {}): Handler {
  return (path, init) => {
    if (path.endsWith('/environmental/regions')) {
      return jsonResponse([region, { ...region, slug: 'danang', name: 'Da Nang' }]);
    }

    if (path.endsWith('/alert-rules')) {
      return jsonResponse(RULES);
    }

    if (path.endsWith('/metrics')) {
      return jsonResponse({ groups: [], metrics: [pm, humidity] });
    }

    if (init.method === 'PUT') {
      return over.put ? over.put(path, init) : jsonResponse(subscriptionAllRules, 201);
    }

    if (init.method === 'DELETE') {
      return over.del ? over.del() : jsonResponse(null, 204);
    }

    return jsonResponse(over.list ? over.list() : []);
  };
}

async function mountView(handler: Handler) {
  const t = makeServices(handler);
  t.signIn();
  const router = createAppRouter(createMemoryHistory(), () => t.services.store.read());
  const wrapper = mount(SubscriptionsView, { attachTo: document.body, global: { plugins: [router], provide: { [ServicesKey as symbol]: t.services } } });
  await flushPromises();
  return { ...t, wrapper };
}

const puts = (calls: Call[]) => calls.filter(c => c.init.method === 'PUT');
const submit = async (wrapper: VueWrapper) => {
  await wrapper.find('form').trigger('submit');
  await flushPromises();
};
async function chooseRules(wrapper: VueWrapper) {
  await wrapper.findAll('input[type="checkbox"]')[0]!.setValue(false);
}

afterEach(() => {
  document.body.innerHTML = '';
});

describe('subscription form logic', () => {
  it('offers every rule at warning and only critical rules at critical', () => {
    expect(selectableRules(RULES, 'warning').map(r => r.code)).toEqual(['aqi-unhealthy', 'aqi-very-unhealthy', 'respiratory-risk']);
    expect(selectableRules(RULES, 'critical').map(r => r.code)).toEqual(['aqi-very-unhealthy']);
  });

  it('drops selections that can no longer trigger', () => {
    expect(pruneSelection(['aqi-unhealthy', 'aqi-very-unhealthy'], RULES, 'critical')).toEqual(['aqi-very-unhealthy']);
  });

  it('describes single and composite rules with symbols and units', () => {
    expect(describeRule(alertRule, [pm])).toBe('Unhealthy air quality (AQI ≥ 151)');
    expect(describeRule(composite, [pm, humidity])).toBe('Respiratory risk (AQI ≥ 101 and Humidity ≥ 85 %)');
  });

  it('falls back to the raw metric name without a catalogue', () => {
    expect(describeRule(alertRule, [])).toBe('Unhealthy air quality (aqi ≥ 151)');
  });

  it('sends null for all rules, and codes otherwise', () => {
    expect(toSubscriptionRequest({ minSeverity: 'warning', allRules: true, selected: ['x'], enabled: true })).toEqual({ minSeverity: 'warning', rules: null, enabled: true });
    expect(toSubscriptionRequest({ minSeverity: 'critical', allRules: false, selected: ['x'], enabled: false })).toEqual({ minSeverity: 'critical', rules: ['x'], enabled: false });
  });
});

describe('SubscriptionsView', () => {
  it('states that alerts only arrive from the moment of subscribing', async () => {
    const { wrapper } = await mountView(api());

    expect(wrapper.text()).toContain('only receive notifications for alerts raised while you are subscribed');
    wrapper.unmount();
  });

  it('has labelled controls and a legend for the rules', async () => {
    const { wrapper } = await mountView(api());

    expect(wrapper.find('label[for="sub-region"]').exists()).toBe(true);
    expect(wrapper.find('label[for="sub-severity"]').exists()).toBe(true);
    expect(wrapper.find('fieldset legend').text()).toBe('Alert rules');
    wrapper.unmount();
  });

  it('saves all rules by slug and says when it takes effect', async () => {
    const { wrapper, calls } = await mountView(api());

    await submit(wrapper);

    expect(puts(calls)[0]!.path).toBe('/api/identity/me/subscriptions/hanoi');
    expect(JSON.parse(String(puts(calls)[0]!.init.body))).toEqual({ minSeverity: 'warning', rules: null, enabled: true });
    expect(wrapper.find('[role="status"].saved').text()).toContain('take effect within a few seconds');
    wrapper.unmount();
  });

  it('reloads the list after saving', async () => {
    let list: Subscription[] = [];
    const { wrapper } = await mountView(api({ list: () => list, put: () => { list = [subscriptionAllRules]; return jsonResponse(subscriptionAllRules, 201); } }));

    await submit(wrapper);

    expect(wrapper.find('tbody').text()).toContain('Da Nang');
    expect(wrapper.find('tbody').text()).toContain('All rules');
    wrapper.unmount();
  });

  it('sends the chosen rule codes', async () => {
    const { wrapper, calls } = await mountView(api());
    await chooseRules(wrapper);

    await wrapper.find('input[value="respiratory-risk"]').setValue(true);
    await submit(wrapper);

    expect(JSON.parse(String(puts(calls)[0]!.init.body)).rules).toEqual(['respiratory-risk']);
    wrapper.unmount();
  });

  it('refuses an empty rule list without calling the server', async () => {
    const { wrapper, calls } = await mountView(api());
    await chooseRules(wrapper);

    await submit(wrapper);

    expect(puts(calls)).toEqual([]);
    expect(wrapper.find('#sub-rules-error').exists()).toBe(true);
    expect(wrapper.find('fieldset').attributes('aria-describedby')).toBe('sub-rules-error');
    wrapper.unmount();
  });

  it('disables warning rules at critical, and clears them', async () => {
    const { wrapper } = await mountView(api());
    await chooseRules(wrapper);
    await wrapper.find('input[value="aqi-unhealthy"]').setValue(true);

    await wrapper.find('#sub-severity').setValue('critical');

    const warning = wrapper.find('input[value="aqi-unhealthy"]');
    expect(warning.attributes('disabled')).toBeDefined();
    expect((warning.element as HTMLInputElement).checked).toBe(false);
    expect(wrapper.find('input[value="aqi-very-unhealthy"]').attributes('disabled')).toBeUndefined();
    wrapper.unmount();
  });

  it('shows ineffective-subscription beside the rules', async () => {
    const { wrapper } = await mountView(api({ put: () => problem('ineffective-subscription', 400) }));

    await submit(wrapper);

    expect(wrapper.find('#sub-rules-error').text()).toContain('minimum severity');
    expect(wrapper.find('.saved').exists()).toBe(false);
    wrapper.unmount();
  });

  it('shows a region error beside the region', async () => {
    const { wrapper } = await mountView(api({ put: () => problem('region-not-found', 404) }));

    await submit(wrapper);

    expect(wrapper.find('#sub-region-error').text()).toContain('not monitored');
    expect(wrapper.find('#sub-region').attributes('aria-invalid')).toBe('true');
    wrapper.unmount();
  });

  it('shows the limit at form level', async () => {
    const { wrapper } = await mountView(api({ put: () => problem('subscription-limit-reached', 409) }));

    await submit(wrapper);

    expect(wrapper.find('[role="alert"]').text()).toContain('limit of 10 regions');
    wrapper.unmount();
  });

  it('counts down and locks the form on 429', async () => {
    const { wrapper } = await mountView(api({ put: () => problem('too-many-requests', 429, { 'Retry-After': '60' }) }));

    await submit(wrapper);

    expect(wrapper.find('[role="alert"]').text()).toContain('Try again in 60 s.');
    expect(wrapper.find('button[type="submit"]').attributes('disabled')).toBeDefined();
    wrapper.unmount();
  });

  it('loads an existing subscription into the form for editing', async () => {
    const { wrapper } = await mountView(api({ list: () => [subscriptionWithRules] }));

    await wrapper.find('button[aria-label="Edit Da Nang"]').trigger('click');

    expect((wrapper.find('#sub-region').element as HTMLSelectElement).value).toBe('danang');
    expect((wrapper.find('input[value="aqi-unhealthy"]').element as HTMLInputElement).checked).toBe(true);
    wrapper.unmount();
  });

  it('removes a subscription by slug and reloads', async () => {
    let list = [subscriptionAllRules];
    const { wrapper, calls } = await mountView(api({ list: () => list, del: () => { list = []; return jsonResponse(null, 204); } }));

    await wrapper.find('button[aria-label="Remove Da Nang"]').trigger('click');
    await flushPromises();

    expect(calls.find(c => c.init.method === 'DELETE')!.path).toBe('/api/identity/me/subscriptions/danang');
    expect(wrapper.find('tbody').exists()).toBe(false);
    wrapper.unmount();
  });

  it('treats subscription-not-found on remove as already gone', async () => {
    const { wrapper, calls } = await mountView(api({ list: () => [subscriptionAllRules], del: () => problem('subscription-not-found', 404) }));
    const before = calls.filter(c => c.path.endsWith('/me/subscriptions')).length;

    await wrapper.find('button[aria-label="Remove Da Nang"]').trigger('click');
    await flushPromises();

    expect(calls.filter(c => c.path.endsWith('/me/subscriptions')).length).toBe(before + 1);
    expect(wrapper.find('[role="alert"]').exists()).toBe(false);
    wrapper.unmount();
  });

  it('shows Paused for a disabled subscription', async () => {
    const { wrapper } = await mountView(api({ list: () => [{ ...subscriptionAllRules, enabled: false }] }));

    expect(wrapper.find('tbody').text()).toContain('Paused');
    wrapper.unmount();
  });

  it('renders hostile names as text', async () => {
    const xss = '<img src=x onerror=alert(1)>';
    const { wrapper } = await mountView(api({ list: () => [{ ...subscriptionAllRules, region: { ...subscriptionAllRules.region, name: xss } }] }));

    expect(wrapper.find('tbody img').exists()).toBe(false);
    expect(wrapper.find('tbody').text()).toContain(xss);
    wrapper.unmount();
  });

  it('aborts its list request when leaving', async () => {
    const t = await mountView(api());
    const list = t.calls.find(c => c.path.endsWith('/me/subscriptions'))!;

    t.wrapper.unmount();

    expect((list.init.signal as AbortSignal).aborted).toBe(true);
  });
});
