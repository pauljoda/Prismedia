import { localDateKey, parseLocalDate } from "$lib/calendar/release-calendar";

const NO_DATE = "No date";

/** Heading for a day of photos. The year is left out for the current one. */
export function formatPhotoDay(date: string | null, options: { short?: boolean; today?: Date } = {}): string {
  if (!date) return NO_DATE;
  const day = parseLocalDate(date);
  return new Intl.DateTimeFormat(undefined, {
    weekday: options.short ? "short" : "long",
    day: "numeric",
    month: "long",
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
