// @vitest-environment jsdom
import { flushPromises, mount, RouterLinkStub } from '@vue/test-utils';
import { DivIcon, Map as LeafletMap, TileLayer, divIcon, version } from 'leaflet';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { nextTick } from 'vue';
import { createMemoryHistory } from 'vue-router';
import type { FireHotspot, MapEntry } from '../../src/api/types';
import { ServicesKey } from '../../src/app/services';
import RankingList from '../../src/components/RankingList.vue';
import RegionMap from '../../src/components/RegionMap.vue';
import { createAqiMarkerElement, createFireElement, createFirePopupElement, createPopupElement, createWindElement } from '../../src/map/elements';
import { RegionMapController, TILE_ATTRIBUTION, TILE_URL } from '../../src/map/mapController';
import { createAppRouter } from '../../src/router';
import MapView from '../../src/views/MapView.vue';
import { fires as firesFixture, mapEntry } from '../fixtures/handoff';
import { jsonResponse, makeServices } from '../helpers/services';

const XSS = '<img src=x onerror="window.__pwned=1">';
const hostile: MapEntry = { ...mapEntry, name: XSS, country: XSS, category: { label: XSS, level: 1, color: '#b78900' } };

function assertNoInjection(root: Element): void {
  expect(root.querySelector('img[onerror], img[src="x"]')).toBeNull();
  expect((window as unknown as { __pwned?: number }).__pwned).toBeUndefined();
}

function container(): HTMLElement {
  const div = document.createElement('div');
  document.body.append(div);
  return div;
}

afterEach(() => {
  document.body.innerHTML = '';
  vi.restoreAllMocks();
});

describe('Leaflet contract relied on by the design', () => {
  it('is version 1.9.4', () => {
    expect(version).toBe('1.9.4');
  });

  it('divIcon takes an HTMLElement and appends that very node, without parsing a string', () => {
    const inner = document.createElement('span');
    inner.textContent = XSS;

    const icon = divIcon({ html: inner }).createIcon();

    expect(icon.firstChild).toBe(inner);
    expect(icon.querySelector('img')).toBeNull();
    expect(icon.textContent).toBe(XSS);
  });

  it('whereas a string would have become real markup, which is why strings are banned', () => {
    const icon = new DivIcon({ html: XSS.replace('onerror="window.__pwned=1"', '') }).createIcon();

    expect(icon.querySelector('img')).not.toBeNull();
  });

  it('bindPopup takes an HTMLElement and keeps it as the content node', () => {
    const controller = new RegionMapController(container(), { onOpenRegion: () => undefined, prefersReducedMotion: () => true });
    controller.updateRegions([mapEntry]);
    controller.focusRegion(mapEntry.slug);

    const content = document.querySelector('.leaflet-popup-content');

    expect(content?.querySelector('.map-popup')).not.toBeNull();
    controller.destroy();
  });
});

describe('marker and popup elements', () => {
  it('shows the rounded AQI on the server colour, with readable text', () => {
    const el = createAqiMarkerElement({ ...mapEntry, aqi: 94.6 });

    expect(el.textContent).toBe('95');
    expect(el.style.background).toBe('rgb(183, 137, 0)');
    expect(el.style.color).toBe('rgb(0, 0, 0)');
  });

  it('shows n/a without AQI', () => {
    const el = createAqiMarkerElement({ ...mapEntry, aqi: null, category: { label: 'No data', level: null, color: '#9e9e9e' } });

    expect(el.textContent).toBe('n/a');
  });

  it('never trusts a server colour', () => {
    const el = createAqiMarkerElement({ ...mapEntry, category: { label: 'x', level: 1, color: 'red;background:url(x)' } });

    expect(el.style.background).toBe('rgb(158, 158, 158)');
  });

  it('renders a hostile region name as text in the popup', () => {
    const popup = createPopupElement(hostile, () => undefined);
    document.body.append(popup);

    assertNoInjection(popup);
    expect(popup.textContent).toContain(XSS);
  });

  it('shows a dash for null active alerts, not zero', () => {
    const popup = createPopupElement(mapEntry, () => undefined);

    const row = [...popup.querySelectorAll('tr')].find(tr => tr.textContent?.includes('Active alerts'));
    expect(row?.querySelector('td')?.textContent).toBe('—');
  });

  it('shows dashes for missing values without a unit', () => {
    const popup = createPopupElement({ ...mapEntry, pm25: null, temperature: null, humidity: null }, () => undefined);

    expect(popup.textContent).not.toContain('µg');
    expect(popup.textContent).not.toContain('°C');
  });

  it('opens the region through the callback rather than a full page load', () => {
    const onOpen = vi.fn();
    const popup = createPopupElement(mapEntry, onOpen);
    const link = popup.querySelector('a')!;
    const click = new MouseEvent('click', { cancelable: true, bubbles: true });

    link.dispatchEvent(click);

    expect(link.getAttribute('href')).toBe('/regions/hanoi');
    expect(onOpen).toHaveBeenCalledWith('hanoi');
    expect(click.defaultPrevented).toBe(true);
  });

  it('encodes the slug in the link', () => {
    const popup = createPopupElement({ ...mapEntry, slug: 'a/b?c' }, () => undefined);

    expect(popup.querySelector('a')!.getAttribute('href')).toBe('/regions/a%2Fb%3Fc');
  });

  it('points the wind arrow where the wind blows to', () => {
    expect(createWindElement(326, 7).style.transform).toBe('rotate(146deg)');
    expect(createWindElement(90, null).style.transform).toBe('rotate(270deg)');
    expect(createWindElement(90, null).getAttribute('aria-hidden')).toBe('true');
  });

  it('caps the size of the wind arrow', () => {
    expect(createWindElement(0, 1000).style.fontSize).toBe('28px');
    expect(createWindElement(0, 0).style.fontSize).toBe('14px');
  });

  it('marks big fires', () => {
    expect(createFireElement(61).className).toContain('fire-dot-big');
    expect(createFireElement(60).className).not.toContain('fire-dot-big');
  });

  it('labels fire popups as simulated and renders the zone as text', () => {
    const fire: FireHotspot = { id: 'x', lat: 1, lon: 2, brightness: 300, frp: 10, zone: XSS };
    const popup = createFirePopupElement(fire);
    document.body.append(popup);

    expect(popup.textContent).toContain('simulated');
    assertNoInjection(popup);
  });
});

