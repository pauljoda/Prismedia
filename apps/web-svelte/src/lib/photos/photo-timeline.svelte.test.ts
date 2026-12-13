import { beforeEach, describe, expect, it, vi } from "vitest";
import type { EntityCard } from "$lib/api/entities";
import { fetchPhotos, fetchPhotoTimeline } from "$lib/api/photos";
import { PhotoTimelineStore } from "./photo-timeline.svelte";

vi.mock("$lib/api/photos", () => ({
  fetchPhotoDayCovers: vi.fn(),
  fetchPhotos: vi.fn(),
  fetchPhotoTimeline: vi.fn(),
}));

/** A library of `total` photos from one day, named by position. */
function library(total: number) {
  vi.mocked(fetchPhotoTimeline).mockImplementation(async () => ({
    days: [{ date: "2026-12-12", start: 0, shapes: Array(total).fill(100) }],
    total,
  }));
  vi.mocked(fetchPhotos).mockImplementation(async (_filters, offset, limit) => ({
    items: Array.from({ length: Math.min(limit, total - offset) }, (_, index) => ({ id: `photo-${offset + index}` }) as EntityCard),
    total,
  }));
}

describe("photo timeline store", () => {
  beforeEach(() => {
    vi.useFakeTimers();
    vi.clearAllMocks();
  });

  it("loads only the pages that are needed, once", async () => {
    library(450);
    const store = new PhotoTimelineStore(() => ({}));
    await store.load();
    await Promise.all([store.ensurePhotos(190, 210), store.ensurePhotos(195, 205)]);

    expect(vi.mocked(fetchPhotos).mock.calls.map(([, offset]) => offset)).toEqual([100, 200]);
    expect(store.photoAt(205)?.id).toBe("photo-205");
    expect(store.photoAt(300)).toBeUndefined();
    expect(store.loadedAround(205)).toMatchObject({ start: 100, photos: { length: 200 } });

    await store.ensurePhotos(440, 900);
    expect(store.photoAt(449)?.id).toBe("photo-449");
  });

  it("reloads when the library changed, but not while a photo is open", async () => {
    library(450);
    const store = new PhotoTimelineStore(() => ({}));
    await store.load();
    await store.ensurePhotos(0, 10);
    store.hold();
    library(451);
    vi.advanceTimersByTime(10_000);
    await store.ensurePhotos(100, 110);

    expect(store.photoAt(105)).toBeUndefined();
    expect(store.photoAt(5)?.id).toBe("photo-5");
    expect(store.total).toBe(450);

    expect(store.release()).toBe(true);
    await store.ensurePhotos(100, 110);
    await vi.waitFor(() => expect(store.total).toBe(451));
  });
});
