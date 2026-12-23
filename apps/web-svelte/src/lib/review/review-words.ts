import {
  ACTIVITY_REVIEW_ARCHETYPE,
  ACTIVITY_REVIEW_MEASURE,
  ENTITY_KIND,
  type ActivityReviewArchetypeCode,
  type ActivityReviewMeasureCode,
} from "$lib/api/generated/codes";
import { displayNameForEntityKind, labelForEntityKind } from "$lib/entities/entity-codes";
import { formatDayKey } from "$lib/stats/consumption-stats";

const MINUTE = 60;
const HOUR = 60 * MINUTE;
const DAY = 24 * HOUR;

/** A count with its noun: `1 movie`, `2,059 songs`. */
export function counted(count: number, one: string, many = `${one}s`): string {
  return `${count.toLocaleString()} ${count === 1 ? one : many}`;
}

/** Joins names the way a sentence does. */
export function listed(names: readonly string[]): string {
  return new Intl.ListFormat(undefined, { type: "conjunction" }).format(names);
}

/** Everyday names where a kind's own label is written for a library shelf. */
const NOUNS: Partial<Record<string, readonly [string, string]>> = {
  [ENTITY_KIND.audioLibrary]: ["album", "albums"],
  [ENTITY_KIND.audioTrack]: ["song", "songs"],
  [ENTITY_KIND.comicInstallment]: ["issue", "issues"],
  [ENTITY_KIND.comicSeries]: ["comic", "comics"],
  [ENTITY_KIND.musicArtist]: ["artist", "artists"],
  [ENTITY_KIND.bookAuthor]: ["author", "authors"],
  [ENTITY_KIND.videoEpisode]: ["episode", "episodes"],
  [ENTITY_KIND.videoSeries]: ["series", "series"],
};

export function kindNoun(kind: string, count: number): string {
  const noun = NOUNS[kind] ?? [displayNameForEntityKind(kind).toLowerCase(), labelForEntityKind(kind).toLowerCase()];
  return noun[count === 1 ? 0 : 1];
}

/** A length of time in the two largest units that matter: `71 hours 32 minutes`. */
export function spokenTime(seconds: number): string {
  const minutes = Math.round(seconds / MINUTE);
  if (minutes < 1) return "less than a minute";
  const hours = Math.floor(minutes / 60);
  if (hours === 0) return counted(minutes, "minute");
  if (hours >= 100 || minutes % 60 === 0) return counted(Math.round(minutes / 60), "hour");
  return `${counted(hours, "hour")} ${counted(minutes % 60, "minute")}`;
}

/** The same length in days, once hours stop meaning much. */
export function inDays(seconds: number): string | null {
  if (seconds < 2 * DAY) return null;
  const hours = Math.round(seconds / HOUR);
  const rest = hours % 24;
  return rest ? `${counted(Math.floor(hours / 24), "day")} and ${counted(rest, "hour")}` : counted(hours / 24, "day");
}

export function percent(share: number): string {
  const value = Math.round(share * 100);
  return value === 0 && share > 0 ? "less than 1%" : `${value}%`;
}

/** `7 PM`, or `19:00` where the locale counts to 24. */
export function clockHour(hour: number): string {
  return new Intl.DateTimeFormat(undefined, { hour: "numeric" }).format(new Date(2026, 0, 1, hour));
}

export function weekdayName(day: number): string {
  return new Intl.DateTimeFormat(undefined, { weekday: "long" }).format(new Date(2026, 1, 1 + day));
}

/** A day with its weekday; the year only when the period does not already say it. */
export function spokenDay(day: string, withYear = false): string {
  return formatDayKey(day, { weekday: "long", month: "long", day: "numeric", year: withYear ? "numeric" : undefined });
}

/** A range of days, with each year named once. A line can only break between the two dates. */
export function spokenRange(first: string, last: string): string {
  if (first === last) return formatDayKey(last, { month: "short", day: "numeric", year: "numeric" });
  const sameYear = first.slice(0, 4) === last.slice(0, 4);
  const from = formatDayKey(first, { month: "short", day: "numeric", year: sameYear ? undefined : "numeric" });
  const to = formatDayKey(last, { month: "short", day: "numeric", year: "numeric" });
  return `${from.replaceAll(" ", "\u00a0")}\u00a0– ${to.replaceAll(" ", "\u00a0")}`;
}

/** How one measure is said out loud. */
export class ReviewMeasure {
  // #region Static Variables

