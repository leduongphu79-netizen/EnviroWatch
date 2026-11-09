import { describe, expect, it } from 'vitest';
import { scanSource } from '../helpers/sourceRules';

const sources = import.meta.glob('/src/**/*.{ts,vue}', { query: '?raw', import: 'default', eager: true }) as Record<string, string>;

describe('source scan of the real code', () => {
  it('finds the source tree', () => {
    expect(Object.keys(sources)).toContain('/src/api/client.ts');
    expect(Object.keys(sources)).toContain('/src/auth/refresh.ts');
    expect(Object.keys(sources)).toContain('/src/App.vue');
  });

  it('has no violation', () => {
    const violations = Object.entries(sources).flatMap(([file, source]) => scanSource(file, source));

    expect(violations).toEqual([]);
  });
});

// Ca doi chung: quy tac nao bi go hoac viet sai thi cac dong nay do, ke ca khi ma nguon that dang sach.
describe('source scan rules catch what they claim', () => {
  it.each([
    ['v-html', '/src/views/A.vue', '<div v-html="x"></div>'],
    ['innerHTML', '/src/a.ts', 'el.innerHTML = value;'],
    ['outerHTML', '/src/a.ts', 'el.outerHTML = value;'],
    ['insertAdjacentHTML', '/src/a.ts', "el.insertAdjacentHTML('beforeend', value);"],
    ['document.write', '/src/a.ts', 'document.write(value);'],
    ['document.write', '/src/a.ts', 'document.writeln(value);'],
    ['eval', '/src/a.ts', 'eval(value);'],
    ['new Function', '/src/a.ts', "new Function('return 1');"],
    ['string html into Leaflet', '/src/map/a.ts', "divIcon({ html: '<b>x</b>' });"],
    ['string html into Leaflet', '/src/map/a.ts', 'divIcon({ html: `<b>${name}</b>` });'],
    ['string html into Leaflet', '/src/map/a.ts', "marker.bindPopup('<b>x</b>');"],
    ['string html into Leaflet', '/src/map/a.ts', 'marker.bindTooltip(`<b>${name}</b>`);'],
    ['string html into Leaflet', '/src/map/a.ts', "marker.setPopupContent('<b>x</b>');"],
    ['console output', '/src/views/a.ts', 'console.log(key);'],
    ['console output', '/src/a.ts', 'console.error(error);'],
    ['vue import in framework-free core', '/src/notifications/x.ts', "import { ref } from 'vue';"],
    ['fetch outside client', '/src/views/x.ts', "await fetch('/api/x');"],
    ['fetch outside client', '/src/auth/refresh.ts', 'await window.fetch(url);'],
    ['refresh path outside refresh', '/src/api/client.ts', "const u = '/api/identity/auth/refresh';"],
    ['static style attribute', '/src/views/A.vue', '<div style="color:red"></div>'],
    ['vue import in framework-free core', '/src/auth/x.ts', "import { ref } from 'vue';"],
    ['vue import in framework-free core', '/src/api/x.ts', 'import { ref } from "vue";'],
    ['vue import in framework-free core', '/src/ratelimit/x.ts', "import { ref } from 'vue';"],
  ])('flags %s in %s', (rule, file, source) => {
    expect(scanSource(file, source)).toContainEqual({ file, rule });
  });

  it.each([
    ['/src/api/client.ts', "await globalThis.fetch(url, init);"],
    ['/src/auth/refresh.ts', "const REFRESH = '/api/identity/auth/refresh';"],
    ['/src/api/client.ts', "import type { Transport } from '../auth/refresh';"],
    ['/src/map/a.ts', 'divIcon({ html: createMarker(entry) }); marker.bindPopup(popup);'],
    ['/src/views/A.vue', '<div :style="{ color }"></div>'],
    ['/src/views/A.ts', "import { ref } from 'vue';"],
    ['/src/a.ts', 'const refetch = (x: number) => x; refetch(1);'],
    ['/src/a.ts', 'const retrieval = 1; medieval(retrieval);'],
  ])('allows %s: %s', (file, source) => {
    expect(scanSource(file, source)).toEqual([]);
  });
});
