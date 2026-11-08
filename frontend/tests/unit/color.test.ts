import { describe, expect, it } from 'vitest';
import { contrastRatio, readableTextColor, safeColor } from '../../src/data/color';
import { rankEntries } from '../../src/data/ranking';
import { mapEntry } from '../fixtures/handoff';

describe('readableTextColor', () => {
  // Ty so tuong phan da tinh o frontend-design §3.6.
  it.each([
    ['#2e7d32', '#ffffff', 5.13],
    ['#b78900', '#000000', 6.59],
    ['#e65100', '#000000', 5.54],
    ['#c62828', '#ffffff', 5.62],
    ['#6a1b9a', '#ffffff', 9.39],
    ['#4e342e', '#ffffff', 11.32],
    ['#9e9e9e', '#000000', 7.84],
  ])('on %s picks %s at about %f:1', (background, expected, ratio) => {
    const chosen = readableTextColor(background);

    expect(chosen).toBe(expected);
    expect(contrastRatio(background, chosen)).toBeCloseTo(ratio, 2);
  });

  it('always reaches WCAG AA on the seven server colours', () => {
    for (const background of ['#2e7d32', '#b78900', '#e65100', '#c62828', '#6a1b9a', '#4e342e', '#9e9e9e']) {
      expect(contrastRatio(background, readableTextColor(background))).toBeGreaterThanOrEqual(4.5);
    }
  });

  it('picks the larger of the two contrasts, for any colour', () => {
    for (const background of ['#000000', '#ffffff', '#777777', '#808080', '#123456', '#fedcba']) {
      const white = contrastRatio(background, '#ffffff');
      const black = contrastRatio(background, '#000000');

      expect(readableTextColor(background)).toBe(white >= black ? '#ffffff' : '#000000');
    }
  });
});

describe('safeColor', () => {
  it.each([['#2e7d32'], ['#ABCDEF']])('accepts %s', value => {
    expect(safeColor(value)).toBe(value);
  });

  it.each([[null], [undefined], [''], ['red'], ['#abc'], ['#gggggg'], ['#2e7d32;background:url(x)'], ['url(javascript:alert(1))']])('replaces %j with the neutral colour', value => {
    expect(safeColor(value)).toBe('#9e9e9e');
  });
});

describe('rankEntries', () => {
  const entry = (name: string, aqi: number | null) => ({ ...mapEntry, slug: name.toLowerCase(), name, aqi });

  it('sorts by AQI, highest first', () => {
    const { ranked } = rankEntries([entry('A', 50), entry('B', 200), entry('C', 100)]);

    expect(ranked.map(e => e.name)).toEqual(['B', 'C', 'A']);
  });

  it('leaves regions without AQI out of the ranking but keeps them', () => {
    const { ranked, unranked } = rankEntries([entry('A', null), entry('B', 10), entry('C', null)]);

    expect(ranked.map(e => e.name)).toEqual(['B']);
    expect(unranked.map(e => e.name)).toEqual(['A', 'C']);
  });

  it('keeps a real AQI of zero in the ranking', () => {
    expect(rankEntries([entry('A', 0)]).ranked).toHaveLength(1);
  });

  it('breaks ties by name, so the order is stable between refreshes', () => {
    const { ranked } = rankEntries([entry('Z', 90), entry('A', 90)]);

    expect(ranked.map(e => e.name)).toEqual(['A', 'Z']);
  });

  it('does not mutate its input', () => {
    const input = [entry('A', 1), entry('B', 2)];

    rankEntries(input);

    expect(input.map(e => e.name)).toEqual(['A', 'B']);
  });
});