  private static readonly all: Record<ActivityReviewMeasureCode, ReviewMeasure> = {
    [ACTIVITY_REVIEW_MEASURE.time]: new ReviewMeasure("got the most of your time", "of your time", "hour", spokenTime),
    [ACTIVITY_REVIEW_MEASURE.opened]: new ReviewMeasure("did you open most", "of everything you opened", "open", (count) => counted(count, "open")),
    [ACTIVITY_REVIEW_MEASURE.completed]: new ReviewMeasure("did you finish most", "of everything you finished", "finish", (count) => counted(count, "finish", "finishes")),
    [ACTIVITY_REVIEW_MEASURE.skipped]: new ReviewMeasure("did you skip most", "of everything you skipped", "skip", (count) => counted(count, "skip")),
  };

  // #endregion

  // #region Constructors

  private constructor(
    /** Finishes "Which one …?". */
    public readonly most: string,
    /** Finishes "15% …". */
    public readonly share: string,
    private readonly unit: string,
    /** An amount in words. */
    public readonly say: (amount: number) => string,
  ) {}

  // #endregion

  // #region Actions - Lookup

  public static of(code: ActivityReviewMeasureCode): ReviewMeasure {
    return ReviewMeasure.all[code];
  }

  // #endregion

  // #region Actions - Figures

  /** An amount as one large number and the unit beside it. */
  public figure(amount: number): { value: number; unit: string } {
    if (this !== ReviewMeasure.all[ACTIVITY_REVIEW_MEASURE.time]) {
      const said = this.say(amount);
      return { value: amount, unit: said.slice(said.lastIndexOf(" ") + 1) };
    }
    // Whole hours would round a short period too far from what was measured.
    const short = amount < 10 * HOUR;
    const value = Math.round(amount / (short ? MINUTE : HOUR));
    return { value, unit: short ? (value === 1 ? "minute" : "minutes") : `${this.unit}s` };
  }

  // #endregion
}

/** Songs are played; everything else keeps the measure's own word. */
export function spokenAmount(measure: ActivityReviewMeasureCode, amount: number, kind?: string): string {
  if (measure === ACTIVITY_REVIEW_MEASURE.opened && kind === ENTITY_KIND.audioTrack) return counted(amount, "play");
  return ReviewMeasure.of(measure).say(amount);
}

/** A habit's name and the measured fact it rests on. */
export const ARCHETYPES: Record<ActivityReviewArchetypeCode, { name: string; fact: (share: string, title?: string) => string }> = {
  [ACTIVITY_REVIEW_ARCHETYPE.nightOwl]: { name: "Night owl", fact: (share) => `You started something between 10 PM and 4 AM on ${share} of your days.` },
  [ACTIVITY_REVIEW_ARCHETYPE.earlyBird]: { name: "Early bird", fact: (share) => `You started something between 5 and 9 AM on ${share} of your days.` },
  [ACTIVITY_REVIEW_ARCHETYPE.weekender]: { name: "Weekender", fact: (share) => `${share} of your activity fell on a Saturday or Sunday.` },
  [ACTIVITY_REVIEW_ARCHETYPE.devotee]: { name: "Devotee", fact: (share, title) => `${share} of your activity went to ${title ?? "one title"}.` },
  [ACTIVITY_REVIEW_ARCHETYPE.explorer]: { name: "Explorer", fact: (share) => `${share} of your titles were new to you here.` },
  [ACTIVITY_REVIEW_ARCHETYPE.finisher]: { name: "Finisher", fact: (share) => `You finished ${share} of what you started watching or reading.` },
  [ACTIVITY_REVIEW_ARCHETYPE.regular]: { name: "Regular", fact: (share) => `You were here on ${share} of all days.` },
  [ACTIVITY_REVIEW_ARCHETYPE.allRounder]: { name: "All-rounder", fact: (share) => `Watching, listening and reading each took at least ${share} of your time.` },
  [ACTIVITY_REVIEW_ARCHETYPE.watcher]: { name: "Watcher", fact: (share) => `${share} of your time went to watching.` },
  [ACTIVITY_REVIEW_ARCHETYPE.listener]: { name: "Listener", fact: (share) => `${share} of your time went to listening.` },
  [ACTIVITY_REVIEW_ARCHETYPE.reader]: { name: "Reader", fact: (share) => `${share} of your time went to reading.` },
};
