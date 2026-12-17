import type { PhotoDay } from "$lib/api/photos";
import { parseLocalDate } from "$lib/calendar/release-calendar";

/** One row of photos. `start` and `end` are positions in the whole timeline; `end` is exclusive. */
export interface PhotoRow {
  /** Distance from the top of the day. */
  top: number;
  height: number;
  start: number;
  end: number;
  /** Whether the row spans the full width, unlike the last row of most days. */
  full: boolean;
}

/** A day and the rows that show it. */
export interface PhotoSection {
  day: PhotoDay;
  top: number;
  height: number;
  rows: PhotoRow[];
}

export interface PhotoDaysLayout {
  height: number;
  sections: PhotoSection[];
}

export interface PhotoDaysOptions {
  width: number;
  /** Height rows aim for. Full rows grow or shrink a little so they end at the right edge. */
  rowHeight: number;
  gap: number;
  headingHeight: number;
  sectionGap: number;
}

/**
 * Lays out every day as rows of equally tall photos that keep their own shape. Because shapes are known
 * before the photos load, positions are exact and nothing moves while scrolling.
 */
export function layoutPhotoDays(days: readonly PhotoDay[], options: PhotoDaysOptions): PhotoDaysLayout {
  const sections: PhotoSection[] = [];
  let top = 0;
  for (const day of days) {
    const rows = breakIntoRows(day, options);
    const last = rows[rows.length - 1];
    const height = last ? last.top + last.height : options.headingHeight;
    sections.push({ day, top, height, rows });
    top += height + options.sectionGap;
  }
  return { height: Math.max(0, top - options.sectionGap), sections };
}

// Keep a small overflow with the preceding row, and let a nearly full last row reach the edge.
// A sparse day or wide panorama should still respect the chosen photo size.
const MIN_LAST_ROW_SCALE = 0.72;
const MAX_LAST_ROW_SCALE = 1.45;

function breakIntoRows(day: PhotoDay, { width, rowHeight, gap, headingHeight }: PhotoDaysOptions): PhotoRow[] {
  const rows: PhotoRow[] = [];
  let top = headingHeight;
  let first = 0;
  let shapes = 0;

  function close(end: number, height: number, full: boolean) {
    const rounded = Math.max(1, Math.round(height));
    rows.push({ top, height: rounded, start: day.start + first, end: day.start + end, full });
    top += rounded + gap;
    first = end;
    shapes = 0;
  }

  for (let index = 0; index < day.shapes.length; index += 1) {
    const shape = day.shapes[index] / 100;
    const before = index - first;
    const heightWith = (width - gap * before) / (shapes + shape);
    if (heightWith > rowHeight) {
      shapes += shape;
      continue;
    }

    // The row is full. Keep this photo in it unless leaving it out lands closer to the wanted height.
    const heightWithout = before > 0 ? (width - gap * (before - 1)) / shapes : Infinity;
    if (heightWithout - rowHeight >= rowHeight - heightWith) {
      close(index + 1, heightWith, true);
      continue;
    }
    close(index, heightWithout, true);
    if (width / shape <= rowHeight) close(index + 1, width / shape, true);
    else shapes = shape;
  }

  const end = day.shapes.length;
  if (first < end) {
    const previous = rows.at(-1);
    if (previous && end - first === 1) {
      const start = previous.start - day.start;
      const combined = day.shapes.slice(start).reduce((total, shape) => total + shape / 100, 0);
      const height = (width - gap * (end - start - 1)) / combined;
      if (height >= rowHeight * MIN_LAST_ROW_SCALE) {
        previous.end = day.start + end;
        previous.height = Math.max(1, Math.round(height));
        return rows;
      }
    }
    const height = (width - gap * (end - first - 1)) / shapes;
    const full = height <= rowHeight * MAX_LAST_ROW_SCALE;
    close(end, full ? height : rowHeight, full);
  }
  return rows;
}

/** Left edge and width of each photo in a row, in whole pixels. */
export function placePhotos(
  row: PhotoRow,
  shapes: readonly number[],
  width: number,
  gap: number,
): { left: number; width: number }[] {
  const total = shapes.reduce((sum, shape) => sum + shape, 0);
  const available = row.full ? width - gap * (shapes.length - 1) : (total / 100) * row.height;
  let passed = 0;
  return shapes.map((shape, index) => {
    const left = Math.round((passed / total) * available);
    passed += shape;
    return { left: left + gap * index, width: Math.round((passed / total) * available) - left };
  });
}

/** Items of an ordered list that overlap a vertical range. */
export function itemsInRange<T extends { top: number; height: number }>(
  items: readonly T[],
  from: number,
  to: number,
): T[] {
  const result: T[] = [];
  for (let index = firstEndingAfter(items, from); index < items.length && items[index].top < to; index += 1) {
    result.push(items[index]);
  }
  return result;
}