describe('RegionMapController', () => {
  function build(reduced = false, onOpenRegion: (slug: string) => void = () => undefined) {
    const root = container();
    const controller = new RegionMapController(root, { onOpenRegion, prefersReducedMotion: () => reduced });
    return { root, controller };
  }

  it('uses the OSM tile URL the policy asks for, with visible attribution', () => {
    const add = vi.spyOn(TileLayer.prototype, 'addTo');
    const { root, controller } = build();

    const layer = add.mock.contexts[0] as unknown as { _url: string; options: { attribution: string } };
    expect(TILE_URL).toBe('https://tile.openstreetmap.org/{z}/{x}/{y}.png');
    expect(layer._url).toBe(TILE_URL);
    expect(layer.options.attribution).toBe(TILE_ATTRIBUTION);
    expect(root.querySelector('.leaflet-control-attribution')?.textContent).toContain('OpenStreetMap');
    controller.destroy();
  });

  it('draws one marker per region, carrying its AQI', () => {
    const { root, controller } = build();

    controller.updateRegions([mapEntry, { ...mapEntry, slug: 'hcmc', name: 'HCMC', aqi: 68 }]);

    expect([...root.querySelectorAll('.marker-aqi')].map(e => e.textContent)).toEqual(['95', '68']);
    controller.destroy();
  });

  it('updates markers in place on refresh instead of adding more', () => {
    const { root, controller } = build();
    controller.updateRegions([mapEntry]);

    controller.updateRegions([{ ...mapEntry, aqi: 180 }]);

    expect([...root.querySelectorAll('.marker-aqi')].map(e => e.textContent)).toEqual(['180']);
    controller.destroy();
  });

  it('puts a hostile name into the marker title as text and injects nothing', () => {
    const { root, controller } = build();

    controller.updateRegions([hostile]);
    controller.focusRegion(hostile.slug);

    assertNoInjection(root);
    expect(root.querySelector<HTMLElement>('.leaflet-marker-icon')?.title).toBe(XSS);
    expect(root.querySelector('.leaflet-popup-content')?.textContent).toContain(XSS);
    controller.destroy();
  });

  it('keeps fire and wind layers off the map until asked', () => {
    const { root, controller } = build();
    controller.updateRegions([mapEntry]);
    controller.updateFires(firesFixture.hotspots);
    expect(root.querySelector('.wind-arrow')).toBeNull();
    expect(root.querySelector('.fire-dot')).toBeNull();

    controller.setLayerVisible('wind', true);
    controller.setLayerVisible('fires', true);
    expect(root.querySelector('.wind-arrow')).not.toBeNull();
    expect(root.querySelector('.fire-dot')).not.toBeNull();

    controller.setLayerVisible('wind', false);
    controller.setLayerVisible('fires', false);
    expect(root.querySelector('.wind-arrow')).toBeNull();
    expect(root.querySelector('.fire-dot')).toBeNull();
    controller.destroy();
  });

  it('does not stack wind arrows on refresh', () => {
    const { root, controller } = build();
    controller.setLayerVisible('wind', true);

    controller.updateRegions([mapEntry]);
    controller.updateRegions([mapEntry]);

    expect(root.querySelectorAll('.wind-arrow')).toHaveLength(1);
    controller.destroy();
  });

  it('flies to a region when motion is welcome', () => {
    const flyTo = vi.spyOn(LeafletMap.prototype, 'flyTo');
    const { controller } = build(false);
    controller.updateRegions([mapEntry]);

    controller.focusRegion(mapEntry.slug);

    expect(flyTo).toHaveBeenCalledTimes(1);
    controller.destroy();
  });

  it('never flies when prefers-reduced-motion is set', () => {
    const flyTo = vi.spyOn(LeafletMap.prototype, 'flyTo');
    const setView = vi.spyOn(LeafletMap.prototype, 'setView');
    const { controller } = build(true);
    controller.updateRegions([mapEntry]);
    setView.mockClear();

    controller.focusRegion(mapEntry.slug);

    expect(flyTo).not.toHaveBeenCalled();
    expect(setView).toHaveBeenCalledTimes(1);
    controller.destroy();
  });

  it('ignores an unknown region', () => {
    const flyTo = vi.spyOn(LeafletMap.prototype, 'flyTo');
    const { controller } = build();

    controller.focusRegion('nowhere');

    expect(flyTo).not.toHaveBeenCalled();
    controller.destroy();
  });

  it('removes the map on destroy', () => {
    const { root, controller } = build();

    controller.destroy();

    expect(root.querySelector('.leaflet-pane')).toBeNull();
  });
});

