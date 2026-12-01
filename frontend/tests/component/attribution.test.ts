// @vitest-environment jsdom
import { mount } from '@vue/test-utils';
import { describe, expect, it } from 'vitest';
import DataAttribution from '../../src/components/DataAttribution.vue';

// Nghia vu giay phep (Open-Meteo CC BY 4.0, World Air Quality Index Project + co quan goc). Sai noi dung la vi pham giay phep.
const EXPECTED_LINKS = [
  { text: 'Open-Meteo', href: 'https://open-meteo.com/' },
  { text: 'CC BY 4.0', href: 'https://creativecommons.org/licenses/by/4.0/' },
  { text: 'aqicn.org', href: 'https://aqicn.org' },
];

function paragraphs() {
  const wrapper = mount(DataAttribution);
  return { wrapper, lines: wrapper.findAll('p').map(p => p.text().replace(/\s+/g, ' ')) };
}

describe('DataAttribution', () => {
  it('is a footer landmark with exactly three lines', () => {
    const { wrapper, lines } = paragraphs();

    expect(wrapper.element.tagName).toBe('FOOTER');
    expect(wrapper.attributes('aria-label')).toBe('Data sources');
    expect(lines).toHaveLength(3);
  });

  it('links Open-Meteo, its CC BY 4.0 licence and aqicn.org, each in a new tab without opener or referrer', () => {
    const { wrapper } = paragraphs();
    const links = wrapper.findAll('a');

    expect(links.map(a => ({ text: a.text(), href: a.attributes('href') }))).toEqual(EXPECTED_LINKS);
    for (const link of links) {
      expect(link.attributes('target')).toBe('_blank');
      expect(link.attributes('rel')).toBe('noopener noreferrer');
    }
  });

  it('credits the World Air Quality Index Project and the originating agencies', () => {
    const { lines } = paragraphs();

    expect(lines[0]).toBe(
      'Data sources: Open-Meteo, licensed under CC BY 4.0; World Air Quality Index Project (aqicn.org) and the originating environmental protection agencies of each monitoring station.',
    );
  });

  it('says the values are processed', () => {
    const { lines } = paragraphs();

    expect(lines[1]).toBe('Values are processed by EnviroWatch: rounded for display, aggregated in history charts and classified into levels.');
  });

  it('says which data is simulated, mentioning simulated mode and the source label', () => {
    const { lines } = paragraphs();
    const line = lines[2] ?? '';

    expect(line).toBe(
      'Wind direction, fire hotspots and noise levels are always simulated. In simulated mode, or when a source is unavailable, other values are simulated too; the source label on each reading shows where it came from.',
    );
    for (const phrase of ['Wind direction', 'fire hotspots', 'noise levels', 'simulated mode', 'source label']) {
      expect(line).toContain(phrase);
    }
  });

  it('never writes the AQI project abbreviation that the bundle secret scan looks for', () => {
    const { wrapper } = paragraphs();

    expect(wrapper.html()).not.toMatch(/waqi/i);
  });
});
