import { getPhotoTimeline, listPhotoDayCovers, listPhotos } from "$lib/api/generated/prismedia";
import type {
  GetPhotoTimelineParams,
  PhotoDayCoversResponse,
  PhotoPageResponse,
  PhotoTimelineResponse,
} from "$lib/api/generated/model";
import type { EntityCard } from "$lib/api/entities";
import { requestInit, unwrapGenerated, type RequestOptions } from "$lib/api/generated-response";

/** Filters every photo read accepts, so the timeline, its photos, and its covers always match. */
export type PhotoFilters = GetPhotoTimelineParams;

/** One day in the timeline. */
export interface PhotoDay {
  /** Calendar day (`yyyy-mm-dd`) where the photos were taken; null for photos without a date. */
  date: string | null;
  /** Position of the day's first photo in the whole timeline. */
  start: number;
  /** Each photo's width as a percentage of its height. */
  shapes: number[];
}

export interface PhotoTimeline {
  days: PhotoDay[];
  total: number;
}

/** Loads every day that has photos, with the shape of each photo. */
export async function fetchPhotoTimeline(filters: PhotoFilters, options?: RequestOptions): Promise<PhotoTimeline> {
  const response = unwrapGenerated<PhotoTimelineResponse>(
    await getPhotoTimeline(filters, requestInit(options)),
    "Failed to load photos",
  );
  let start = 0;
  const days = response.days.map((day) => {
    const shapes = day.shapes.map(Number);
    const entry: PhotoDay = { date: day.date, start, shapes };
    start += shapes.length;
    return entry;
  });
  return { days, total: start };
}

/** Loads a run of photos by position in the timeline. */
export async function fetchPhotos(
  filters: PhotoFilters,
  offset: number,
  limit: number,
  options?: RequestOptions,
): Promise<{ items: EntityCard[]; total: number }> {
  const response = unwrapGenerated<PhotoPageResponse>(
    await listPhotos({ ...filters, offset, limit }, requestInit(options)),
    "Failed to load photos",
  );
  return { items: response.items, total: Number(response.totalCount) };
}

/** Loads one representative photo for each given day, keyed by day. Days without photos are left out. */
export async function fetchPhotoDayCovers(
  filters: PhotoFilters,
  days: string[],
  options?: RequestOptions,
): Promise<Map<string, EntityCard>> {
  const response = unwrapGenerated<PhotoDayCoversResponse>(
    await listPhotoDayCovers({ ...filters, days: days.join(",") }, requestInit(options)),
    "Failed to load photos",
  );
  return new Map(response.covers.map((cover) => [cover.date, cover.photo]));
}
