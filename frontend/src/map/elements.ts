// Moi noi dung dua vao Leaflet deu la HTMLElement dung bang createElement + textContent. Leaflet nhan chuoi la chen HTML thang vao trang (frontend-design §6.2).
import type { FireHotspot, MapEntry } from '../api/types';
import { readableTextColor, safeColor } from '../data/color';
import { NO_VALUE, formatActiveAlerts } from '../data/format';

function element(tag: string, className?: string, text?: string): HTMLElement {
  const node = document.createElement(tag);
  if (className !== undefined) {
    node.className = className;
  }

  if (text !== undefined) {
    node.textContent = text;
  }

  return node;
}

function withUnit(value: number | null, unit: string): string {
  return value === null ? NO_VALUE : `${value}${unit}`;
}

export function createAqiMarkerElement(entry: MapEntry): HTMLElement {
  if (entry.aqi === null) {
    return element('div', 'marker-aqi marker-aqi-none', 'n/a');
  }

  const background = safeColor(entry.category.color);
  const marker = element('div', 'marker-aqi', String(Math.round(entry.aqi)));
  marker.style.background = background;
  marker.style.color = readableTextColor(background);
  return marker;
}

function row(table: HTMLElement, label: string, value: string): void {
  const tr = element('tr');
  tr.append(element('th', undefined, label), element('td', undefined, value));
  table.append(tr);
}

export function createPopupElement(entry: MapEntry, onOpenRegion: (slug: string) => void): HTMLElement {
  const popup = element('div', 'map-popup');
  const heading = element('p', 'map-popup-title');
  heading.append(element('strong', undefined, entry.name), element('span', 'map-popup-country', ` ${entry.country}`));

  const background = safeColor(entry.category.color);
  const chip = element('span', 'map-popup-chip', entry.category.label);
  chip.style.background = background;
  chip.style.color = readableTextColor(background);

  const table = element('table');
  row(table, 'AQI', entry.aqi === null ? NO_VALUE : String(Math.round(entry.aqi)));
  row(table, 'PM2.5', withUnit(entry.pm25, ' µg/m³'));
  row(table, 'Temperature', withUnit(entry.temperature, ' °C'));
  row(table, 'Humidity', withUnit(entry.humidity, ' %'));
  row(table, 'Active alerts', formatActiveAlerts(entry.activeAlerts));

  const link = element('a', 'map-popup-link', 'View details') as HTMLAnchorElement;
  link.href = `/regions/${encodeURIComponent(entry.slug)}`;
  link.addEventListener('click', event => {
    event.preventDefault();
    onOpenRegion(entry.slug);
  });

  popup.append(heading, chip, table, link);
  return popup;
}

/** Huong khi tuong la huong gio DEN TU, nen xoay them 180 do de mui ten chi huong gio thoi toi. */
export function createWindElement(degrees: number, speed: number | null): HTMLElement {
  const arrow = element('div', 'wind-arrow', '➤');
  arrow.setAttribute('aria-hidden', 'true');
  arrow.style.transform = `rotate(${(degrees + 180) % 360}deg)`;
  arrow.style.fontSize = `${Math.min(28, 14 + (speed ?? 0) * 0.4)}px`;
  return arrow;
}

export function createFireElement(frp: number): HTMLElement {
  return element('div', frp > 60 ? 'fire-dot fire-dot-big' : 'fire-dot');
}

export function createFirePopupElement(fire: FireHotspot): HTMLElement {
  const popup = element('div', 'map-popup');
  popup.append(element('p', 'map-popup-title', 'Fire detection (simulated)'));
  const table = element('table');
  row(table, 'Brightness', `${fire.brightness} K`);
  row(table, 'Fire power', `${fire.frp} MW`);
  row(table, 'Zone', fire.zone);
  popup.append(table);
  return popup;
}
