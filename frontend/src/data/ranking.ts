import type { MapEntry } from '../api/types';

export interface Ranking {
  /** Co AQI, cao nhat truoc. */
  ranked: MapEntry[];
  /** Chua co AQI: khong xep hang, nhung van phai co mat de danh sach du 28 vung (phuong an tuong duong ban do). */
  unranked: MapEntry[];
}

export function rankEntries(entries: readonly MapEntry[]): Ranking {
  const ranked = entries.filter(entry => entry.aqi != null).sort((a, b) => b.aqi! - a.aqi! || a.name.localeCompare(b.name));
  const unranked = entries.filter(entry => entry.aqi == null).sort((a, b) => a.name.localeCompare(b.name));
  return { ranked, unranked };
}
