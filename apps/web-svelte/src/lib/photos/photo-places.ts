import { localDateKey, parseLocalDate } from "$lib/calendar/release-calendar";
import { areaParam, type DayRange, type MapArea, type PhotoMapDay, type Place } from "$lib/api/photo-map";
import type { PhotoFilters } from "$lib/api/photos";

/** Names used in the addresses of the Map and Timeline. */
const PARAM = { from: "from", to: "to", area: "area", name: "place", select: "select" } as const;
const DAY = /^\d{4}-\d{2}-\d{2}$/;

/** Most photos that can be selected at once from the map. */
export const SELECT_LIMIT = 1000;

/** Which part of all photos the Timeline shows when it is opened from the map. */
export interface PhotoScope {
  filters: PhotoFilters;
  days: DayRange | null;
  /** Name of the place or trip. */
  name: string | null;
  /** Whether every photo starts out selected. */
  selected: boolean;
}

/** Reads a range of days from an address. */
export function daysFrom(params: URLSearchParams): DayRange | null {
  const from = params.get(PARAM.from);
  const to = params.get(PARAM.to);
  return from && to && DAY.test(from) && DAY.test(to) && from <= to ? { from, to } : null;
}

/** Writes a range of days to an address, or takes it out. */
export function withDays(url: URL, days: DayRange | null): URL {
  const next = new URL(url);
  next.searchParams.delete(PARAM.from);
  next.searchParams.delete(PARAM.to);
  if (days) {
    next.searchParams.set(PARAM.from, days.from);
    next.searchParams.set(PARAM.to, days.to);
  }
  return next;
}

/** Address of the map at the days of a trip. */
export function mapHref(days: DayRange): string {
  return `/photos/map?${new URLSearchParams({ [PARAM.from]: days.from, [PARAM.to]: days.to })}`;
}

/** Address of the Timeline with nothing but the photos of a place, of some days, or both. */
export function timelineHref(
  { area, days, name, select }: { area?: MapArea; days?: DayRange | null; name?: string | null; select?: boolean },
): string {
  const params = new URLSearchParams();
  if (area) params.set(PARAM.area, areaParam(area));
  if (days) {
    params.set(PARAM.from, days.from);
    params.set(PARAM.to, days.to);
  }
  if (name) params.set(PARAM.name, name);
  if (select) params.set(PARAM.select, "1");
  return `/photos?${params}`;
}

/** Reads what {@link timelineHref} wrote; null for the whole Timeline. */
export function scopeFrom(params: URLSearchParams): PhotoScope | null {
  const area = params.get(PARAM.area);
  const days = daysFrom(params);
  if (!area && !days) return null;
  return {
    filters: { area: area ?? undefined, takenFrom: days?.from, takenTo: days?.to },
    days,
    name: params.get(PARAM.name),
    selected: params.has(PARAM.select),
  };
}

/** Days in words, such as "2 – 10 December 2026". The year is left out for the current one. */
export function formatDays({ from, to }: DayRange, today = new Date()): string {
  const [first, last] = [parseLocalDate(from), parseLocalDate(to)];
  const thisYear = first.getFullYear() === today.getFullYear() && last.getFullYear() === today.getFullYear();
  return new Intl.DateTimeFormat(undefined, {
    day: "numeric",
    month: "long",
    year: thisYear ? undefined : "numeric",
  }).formatRange(first, last);
}

/** A town with its region and country. Cities often share their region's name, which is enough once. */
export function formatPlace({ name, area, latitude, longitude }: Place): string {
  if (!name) return area || `${latitude}, ${longitude}`;
  return area === name || area.startsWith(`${name}, `) ? area : [name, area].filter(Boolean).join(", ");
}

/** Whether a location is inside an area. */
export function contains({ west, south, east, north }: MapArea, latitude: number, longitude: number): boolean {
  return latitude >= south && latitude <= north &&
    (west <= east ? longitude >= west && longitude <= east : longitude >= west || longitude <= east);
}

/** Moves a longitude by whole turns around the world until it is the closest to another one. */
export function nearestLongitude(longitude: number, other: number): number {
  return longitude + 360 * Math.round((other - longitude) / 360);
}

/** A line through places in order that never takes the long way around the world. */
export function routeLine(stops: readonly { latitude: number; longitude: number }[]): [number, number][] {
  const line: [number, number][] = [];
  for (const { latitude, longitude } of stops) {
    line.push([line.length === 0 ? longitude : nearestLongitude(longitude, line[line.length - 1][0]), latitude]);
  }
  return line;
}

// ---- Dates over time ----

/** One bar of the date bar. */
export interface DayBar {
  days: DayRange;
  count: number;
}

const DAY_MS = 86_400_000;
const toNumber = (date: string) => Date.parse(`${date}T00:00:00Z`) / DAY_MS;
const toDate = (number: number) => new Date(number * DAY_MS).toISOString().slice(0, 10);

/**
 * The years the date bar shows: those of the chosen days, so that a week can still be told apart, or
 * every year that has photos.
 */
export function shownYears(days: readonly PhotoMapDay[], chosen: DayRange | null): DayRange | null {
  if (days.length === 0) return null;
  const from = chosen?.from ?? days[0].date;
  const to = chosen?.to ?? days[days.length - 1].date;
  return { from: `${from.slice(0, 4)}-01-01`, to: `${to.slice(0, 4)}-12-31` };
}

/** Divides a range into bars of equally many days, at most as many as asked for. Days come oldest first. */
export function dayBars(days: readonly PhotoMapDay[], range: DayRange, most: number): DayBar[] {
  const start = toNumber(range.from);
  const length = toNumber(range.to) - start + 1;
  const size = Math.max(1, Math.ceil(length / Math.max(1, most)));
  const bars = Array.from({ length: Math.ceil(length / size) }, (_, index) => ({
    days: { from: toDate(start + index * size), to: toDate(Math.min(start + (index + 1) * size, start + length) - 1) },
    count: 0,
  }));
  for (const { date, count } of days) {
    if (date > range.to) break;
    const bar = bars[Math.floor((toNumber(date) - start) / size)];
    if (bar) bar.count += count;
  }
  return bars;
}

/** Where a range of days sits within another one, as fractions from 0 to 1. */
export function portionOf(days: DayRange, within: DayRange): { start: number; end: number } {
  const start = toNumber(within.from);
  const length = toNumber(within.to) - start + 1;
  const clamp = (value: number) => Math.min(1, Math.max(0, value));
  return { start: clamp((toNumber(days.from) - start) / length), end: clamp((toNumber(days.to) + 1 - start) / length) };
}

/** Labels below the bars: months within two years, and otherwise years with room between them. */
export function barLabels(range: DayRange): { label: string; start: number }[] {
  const firstYear = Number(range.from.slice(0, 4));
  const years = Number(range.to.slice(0, 4)) - firstYear + 1;
  const at = (date: string) => portionOf({ from: date, to: date }, range).start;
  if (years === 1) {
    const format = new Intl.DateTimeFormat(undefined, { month: "short" });
    return Array.from({ length: 12 }, (_, month) => {
      const date = localDateKey(new Date(firstYear, month, 1));
      return { label: format.format(parseLocalDate(date)), start: at(date) };
    });
  }
  const step = Math.ceil(years / 12);
  return Array.from({ length: Math.ceil(years / step) }, (_, index) => {
    const year = firstYear + index * step;
    return { label: String(year), start: at(`${year}-01-01`) };
  });
}
