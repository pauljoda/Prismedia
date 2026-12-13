import { beforeEach, describe, expect, it, vi } from "vitest";
import type { Place } from "$lib/api/photo-map";
import { fetchPhotoSelection, setPhotoDate, setPhotoPlace, shiftPhotoDates, type PhotoSelectionSummary } from "$lib/api/photo-review";
import { fetchSelectedPhotoTags, ratePhotos, updatePhotoTags } from "$lib/api/photos";
import { formatShift, minutesBetween, shiftTime } from "./photo-dates";
import { PhotoEdit } from "./photo-edit.svelte";

vi.mock("$lib/api/photo-review", () => ({
  fetchPhotoSelection: vi.fn(),
  setPhotoDate: vi.fn(),
  setPhotoPlace: vi.fn(),
  shiftPhotoDates: vi.fn(),
}));
vi.mock("$lib/api/photos", () => ({ fetchSelectedPhotoTags: vi.fn(), ratePhotos: vi.fn(), updatePhotoTags: vi.fn() }));

const ids = ["a", "b", "c"];
const taken = "2025-12-07T07:47:30";
const place = { name: "Wanaka", area: "Otago, New Zealand", latitude: -44.7, longitude: 169.14 } as Place;

async function editing(summary: Partial<PhotoSelectionSummary> = {}) {
  vi.mocked(fetchSelectedPhotoTags).mockResolvedValue({
    tags: [{ id: "1", name: "mountain", count: 3 }, { id: "2", name: "snow", count: 2 }],
    untagged: 0,
    total: 3,
  });
  vi.mocked(fetchPhotoSelection).mockResolvedValue({
    count: 3, datedCount: 3, firstTakenAt: taken, enteredDateCount: 0, placedCount: 0, enteredPlaceCount: 0, suggestion: null, ...summary,
  });
  const edit = new PhotoEdit(() => ids.length);
  const { signal } = new AbortController();
  await Promise.all([edit.loadTags(ids, false, signal), edit.loadSummary(ids, false, signal)]);
  return edit;
}

const row = (edit: PhotoEdit, name: string) => edit.tagRows.find((tag) => tag.name === name)!;

describe("editing several photos", () => {
  beforeEach(() => {
    vi.resetAllMocks();
    vi.mocked(shiftPhotoDates).mockResolvedValue(true);
  });

  it("moves every photo by what the first one was off", async () => {
    const edit = await editing();
    edit.setFirstTakenAt("2025-12-07T20:47");
    expect([edit.shift, formatShift(edit.shift), edit.firstTakenAt]).toEqual([780, "+13 h", "2025-12-07T20:47:30"]);

    // A field that is not filled in yet, or is on its way to a year, changes nothing.
    edit.setFirstTakenAt("");
    edit.setFirstTakenAt("0002-12-07T20:47");
    expect(edit.shift).toBe(780);

    expect(await edit.apply(ids)).toBe(true);
    expect(shiftPhotoDates).toHaveBeenCalledWith(ids, taken, 780);
    expect(edit.changed).toBe(false);
  });

  it("does not repeat what was saved when a later part failed", async () => {
    const edit = await editing();
    edit.toggleTag(row(edit, "snow"));
    edit.rating = 4;
    edit.moveDates(60);
    vi.mocked(ratePhotos).mockRejectedValueOnce(new Error("offline"));

    expect(await edit.apply(ids)).toBe(false);
    expect([edit.error, edit.saved, edit.shift]).toEqual(["offline", true, 60]);
    expect(shiftPhotoDates).not.toHaveBeenCalled();

    expect(await edit.apply(ids)).toBe(true);
    expect(updatePhotoTags).toHaveBeenCalledTimes(1);
    expect(shiftPhotoDates).toHaveBeenCalledTimes(1);
  });

  it("drops a shift that had already arrived", async () => {
    const edit = await editing();
    edit.moveDates(60);
    vi.mocked(shiftPhotoDates).mockResolvedValueOnce(false);

    expect(await edit.apply(ids)).toBe(false);
    expect([edit.shift, edit.changed, edit.version]).toEqual([0, false, 1]);
    expect(edit.error).not.toBeNull();
  });

  it("leaves a tag alone once its choice is back where it started", async () => {
    const edit = await editing();
    edit.toggleTag(row(edit, "mountain"));
    expect(row(edit, "mountain")).toMatchObject({ on: false, count: 0 });
    edit.toggleTag(row(edit, "mountain"));
    for (const on of [true, false, null]) {
      edit.toggleTag(row(edit, "snow"));
      expect(row(edit, "snow").on).toBe(on);
    }
    expect(edit.changed).toBe(false);

    edit.addTag("Lake");
    edit.addTag("SNOW");
    edit.toggleTag(row(edit, "mountain"));
    await edit.apply(ids);
    expect(updatePhotoTags).toHaveBeenCalledWith(ids, ["Lake", "snow"], ["mountain"]);
  });

  it("fills in missing places unless asked to replace the others", async () => {
    const some = await editing({ placedCount: 1 });
    some.place = place;
    await some.apply(ids);
    expect(setPhotoPlace).toHaveBeenLastCalledWith(ids, place, true);

    const all = await editing({ placedCount: 3 });
    all.place = place;
    await all.apply(ids);
    expect(setPhotoPlace).toHaveBeenLastCalledWith(ids, place, false);
  });

  it("sets one date when no photo has any", async () => {
    const edit = await editing({ datedCount: 0, firstTakenAt: null });
    expect(edit.changed).toBe(false);
    edit.takenAt = "1998-08-02T15:30:00";
    await edit.apply(ids);
    expect(setPhotoDate).toHaveBeenCalledWith(ids, "1998-08-02T15:30:00");
    expect(shiftPhotoDates).not.toHaveBeenCalled();
  });
});

describe("clock shifts", () => {
  it("counts through summer time, months, and fractions of a second", () => {
    expect(shiftTime("2026-03-08T01:30:00.123456", 60)).toBe("2026-03-08T02:30:00");
    expect(shiftTime("2025-12-31T23:30:10", 45)).toBe("2026-01-01T00:15:10");
    expect(minutesBetween("2025-12-07T07:47:59", "2025-12-07T07:48")).toBe(1);
    expect(formatShift(-(2 * 1440 + 5))).toBe("−2 d 5 min");
  });
});