describe('RegionMap component', () => {
  function mountMap(matches: boolean) {
    window.matchMedia = vi.fn().mockReturnValue({ matches }) as unknown as typeof window.matchMedia;
    return mount(RegionMap, {
      attachTo: document.body,
      props: { entries: [mapEntry], fires: firesFixture.hotspots, showFires: false, showWind: false, focus: null },
    });
  }

  it('asks the browser about reduced motion', async () => {
    const flyTo = vi.spyOn(LeafletMap.prototype, 'flyTo');
    const wrapper = mountMap(true);

    await wrapper.setProps({ focus: { slug: 'hanoi' } });

    expect(window.matchMedia).toHaveBeenCalledWith('(prefers-reduced-motion: reduce)');
    expect(flyTo).not.toHaveBeenCalled();
    wrapper.unmount();
  });

  it('flies otherwise', async () => {
    const flyTo = vi.spyOn(LeafletMap.prototype, 'flyTo');
    const wrapper = mountMap(false);

    await wrapper.setProps({ focus: { slug: 'hanoi' } });

    expect(flyTo).toHaveBeenCalledTimes(1);
    wrapper.unmount();
  });

  it('follows the layer props', async () => {
    const wrapper = mountMap(false);

    await wrapper.setProps({ showWind: true, showFires: true });
    await nextTick();

    expect(wrapper.find('.wind-arrow').exists()).toBe(true);
    expect(wrapper.find('.fire-dot').exists()).toBe(true);
    wrapper.unmount();
  });

  it('redraws when new data arrives', async () => {
    const wrapper = mountMap(false);

    await wrapper.setProps({ entries: [{ ...mapEntry, aqi: 180 }] });

    expect(wrapper.find('.marker-aqi').text()).toBe('180');
    wrapper.unmount();
  });

  it('emits openRegion from a popup link', async () => {
    const wrapper = mountMap(false);
    await wrapper.setProps({ focus: { slug: 'hanoi' } });

    (wrapper.element.querySelector('.map-popup-link') as HTMLElement).click();

    expect(wrapper.emitted('openRegion')).toEqual([['hanoi']]);
    wrapper.unmount();
  });
});

