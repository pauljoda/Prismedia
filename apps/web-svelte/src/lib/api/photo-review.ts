import {
  describePhotoSelection,
  listPhotoGroupsToReview,
  listPhotoReviewLists,
  listPhotosToReview,
  organizeNewPhotos as organizeNewPhotosRequest,
  setPhotoDate as setPhotoDateRequest,
  setPhotoPlace as setPhotoPlaceRequest,
  setPhotosCompared as setPhotosComparedRequest,
  setPhotosKept as setPhotosKeptRequest,
  shiftPhotoDates as shiftPhotoDatesRequest,
  suggestPhotoPlace as suggestPhotoPlaceRequest,
} from "$lib/api/generated/prismedia";
import type {
  PhotoGroupMember as PhotoGroupMemberResponse,
  PhotoGroupsResponse,
  PhotoPageResponse,
  PhotoPlaceSuggestion as PhotoPlaceSuggestionResponse,
  PhotoReviewListsResponse,
  PhotoSelectionSummary as PhotoSelectionSummaryResponse,
  PhotosUpdatedResponse,
} from "$lib/api/generated/model";
import { PROBLEM_CODE, type PhotoReviewListCode } from "$lib/api/generated/codes";
import type { EntityCard } from "$lib/api/entities";
import { toPlace, type Place } from "$lib/api/photo-map";
import { requestInit, unwrapGenerated, type RequestOptions } from "$lib/api/generated-response";
import { ApiError } from "$lib/api/orval-fetch";
import { numberValue } from "$lib/utils/format";

/** Which photos a review works with. */
export interface PhotoReviewScope {
  hideNsfw: boolean;
  /** Photos to leave out, such as those waiting in the trash. */
  excludedPhotoIds: string[];
}

/** Number of photos, or of groups, in each review list. */
export type PhotoReviewCounts = Partial<Record<PhotoReviewListCode, number>>;

/** One photo of a group, with what helps to choose between them. */
export interface PhotoGroupMember {
  photo: EntityCard;
  takenAt: string | null;
  width: number | null;
  height: number | null;
  sizeBytes: number;
  folder: string | null;
  sharpness: number | null;
  hasPlace: boolean;
  tagCount: number;
}

/** Counts what each review list holds. */
export async function fetchPhotoReviewCounts(
  { hideNsfw, excludedPhotoIds }: PhotoReviewScope,
  options?: RequestOptions,
): Promise<PhotoReviewCounts> {
  const { lists } = unwrapGenerated<PhotoReviewListsResponse>(
    await listPhotoReviewLists({ excludedPhotoIds }, { hideNsfw }, requestInit(options)),
    "Failed to load the review lists",
  );
  return Object.fromEntries(lists.map(({ list, count }) => [list, Number(count)]));
}

/** Loads the next photos of a review list, newest first, with how many the list holds in all. */
export async function fetchPhotosToReview(
  list: PhotoReviewListCode,
  { hideNsfw, excludedPhotoIds }: PhotoReviewScope,
  limit: number,
  options?: RequestOptions,
): Promise<{ items: EntityCard[]; total: number }> {
  const response = unwrapGenerated<PhotoPageResponse>(
    await listPhotosToReview({ list, excludedPhotoIds, limit }, { hideNsfw }, requestInit(options)),
    "Failed to load photos",
  );
  return { items: response.items, total: Number(response.totalCount) };
}

/** Loads groups of photos to compare. The photo most worth keeping comes first in each. */
export async function fetchPhotoGroups(
  list: PhotoReviewListCode,
  { hideNsfw, excludedPhotoIds }: PhotoReviewScope,
  limit: number,
  options?: RequestOptions,
): Promise<{ groups: PhotoGroupMember[][]; total: number }> {
  const response = unwrapGenerated<PhotoGroupsResponse>(
    await listPhotoGroupsToReview({ list, excludedPhotoIds, limit }, { hideNsfw }, requestInit(options)),
    "Failed to load photos",
  );
  return {
    groups: response.groups.map(({ photos }) => photos.map(toGroupMember)),
    total: Number(response.totalCount),
  };
}

function toGroupMember(member: PhotoGroupMemberResponse): PhotoGroupMember {
  return {
    ...member,
    width: numberValue(member.width),
    height: numberValue(member.height),
    sizeBytes: numberValue(member.sizeBytes) ?? 0,
    sharpness: numberValue(member.sharpness),
    tagCount: Number(member.tagCount),
  };
}

/** Most photos the server changes in one request. */
const UPDATE_SIZE = 1000;
/** Photos per request when the server reads their files again, which takes longer. */
const READ_SIZE = 200;

/** Records that photos were looked at and kept, which also organizes them, or takes only that record back. */
export function setPhotosKept(photoIds: string[], kept: boolean): Promise<void> {
  return inBatches(photoIds, (batch) => setPhotosKeptRequest({ photoIds: batch, kept }));
}

