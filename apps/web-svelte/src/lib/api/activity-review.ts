import { getActivityReview, getActivityReviewYears } from "$lib/api/generated/prismedia";
import type { ActivityReviewResponse, ActivityReviewYearsResponse } from "$lib/api/generated/model";
import type { ReviewWindow } from "$lib/review/review-window";

/**
 * The generated client types every number as `number | string`, although the server always sends numbers.
 * Reviews are read through this once, so no card has to convert them again.
 */
export type Plain<T> = number extends T
  ? Exclude<T, string>
  : T extends readonly (infer Item)[]
    ? Plain<Item>[]
    : T extends object
      ? { [Key in keyof T]: Plain<T[Key]> }
      : T;

export type ReviewResponse = Plain<ActivityReviewResponse>;
export type ReviewYears = Plain<ActivityReviewYearsResponse>;

/** Where the viewer is: the zone keeps true calendar days, the offset is the fallback for an unknown zone. */
function viewerClock() {
  return {
    timeZone: Intl.DateTimeFormat().resolvedOptions().timeZone || undefined,
    utcOffsetMinutes: -new Date().getTimezoneOffset(),
  };
}

/** The signed-in viewer's own review of a year or window. */
export async function fetchActivityReview(window: ReviewWindow, hideNsfw: boolean, signal?: AbortSignal): Promise<ReviewResponse> {
  const response = await getActivityReview({ ...window, ...viewerClock(), hideNsfw }, { signal });
  if (response.status !== 200) throw new Error("This review could not be made.");
  return response.data as ReviewResponse;
}

/** The year to put first today, and the earlier ones worth offering. */
export async function fetchActivityReviewYears(hideNsfw: boolean, signal?: AbortSignal): Promise<ReviewYears> {
  return (await getActivityReviewYears({ ...viewerClock(), hideNsfw }, { signal })).data as ReviewYears;
}