describe('RankingList', () => {
  const entry = (i: number, aqi: number | null): MapEntry => ({ ...mapEntry, slug: `r${i}`, name: `Region ${String(i).padStart(2, '0')}`, aqi });
  const mountList = (entries: MapEntry[]) => mount(RankingList, { props: { entries }, global: { stubs: { RouterLink: RouterLinkStub } } });

  it('is a real table with a caption and column headers', () => {
    const wrapper = mountList([entry(1, 10)]);

    expect(wrapper.find('table caption').exists()).toBe(true);
    expect(wrapper.findAll('thead th[scope="col"]').length).toBeGreaterThan(3);
    expect(wrapper.find('tbody th[scope="row"]').exists()).toBe(true);
  });

  it('lists all 28 regions with real links, even those without AQI', () => {
    const entries = Array.from({ length: 28 }, (_, i) => entry(i, i % 7 === 0 ? null : i * 10));
    const wrapper = mountList(entries);

    const links = wrapper.findAllComponents(RouterLinkStub);
    expect(links).toHaveLength(28);
    expect(links[0]!.props('to')).toMatchObject({ name: 'region' });
  });

  it('ranks by AQI, highest first, then the unranked with a dash', () => {
    const wrapper = mountList([entry(1, 50), entry(2, null), entry(3, 150)]);

    const rows = wrapper.findAll('tbody tr').map(r => r.findAll('td')[0]!.text() + ':' + r.find('a, th').text());
    expect(rows[0]).toContain('1:Region 03');
    expect(rows[1]).toContain('2:Region 01');
    expect(rows[2]).toContain('—:Region 02');
  });

  it('shows a dash for null active alerts', () => {
    const wrapper = mountList([entry(1, 50)]);

    expect(wrapper.findAll('tbody td')[3]!.text()).toBe('—');
  });

  it('renders a hostile name as text', () => {
    const wrapper = mountList([{ ...hostile, aqi: 10 }]);

    assertNoInjection(wrapper.element);
    expect(wrapper.text()).toContain(XSS);
  });

  it('gives each map button a name that identifies the region', async () => {
    const wrapper = mountList([entry(1, 50)]);
    const button = wrapper.find('button');

    expect(button.attributes('aria-label')).toBe('Show Region 01 on the map');

    await button.trigger('click');
    expect(wrapper.emitted('showOnMap')).toEqual([['r1']]);
  });

  it('chooses readable chip text', () => {
    const wrapper = mountList([{ ...entry(1, 50), category: { label: 'x', level: 1, color: '#b78900' } }]);

    expect(wrapper.find('.chip').attributes('style')).toContain('color: rgb(0, 0, 0)');
  });
});

describe('MapView', () => {
  async function mountView(handler: Parameters<typeof makeServices>[0]) {
    const t = makeServices(handler);
    const router = createAppRouter(createMemoryHistory(), () => t.services.store.read());
    await router.push('/');
    await router.isReady();
    const wrapper = mount(MapView, { attachTo: document.body, global: { plugins: [router], provide: { [ServicesKey as symbol]: t.services } } });
    await flushPromises();
    return { ...t, router, wrapper };
  }

  const handler = (path: string): Response => {
    if (path.endsWith('/map')) {
      return jsonResponse([mapEntry]);
    }

    if (path.endsWith('/fires')) {
      return jsonResponse(firesFixture);
    }

    return jsonResponse({ groups: [], metrics: [{ metric: 'aqi', bands: [{ upTo: 50, label: 'Good', level: 0, color: '#2e7d32' }] }] });
  };

  it('toggles layers with real pressed buttons labelled simulated', async () => {
    const { wrapper } = await mountView(handler);
    const buttons = wrapper.findAll('button[aria-pressed]');

    expect(buttons.map(b => b.text())).toEqual(['Fires (simulated)', 'Wind direction (simulated)']);
    expect(buttons[0]!.attributes('aria-pressed')).toBe('false');

    await buttons[0]!.trigger('click');

    expect(buttons[0]!.attributes('aria-pressed')).toBe('true');
    wrapper.unmount();
  });

  it('shows the list and the legend from the API', async () => {
    const { wrapper } = await mountView(handler);

    expect(wrapper.find('table').text()).toContain('Hanoi');
    expect(wrapper.find('.legend').text()).toContain('Good');
    wrapper.unmount();
  });

  it('survives the fires layer failing', async () => {
    const { wrapper } = await mountView(path => (path.endsWith('/fires') ? jsonResponse({ type: 'x/problems/upstream-unavailable' }, 502) : handler(path)));

    expect(wrapper.find('table').text()).toContain('Hanoi');
    expect(wrapper.find('[role="alert"]').exists()).toBe(false);
    wrapper.unmount();
  });

  it('reports the map failing', async () => {
    const { wrapper } = await mountView(() => jsonResponse({ type: 'https://envirowatch.local/problems/upstream-unavailable' }, 502));

    expect(wrapper.find('[role="alert"]').text()).toContain('not reachable');
    wrapper.unmount();
  });

  it('aborts its requests when leaving the page', async () => {
    const t = await mountView(handler);
    const signals = t.calls.filter(c => c.path.endsWith('/map')).map(c => c.init.signal as AbortSignal);
    t.setHandler(() => new Promise(() => undefined));
    await t.world.clock.advance(60_000);
    const inFlight = t.calls.filter(c => c.path.endsWith('/map')).map(c => c.init.signal as AbortSignal);

    t.wrapper.unmount();

    expect(signals.length).toBeGreaterThan(0);
    expect(inFlight.at(-1)!.aborted).toBe(true);
  });
});