function firstEndingAfter(items: readonly { top: number; height: number }[], offset: number): number {
  let low = 0;
  let high = items.length;
  while (low < high) {
    const middle = (low + high) >> 1;
    if (items[middle].top + items[middle].height > offset) high = middle;
    else low = middle + 1;
  }
  return low;
}

/** Positions of the photos that a vertical range of the day-by-day layout shows. `end` is exclusive. */
export function photosInRange({ sections }: PhotoDaysLayout, from: number, to: number): { start: number; end: number } {
  const visible = itemsInRange(sections, from, to);
  if (visible.length === 0) return { start: 0, end: 0 };
  const first = visible[0];
  const last = visible[visible.length - 1];
  const lastRows = itemsInRange(last.rows, from - last.top, to - last.top);
  return {
    start: itemsInRange(first.rows, from - first.top, to - first.top)[0]?.start ?? first.day.start,
    end: lastRows[lastRows.length - 1]?.end ?? last.day.start,
  };
}

/** Days that share a calendar month, given as `yyyy-mm`. */
export interface PhotoMonth {
  key: string;
  count: number;
  days: PhotoDay[];
}

/** Groups dated days by month, keeping their order. */
export function groupPhotoMonths(days: readonly PhotoDay[]): PhotoMonth[] {
  const months: PhotoMonth[] = [];
  for (const day of days) {
    if (!day.date) continue;
    const key = day.date.slice(0, 7);
    let month = months[months.length - 1];
    if (month?.key !== key) {
      month = { key, count: 0, days: [] };
      months.push(month);
    }
    month.days.push(day);
    month.count += day.shapes.length;
  }
  return months;
}

/** A calendar month placed on the page. */
export interface PhotoMonthBlock {
  month: PhotoMonth;
  left: number;
  top: number;
  width: number;
  height: number;
  /** Width and height of one day. */
  cell: number;
  /** Empty cells before the first day of the month. */
  leading: number;
  /** Number of days in the month. */
  length: number;
}

export interface PhotoMonthsOptions {
  width: number;
  columns: number;
  gap: number;
  cellGap: number;
  headingHeight: number;
  firstWeekday: number;
}

/** Lays out months as calendars, newest first, in rows of equal height. */
export function layoutPhotoMonths(
  months: readonly PhotoMonth[],
  { width, columns, gap, cellGap, headingHeight, firstWeekday }: PhotoMonthsOptions,
): { height: number; blocks: PhotoMonthBlock[] } {
  const blocks: PhotoMonthBlock[] = [];
  const blockWidth = (width - gap * (columns - 1)) / columns;
  const cell = Math.max(1, (blockWidth - cellGap * 6) / 7);
  let top = 0;
  for (let index = 0; index < months.length; index += columns) {
    const row = months.slice(index, index + columns).map((month, column): PhotoMonthBlock => {
      const first = parseLocalDate(`${month.key}-01`);
      const leading = (first.getDay() - firstWeekday + 7) % 7;
      const length = new Date(first.getFullYear(), first.getMonth() + 1, 0).getDate();
      const weeks = Math.ceil((leading + length) / 7);
      return {
        month,
        left: column * (blockWidth + gap),
        top,
        width: blockWidth,
        height: headingHeight + weeks * cell + (weeks - 1) * cellGap,
        cell,
        leading,
        length,
      };
    });
    const height = Math.max(...row.map((block) => block.height));
    blocks.push(...row.map((block) => ({ ...block, height })));
    top += height + gap;
  }
  return { height: Math.max(0, top - gap), blocks };
}

/** The stretch of the page that shows one month, or the photos without a date. */
export interface PhotoMark {
  month: string | null;
  count: number;
  top: number;
  bottom: number;
}

/** Marks where each month starts and ends in the day-by-day layout. The space after a month belongs to the next. */
export function marksForDays({ sections }: PhotoDaysLayout): PhotoMark[] {
  const marks: PhotoMark[] = [];
  for (const { day, top, height } of sections) {
    const month = day.date?.slice(0, 7) ?? null;
    const last = marks[marks.length - 1];
    if (last && last.month === month) {
      last.count += day.shapes.length;
      last.bottom = top + height;
      continue;
    }
    marks.push({ month, count: day.shapes.length, top, bottom: top + height });
  }
  return marks;
}

/** Marks where each month sits among the calendars. Months in one row share their stretch of the page. */
export function marksForMonths(blocks: readonly PhotoMonthBlock[]): PhotoMark[] {
  return blocks.map(({ month, top, height }) => ({ month: month.key, count: month.count, top, bottom: top + height }));
}

/** A page of months and the height of the screen it is seen through. */
export interface PhotoTrackPage {
  marks: readonly PhotoMark[];
  height: number;
  viewport: number;
}

