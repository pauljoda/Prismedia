import { localDateKey, parseLocalDate } from "$lib/calendar/release-calendar";

const NO_DATE = "No date";

/** Heading for a day of photos. The year is left out for the current one. */
export function formatPhotoDay(date: string | null, options: { short?: boolean; today?: Date } = {}): string {
  if (!date) return NO_DATE;
  const day = parseLocalDate(date);
  return new Intl.DateTimeFormat(undefined, {
    weekday: options.short ? "short" : "long",
    day: "numeric",
    month: options.short ? "short" : "long",
    year: day.getFullYear() === (options.today ?? new Date()).getFullYear() ? undefined : "numeric",
  }).format(day);
}

/** Name of a month given as `yyyy-mm`. */
export function formatPhotoMonth(month: string | null, style: "short" | "long" = "long"): string {
  if (!month) return NO_DATE;
  return new Intl.DateTimeFormat(undefined, { month: style, year: "numeric" }).format(parseLocalDate(`${month}-01`));
}

/** The days in earlier years that fall on today's date, newest first. */
export function photoAnniversaries(dates: readonly (string | null)[], today = new Date()): string[] {
  const key = localDateKey(today);
  return dates.filter((date): date is string => date !== null && date < key && date.slice(5) === key.slice(5));
}

/** First day of the week where the viewer is: 0 for Sunday through 6 for Saturday. */
export function firstWeekday(locale = typeof navigator === "undefined" ? "en-US" : navigator.language): number {
  try {
    const info = new Intl.Locale(locale) as Intl.Locale & { getWeekInfo?: () => { firstDay: number } };
    return (info.getWeekInfo?.().firstDay ?? 7) % 7;
  } catch {
    return 0;
  }
}

/** Short weekday names in calendar order. */
export function weekdayNames(first: number): string[] {
  const format = new Intl.DateTimeFormat(undefined, { weekday: "short" });
  // 2 January 2000 was a Sunday.
  return Array.from({ length: 7 }, (_, index) => format.format(new Date(2000, 0, 2 + first + index)));
}

// ---- Clock shifts ----

const MINUTE_MS = 60_000;
const HOUR = 60;
const DAY = 24 * HOUR;

/** Furthest that dates can be moved, in minutes. The server accepts no more. */
export const MAX_SHIFT_MINUTES = 100 * 366 * DAY;

/** Reads a local time as if it were UTC, so that moving it never meets a change to summer time. */
const asUtc = (local: string) => Date.parse(`${local.slice(0, 19)}Z`);

/** Moves a local time (`yyyy-mm-ddThh:mm:ss`) by some minutes. */
export function shiftTime(local: string, minutes: number): string {
  return new Date(asUtc(local) + minutes * MINUTE_MS).toISOString().slice(0, 19);
}

/** Whole minutes from one local time to another, leaving out their seconds. */
export function minutesBetween(from: string, to: string): number {
  return Math.round((asUtc(`${to.slice(0, 16)}:00`) - asUtc(`${from.slice(0, 16)}:00`)) / MINUTE_MS);
}

/** A shift in words, such as "+2 d 13 h". */
export function formatShift(minutes: number): string {
  const total = Math.abs(minutes);
  const parts = [
    [Math.floor(total / DAY), "d"],
    [Math.floor((total % DAY) / HOUR), "h"],
    [total % HOUR, "min"],
  ].filter(([value]) => value !== 0).map(([value, unit]) => `${value.toLocaleString()} ${unit}`);
  return parts.length === 0 ? "0 h" : `${minutes < 0 ? "−" : "+"}${parts.join(" ")}`;
}

/** A local time with its date, such as "Dec 7, 2025, 7:47 AM". */
export function formatPhotoTime(local: string): string {
  return new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeStyle: "short", timeZone: "UTC" })
    .format(new Date(asUtc(local)));
}
