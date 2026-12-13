import type { Component } from "svelte";
import { Aperture, CalendarX2, Copy, ImagePlus, Layers, MapPinOff, Smartphone, TagsIcon, Trash2 } from "@lucide/svelte";
import { PHOTO_REVIEW_LIST, type PhotoReviewListCode } from "$lib/api/generated/codes";

/** The photos marked for deletion, shown beside the lists the server keeps. */
export const TRASH_VIEW = "trash";
export type ReviewView = PhotoReviewListCode | typeof TRASH_VIEW;

/** Every part of the Review page in display order. */
export const REVIEW_VIEWS: { id: ReviewView; label: string; icon: Component }[] = [
  { id: PHOTO_REVIEW_LIST.new, label: "New photos", icon: ImagePlus },
  { id: PHOTO_REVIEW_LIST.untagged, label: "Untagged", icon: TagsIcon },
  { id: PHOTO_REVIEW_LIST.noDate, label: "No date", icon: CalendarX2 },
  { id: PHOTO_REVIEW_LIST.noPlace, label: "No place", icon: MapPinOff },
  { id: PHOTO_REVIEW_LIST.similar, label: "Similar", icon: Layers },
  { id: PHOTO_REVIEW_LIST.duplicates, label: "Duplicates", icon: Copy },
  { id: PHOTO_REVIEW_LIST.screenshots, label: "Screenshots", icon: Smartphone },
  { id: PHOTO_REVIEW_LIST.blurry, label: "Blurry", icon: Aperture },
  { id: TRASH_VIEW, label: "Trash", icon: Trash2 },
];

/** Reads a part of the page from its address. Anything unknown leads to new photos. */
export function reviewViewFrom(value: string | null): ReviewView {
  return REVIEW_VIEWS.find(({ id }) => id === value)?.id ?? PHOTO_REVIEW_LIST.new;
}

/** Whether a list compares photos with each other instead of showing them one at a time. */
export function isGroupedList(view: ReviewView): boolean {
  return view === PHOTO_REVIEW_LIST.similar || view === PHOTO_REVIEW_LIST.duplicates;
}