/** Records that photos were compared with each other, or takes that back. */
export function setPhotosCompared(photoIds: string[], compared: boolean): Promise<void> {
  return inBatches(photoIds, (batch) => setPhotosComparedRequest({ photoIds: batch, compared }));
}

/** Sets the local time at which photos were taken, or goes back to what their files say. The files are not changed. */
export function setPhotoDate(photoIds: string[], takenAt: string | null): Promise<void> {
  return inBatches(photoIds, (batch) => setPhotoDateRequest({ photoIds: batch, takenAt }), takenAt ? UPDATE_SIZE : READ_SIZE);
}

/**
 * Moves the dates of photos by the same number of minutes. All photos go in one request, and the server
 * refuses when the earliest is no longer at `firstTakenAt`, so trying again never moves photos twice.
 *
 * @returns Whether the photos still had the dates the shift was worked out from.
 */
export async function shiftPhotoDates(photoIds: string[], firstTakenAt: string, minutes: number): Promise<boolean> {
  try {
    unwrapGenerated<PhotosUpdatedResponse>(
      await shiftPhotoDatesRequest({ photoIds, firstTakenAt, minutes }),
      "Failed to change the dates",
    );
    return true;
  } catch (error) {
    if (error instanceof ApiError && error.problemCode === PROBLEM_CODE.photoDatesChanged) return false;
    throw error;
  }
}

/**
 * Sets where photos were taken, or goes back to what their files say. The files are not changed. With
 * `onlyMissing`, photos that already have a place keep it.
 */
export function setPhotoPlace(photoIds: string[], place: Place | null, onlyMissing = false): Promise<void> {
  const [latitude, longitude] = [place?.latitude ?? null, place?.longitude ?? null];
  return inBatches(
    photoIds,
    (batch) => setPhotoPlaceRequest({ photoIds: batch, latitude, longitude, onlyMissing }),
    place ? UPDATE_SIZE : READ_SIZE,
  );
}

/** The dates and places of photos picked to be changed together. */
export interface PhotoSelectionSummary {
  count: number;
  datedCount: number;
  /** Local time of the earliest photo; null when none has a date. */
  firstTakenAt: string | null;
  /** Number of photos whose date, or place, a person entered. */
  enteredDateCount: number;
  placedCount: number;
  enteredPlaceCount: number;
  /** Where the photos without a place were probably taken. */
  suggestion: PhotoPlaceSuggestion | null;
}

/** Describes photos picked to be changed together, with a place that fits their dates once moved. */
export async function fetchPhotoSelection(
  photoIds: string[],
  shiftMinutes: number,
  hideNsfw?: boolean,
  options?: RequestOptions,
): Promise<PhotoSelectionSummary> {
  const { firstTakenAt, suggestion, ...counts } = unwrapGenerated<PhotoSelectionSummaryResponse>(
    await describePhotoSelection({ photoIds, shiftMinutes }, { hideNsfw }, requestInit(options)),
    "Failed to read the photos",
  );
  return {
    count: Number(counts.count),
    datedCount: Number(counts.datedCount),
    firstTakenAt,
    enteredDateCount: Number(counts.enteredDateCount),
    placedCount: Number(counts.placedCount),
    enteredPlaceCount: Number(counts.enteredPlaceCount),
    suggestion: toSuggestion(suggestion),
  };
}

/** Where another photo was taken at nearly the same time. */
export interface PhotoPlaceSuggestion {
  place: Place;
  minutesApart: number;
}

/** Guesses where a photo was taken. Returns null without any photo close enough in time. */
export async function suggestPhotoPlace(
  id: string,
  hideNsfw: boolean,
  options?: RequestOptions,
): Promise<PhotoPlaceSuggestion | null> {
  return toSuggestion(unwrapGenerated<PhotoPlaceSuggestionResponse>(
    await suggestPhotoPlaceRequest(id, { hideNsfw }, requestInit(options)),
    "Failed to suggest a place",
  ));
}

function toSuggestion({ place, minutesApart }: PhotoPlaceSuggestionResponse): PhotoPlaceSuggestion | null {
  return place && { place: toPlace(place), minutesApart: Number(minutesApart) };
}

/** Marks every new photo as organized. Suggestions about photos nobody looked at stay. */
export async function organizeNewPhotos({ hideNsfw, excludedPhotoIds }: PhotoReviewScope): Promise<void> {
  unwrapGenerated<PhotosUpdatedResponse>(
    await organizeNewPhotosRequest({ excludedPhotoIds }, { hideNsfw }),
    "Failed to update photos",
  );
}

async function inBatches(
  photoIds: string[],
  update: (batch: string[]) => Promise<{ data: unknown; status: number }>,
  size = UPDATE_SIZE,
): Promise<void> {
  for (let start = 0; start < photoIds.length; start += size) {
    unwrapGenerated<PhotosUpdatedResponse>(
      await update(photoIds.slice(start, start + size)),
      "Failed to update photos",
    );
  }
}
