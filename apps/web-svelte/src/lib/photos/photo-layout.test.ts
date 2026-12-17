import { describe, expect, it } from "vitest";
import type { PhotoDay } from "$lib/api/photos";
import {
  anchorInDays,
  groupPhotoMonths,
  itemsInRange,
  layoutPhotoDays,
  layoutPhotoMonths,
  marksForDays,
  offsetAtTrackPosition,
  offsetInDays,
  placePhotos,
  trackPositionAt,
} from "./photo-layout";

const options = { width: 1000, rowHeight: 200, gap: 4, headingHeight: 30, sectionGap: 20 };

function days(...entries: [string | null, number[]][]): PhotoDay[] {
  let start = 0;
  return entries.map(([date, shapes]) => {
    const day = { date, start, shapes };
    start += shapes.length;
    return day;
  });
}

describe("photo day layout", () => {
  it("keeps every photo once, in order, in rows that fill the width near the wanted height", () => {
    const shapes = Array.from({ length: 137 }, (_, index) => [133, 75, 178, 46, 500, 20, 100][index % 7]);
    const { sections, height } = layoutPhotoDays(days(["2026-12-12", shapes], ["2026-12-01", [150]]), options);

    const rows = sections.flatMap((section) => section.rows);
    expect(rows[0].start).toBe(0);
    expect(rows.slice(1).every((row, index) => row.start === rows[index].end)).toBe(true);
    expect(rows[rows.length - 1].end).toBe(138);
    for (const row of sections[0].rows.filter((row) => row.full)) {
      const boxes = placePhotos(row, shapes.slice(row.start, row.end), options.width, options.gap);
      const last = boxes[boxes.length - 1];
      expect(last.left + last.width).toBe(options.width);
      expect(row.height).toBeGreaterThan(120);
      expect(row.height).toBeLessThan(300);
    }
    expect(sections[1].rows).toEqual([{ top: 30, height: 200, start: 137, end: 138, full: false }]);
    expect(height).toBe(sections[1].top + 230);
  });

  it("fits a final photo beside its neighbors without stretching sparse days or crossing day boundaries", () => {
    const { sections } = layoutPhotoDays(
      days(["2026-12-12", [100]], ["2026-12-10", [100, 100, 100, 100, 100, 100]], ["2026-12-09", [100, 100, 100, 100]]),
      options,
    );

    expect(sections[0].rows[0]).toMatchObject({ height: 200, full: false });
    expect(sections[1].rows).toEqual([{ top: 30, start: 1, end: 7, height: 163, full: true }]);
    expect(sections[2].rows).toEqual([{ top: 30, start: 7, end: 11, height: 247, full: true }]);
  });

  it("gives a photo wider than the page a row of its own", () => {
    const { sections } = layoutPhotoDays(days(["2026-12-12", [600, 600, 100]]), options);
    expect(sections[0].rows.map((row) => [row.start, row.end, row.height])).toEqual([[0, 1, 167], [1, 2, 167], [2, 3, 200]]);
  });

  it("finds only what a range shows", () => {
    const { sections } = layoutPhotoDays(days(["2026-03-03", [100]], ["2026-03-02", [100]], ["2026-03-01", [100]]), options);
    expect(itemsInRange(sections, 240, 260).map((section) => section.day.date)).toEqual(["2026-03-02"]);
    expect(itemsInRange(sections, 235, 245)).toEqual([]);
    expect(itemsInRange(sections, -500, 5000)).toHaveLength(3);
  });

  it("finds the same photo again after the page is laid out differently", () => {
    const timeline = days(["2026-03-20", [100]], ["2026-03-01", Array(60).fill(150)], [null, [100]]);
    const before = layoutPhotoDays(timeline, options);
    const row = before.sections[1].rows[4];
    const anchor = anchorInDays(before, before.sections[1].top + row.top + 10);
    expect(anchor).toEqual({ date: "2026-03-01", index: row.start - 1, delta: 10 });

    const after = layoutPhotoDays(timeline, { ...options, width: 400 });
    const moved = after.sections[1].rows.find((candidate) => candidate.end > row.start)!;
    expect(offsetInDays(after, anchor!)).toBe(after.sections[1].top + moved.top + 10);
    expect(offsetInDays(after, { date: "2026-03-10", index: 3, delta: 5 })).toBe(after.sections[1].top);
    expect(offsetInDays(after, { date: "2025-01-01", index: 0, delta: 0 })).toBe(after.sections[2].top);
  });

  it("gives every month its place on the track, up to the end of the page", () => {
    const layout = layoutPhotoDays(
      days(["2026-03-20", [100]], ["2026-03-01", Array(40).fill(150)], ["2025-11-05", [100]], [null, [100]]),
      options,
    );
    const marks = marksForDays(layout);
    expect(marks.map((mark) => [mark.month, mark.count])).toEqual([["2026-03", 41], ["2025-11", 1], [null, 1]]);

    const page = { marks, height: layout.height, viewport: 700 };
    const end = layout.height - page.viewport;
    for (const offset of [0, 260, end - 900, end - 300, end - 1]) {
      expect(offsetAtTrackPosition(page, trackPositionAt(page, offset))).toBeCloseTo(offset);
    }
    // Both months after March are on the last screen, so neither can reach its top.
    expect(marks[1].top).toBeGreaterThan(end);
    expect(trackPositionAt(page, 0)).toBe(0);
    expect(trackPositionAt(page, end)).toBe(3);
    expect(offsetAtTrackPosition(page, 1)).toBeLessThan(offsetAtTrackPosition(page, 2));
  });
});

describe("photo month layout", () => {
  it("places each month as a calendar starting on the viewer's first weekday", () => {
    const months = groupPhotoMonths(days(["2026-12-12", [100, 100]], ["2026-12-01", [100]], ["2026-02-28", [100]], [null, [100]]));
    expect(months.map((month) => [month.key, month.count])).toEqual([["2026-12", 3], ["2026-02", 1]]);

    const placed = { width: 720, columns: 2, gap: 20, cellGap: 0, headingHeight: 50, firstWeekday: 1 };
    const { blocks, height } = layoutPhotoMonths(months, placed);
    expect(blocks.map((block) => [block.left, block.top, block.leading, block.length])).toEqual([[0, 0, 1, 31], [370, 0, 6, 28]]);
    expect(blocks[0].height).toBe(50 + 5 * 50);
    expect(height).toBe(300);
    expect(layoutPhotoMonths(months, { ...placed, firstWeekday: 0 }).blocks[0].leading).toBe(2);
  });
});