/**
 * Where the page is on a track that gives every month an equal share: the month's index plus how far through
 * it the page is. The first visible offset counts, except over the last two screens. There the spot moves down
 * to the end of the page, so the months that cannot reach the top of the screen have their place as well.
 */
export function trackPositionAt(page: PhotoTrackPage, offset: number): number {
  const { start, pace } = trackEnding(page);
  const spot = Math.min(page.height, offset <= start ? offset : start + (offset - start) * pace);
  for (const [index, { top, bottom }] of page.marks.entries()) {
    if (spot < bottom || index === page.marks.length - 1) {
      return index + Math.min(1, Math.max(0, (spot - top) / Math.max(1, bottom - top)));
    }
  }
  return 0;
}

/** The first visible offset for a position on the track; the inverse of {@link trackPositionAt}. */
export function offsetAtTrackPosition(page: PhotoTrackPage, position: number): number {
  const { marks } = page;
  if (marks.length === 0) return 0;
  const index = Math.min(marks.length - 1, Math.max(0, Math.floor(position)));
  const { top, bottom } = marks[index];
  const spot = top + Math.min(1, Math.max(0, position - index)) * (bottom - top);
  const { start, pace } = trackEnding(page);
  return spot <= start ? spot : start + (spot - start) / pace;
}

/** Where the last two screens start, and how many pixels of months each of their pixels stands for. */
function trackEnding({ height, viewport }: PhotoTrackPage): { start: number; pace: number } {
  const last = Math.max(0, height - viewport);
  const start = Math.max(0, last - viewport);
  return { start, pace: last > start ? (height - start) / (last - start) : 1 };
}

/** Photos in a month that make it a busy one, even where every other month has fewer. */
const BUSY_MONTH = 30;

/**
 * How many photos each month has, from 0 to 1. Months from the 90th percentile up are all 1, so that one busy
 * month does not hide the differences between the others.
 */
export function photoDensity(marks: readonly PhotoMark[]): number[] {
  const counts = marks.map((mark) => mark.count).sort((left, right) => left - right);
  const full = Math.max(BUSY_MONTH, counts[Math.floor((counts.length - 1) * 0.9)] ?? 0);
  return marks.map((mark) => Math.min(1, mark.count / full) ** 0.65);
}

/** A spot in the timeline that survives a change of size, view, or contents. */
export interface PhotoAnchor {
  date: string | null;
  /** Position of the photo within its day. */
  index: number;
  /** How far the spot is below the top of that photo's row, or of the day's heading for the first one. */
  delta: number;
}

/** The anchor for an offset in the day-by-day layout. */
export function anchorInDays({ sections }: PhotoDaysLayout, offset: number): PhotoAnchor | null {
  const section = sections[Math.min(firstEndingAfter(sections, offset), sections.length - 1)];
  if (!section) return null;
  const { day, rows, top } = section;
  const row = rows[Math.min(firstEndingAfter(rows, offset - top), rows.length - 1)];
  const index = row.start - day.start;
  return { date: day.date, index, delta: offset - top - (index === 0 ? 0 : row.top) };
}

/** Where an anchor is in the day-by-day layout. Falls back to the next older day when its day is gone. */
export function offsetInDays({ sections }: PhotoDaysLayout, anchor: PhotoAnchor): number {
  const section = sections.find(({ day }) => !isNewer(day.date, anchor.date)) ?? sections[sections.length - 1];
  if (!section) return 0;
  if (section.day.date !== anchor.date || anchor.index === 0) {
    return section.top + (section.day.date === anchor.date ? anchor.delta : 0);
  }
  const index = section.day.start + anchor.index;
  const row = section.rows.find((candidate) => candidate.end > index) ?? section.rows[section.rows.length - 1];
  return section.top + row.top + anchor.delta;
}

/** The anchor for an offset among the calendars: the newest day of the month there. */
export function anchorInMonths(blocks: readonly PhotoMonthBlock[], offset: number): PhotoAnchor | null {
  const block = blocks.find(({ top, height }) => top + height > offset) ?? blocks[blocks.length - 1];
  return block ? { date: block.month.days[0].date, index: 0, delta: 0 } : null;
}

/** Where the month of an anchor is among the calendars. */
export function offsetInMonths(blocks: readonly PhotoMonthBlock[], anchor: PhotoAnchor): number {
  const month = anchor.date?.slice(0, 7) ?? null;
  const block = blocks.find((candidate) => !isNewer(candidate.month.key, month)) ?? blocks[blocks.length - 1];
  return block?.top ?? 0;
}

/** Whether one day or month comes before another in the timeline. Photos without a date come last. */
function isNewer(left: string | null, right: string | null): boolean {
  if (left === right || left === null) return false;
  return right === null || left > right;
}
