import type uPlot from 'uplot';
import type { ChartSeries } from './series';

const LINE = '#1f3864';
const BAND = 'rgba(31, 56, 100, 0.15)';
export const CHART_HEIGHT = 280;

export function buildChartOptions(width: number, label: string, unit: string): uPlot.Options {
  return {
    width,
    height: CHART_HEIGHT,
    scales: { x: { time: true } },
    series: [
      {},
      { label: 'Average', stroke: LINE, width: 2, spanGaps: false },
      { label: 'Lowest', stroke: 'transparent', width: 0, points: { show: false }, spanGaps: false },
      { label: 'Highest', stroke: 'transparent', width: 0, points: { show: false }, spanGaps: false },
    ],
    bands: [{ series: [3, 2], fill: BAND }],
    axes: [{}, { label: unit === '' ? label : `${label} (${unit})` }],
  };
}

export function toChartData(series: ChartSeries): uPlot.AlignedData {
  return [series.t, series.avg, series.min, series.max];
}
