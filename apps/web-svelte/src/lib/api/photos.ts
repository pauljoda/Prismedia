import {
  getPhotoAlbum,
  getPhotoTimeline,
  listPhotoAlbums,
  listPhotoDayCovers,
  listPhotos,
  listPhotoTags,
  listSelectedPhotoTags,
  ratePhotos as ratePhotosRequest,
  updatePhotoTags as updatePhotoTagsRequest,
} from "$lib/api/generated/prismedia";
import type {
  GetPhotoTimelineParams,
  PhotoAlbum as PhotoAlbumResponse,
  PhotoAlbumsResponse,
  PhotoDayCoversResponse,
  PhotoPageResponse,
  PhotosUpdatedResponse,
  PhotoTagsResponse,
  PhotoTagsUpdateResponse,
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

/** A tag and how many of the photos that were asked about have it. */
export interface PhotoTag {
  id: string;
  name: string;
  count: number;
}

/** The tags of a set of photos, the most used first. */
export interface PhotoTags {
  tags: PhotoTag[];
  untagged: number;
  total: number;
}

/** Most photos the server retags in one request. */
const TAG_UPDATE_SIZE = 200;
/** Most photos the server rates in one request. */
const RATING_UPDATE_SIZE = 1000;

/** Counts the tags of every matching photo. */
export async function fetchPhotoTags(filters: PhotoFilters, options?: RequestOptions): Promise<PhotoTags> {
  return toPhotoTags(await listPhotoTags(filters, requestInit(options)));
}

/** Counts the tags of individual photos. */
export async function fetchSelectedPhotoTags(
  photoIds: string[],
  hideNsfw?: boolean,
  options?: RequestOptions,
): Promise<PhotoTags> {
  return toPhotoTags(await listSelectedPhotoTags({ photoIds }, { hideNsfw }, requestInit(options)));
}

/** Adds tags to photos and removes tags from them, by name. Other tags on the photos stay. */
export async function updatePhotoTags(photoIds: string[], add: string[], remove: string[]): Promise<void> {
  for (let start = 0; start < photoIds.length; start += TAG_UPDATE_SIZE) {
    const batch = photoIds.slice(start, start + TAG_UPDATE_SIZE);
    unwrapGenerated<PhotoTagsUpdateResponse>(
      await updatePhotoTagsRequest({ photoIds: batch, add, remove }),
      "Failed to update tags",
    );
  }
}

/** Gives photos the same rating from the signed-in user, or takes their ratings back. */
export async function ratePhotos(photoIds: string[], value: number | null): Promise<void> {
  for (let start = 0; start < photoIds.length; start += RATING_UPDATE_SIZE) {
    unwrapGenerated<PhotosUpdatedResponse>(
      await ratePhotosRequest({ photoIds: photoIds.slice(start, start + RATING_UPDATE_SIZE), value }),
      "Failed to rate photos",
    );
  }
}

function toPhotoTags(response: { data: unknown; status: number }): PhotoTags {
  const { tags, untaggedCount, totalCount } = unwrapGenerated<PhotoTagsResponse>(response, "Failed to load tags");
  return {
    tags: tags.map((tag) => ({ ...tag, count: Number(tag.count) })),
    untagged: Number(untaggedCount),
    total: Number(totalCount),
  };
}

/** A collection that holds photos, or the folder a phone backs its photos up to. */
export interface PhotoAlbum extends Omit<PhotoAlbumResponse, "photoCount"> {
  count: number;
}

/** Loads every album the viewer may open, by title. */
export async function fetchPhotoAlbums(hideNsfw: boolean, options?: RequestOptions): Promise<PhotoAlbum[]> {
  const { albums } = unwrapGenerated<PhotoAlbumsResponse>(
    await listPhotoAlbums({ hideNsfw }, requestInit(options)),
    "Failed to load albums",
  );
  return albums.map(toPhotoAlbum);
}

/** Loads one album. */
export async function fetchPhotoAlbum(id: string, hideNsfw: boolean, options?: RequestOptions): Promise<PhotoAlbum> {
  return toPhotoAlbum(unwrapGenerated<PhotoAlbumResponse>(
    await getPhotoAlbum(id, { hideNsfw }, requestInit(options)),
    "Failed to load the album",
  ));
}

function toPhotoAlbum({ photoCount, ...album }: PhotoAlbumResponse): PhotoAlbum {
  return { ...album, count: Number(photoCount) };
}
