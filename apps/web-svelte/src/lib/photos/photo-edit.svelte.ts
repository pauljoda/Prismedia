import { SvelteMap } from "svelte/reactivity";
import type { Place } from "$lib/api/photo-map";
import {
  fetchPhotoSelection,
  setPhotoDate,
  setPhotoPlace,
  shiftPhotoDates,
  type PhotoSelectionSummary,
} from "$lib/api/photo-review";
import { fetchSelectedPhotoTags, ratePhotos, updatePhotoTags } from "$lib/api/photos";
import { MAX_SHIFT_MINUTES, minutesBetween, shiftTime } from "./photo-dates";

/** A tag of the selected photos and how many of them will have it. */
export interface TagRow {
  name: string;
  count: number;
  /** True for every photo, false for none, null for only some. */
  on: boolean | null;
}

/**
 * Changes made to several photos together. Nothing is saved until {@link apply}, and each part is forgotten
 * as soon as it was saved, so that trying again after an error never repeats one.
 */
export class PhotoEdit {
  /** Minutes by which the dates move. */
  shift = $state(0);
  /** Date for photos that all have none. */
  takenAt = $state<string | null>(null);
  /** Goes back to the dates, or places, in the files. */
  usesFileDates = $state(false);
  usesFilePlaces = $state(false);
  place = $state.raw<Place | null>(null);
  /** Whether a new place also goes to photos that have one. */
  replacesPlaces = $state(false);
  /** New rating, null for none, or undefined to leave ratings as they are. */
  rating = $state<number | null | undefined>(undefined);

  summary = $state.raw<PhotoSelectionSummary | null>(null);
  saving = $state(false);
  error = $state<string | null>(null);
  /** Whether anything was saved. */
  saved = $state(false);
  /** Raised when what is known about the photos has to be read again. */
  version = $state(0);

  private tags = $state.raw<{ name: string; count: number }[]>([]);
  private readonly tagChoices = new SvelteMap<string, { name: string; on: boolean }>();

  readonly tagRows = $derived.by((): TagRow[] => {
    const total = this.count;
    const rows = this.tags.map(({ name, count }) => {
      const on = this.tagChoices.get(keyOf(name))?.on ?? (count >= total ? true : null);
      return { name, count: on === null ? count : on ? total : 0, on };
    });
    const known = new Set(this.tags.map(({ name }) => keyOf(name)));
    const added = [...this.tagChoices].filter(([key, { on }]) => on && !known.has(key));
    return [...rows, ...added.map(([, { name }]) => ({ name, count: total, on: true }))];
  });

  /** Time of the earliest photo once moved. */
  readonly firstTakenAt = $derived.by(() => {
    const first = this.summary?.firstTakenAt;
    return first ? shiftTime(first, this.shift) : null;
  });

  readonly changed = $derived(
    this.tagChoices.size > 0 || this.changesDates || this.usesFilePlaces || this.place !== null || this.rating !== undefined,
  );

  /** @param count Number of photos being changed. */
  constructor(private readonly selected: () => number) {}

  private get count(): number {
    return this.selected();
  }

  /** Whether some of the photos have a place and others do not, so that a new one can fill in what is missing. */
  get keepsPlaces(): boolean {
    const { count, placedCount } = this.summary ?? { count: 0, placedCount: 0 };
    return placedCount > 0 && placedCount < count;
  }

  private get changesDates(): boolean {
    if (this.usesFileDates) return true;
    return this.summary?.datedCount === 0 ? this.takenAt !== null : this.shift !== 0;
  }

  // ---- Reading ----

  async loadTags(photoIds: string[], hideNsfw: boolean | undefined, signal: AbortSignal): Promise<void> {
    const { tags } = await fetchSelectedPhotoTags(photoIds, hideNsfw, { signal });
    if (!signal.aborted) this.tags = tags;
  }

  async loadSummary(photoIds: string[], hideNsfw: boolean | undefined, signal: AbortSignal): Promise<void> {
    const summary = await fetchPhotoSelection(photoIds, this.usesFileDates ? 0 : this.shift, hideNsfw, { signal });
    if (!signal.aborted) this.summary = summary;
  }

  // ---- Choosing ----

  /** Steps a tag through every photo, none, and, where only some have it, back to as it was. */
  toggleTag({ name, on }: TagRow): void {
    const key = keyOf(name);
    const before = this.tags.find((tag) => keyOf(tag.name) === key);
    const startsMixed = before !== undefined && before.count < this.count;
    const next = on === null ? true : on ? false : startsMixed ? null : true;
    if (next === null || (before ? !startsMixed && next : !next)) this.tagChoices.delete(key);
    else this.tagChoices.set(key, { name, on: next });
  }

  addTag(name: string): void {
    const row = this.tagRows.find((tag) => keyOf(tag.name) === keyOf(name));
    if (row?.on === true) return;
    const before = this.tags.find((tag) => keyOf(tag.name) === keyOf(name));
    if (before && before.count >= this.count) this.tagChoices.delete(keyOf(name));
    else this.tagChoices.set(keyOf(name), { name: before?.name ?? name, on: true });
  }

  /** Moves the dates so that the earliest photo is at a given time. Times out of reach are ignored. */
  setFirstTakenAt(value: string): void {
    const first = this.summary?.firstTakenAt;
    if (!value || !first) return;
    const minutes = minutesBetween(first, value);
    if (Math.abs(minutes) <= MAX_SHIFT_MINUTES) this.moveDates(minutes);
  }

  moveDates(minutes: number): void {
    this.shift = minutes;
    this.usesFileDates = false;
  }

  // ---- Saving ----

  /**
   * Saves every change. Dates come last, because they decide whether a place suggestion still fits and
   * must not move again when another part failed.
   *
   * @returns Whether everything was saved.
   */
  async apply(photoIds: string[]): Promise<boolean> {
    this.saving = true;
    this.error = null;
    try {
      await this.saveTags(photoIds);
      await this.savePlace(photoIds);
      if (this.rating !== undefined) {
        await ratePhotos(photoIds, this.rating);
        this.rating = undefined;
        this.saved = true;
      }
      return await this.saveDates(photoIds);
    } catch (cause) {
      this.error = cause instanceof Error ? cause.message : String(cause);
      return false;
    } finally {
      this.saving = false;
    }
  }

  private async saveTags(photoIds: string[]): Promise<void> {
    if (this.tagChoices.size === 0) return;
    const choices = [...this.tagChoices.values()];
    await updatePhotoTags(
      photoIds,
      choices.filter(({ on }) => on).map(({ name }) => name),
      choices.filter(({ on }) => !on).map(({ name }) => name),
    );
    this.tags = this.tagRows.filter(({ count }) => count > 0).map(({ name, count }) => ({ name, count }));
    this.tagChoices.clear();
    this.saved = true;
  }

  private async savePlace(photoIds: string[]): Promise<void> {
    if (!this.usesFilePlaces && !this.place) return;
    if (this.usesFilePlaces) await setPhotoPlace(photoIds, null);
    else await setPhotoPlace(photoIds, this.place, this.keepsPlaces && !this.replacesPlaces);
    this.usesFilePlaces = false;
    this.place = null;
    this.saved = true;
  }

  private async saveDates(photoIds: string[]): Promise<boolean> {
    if (!this.changesDates) return true;
    if (this.usesFileDates) await setPhotoDate(photoIds, null);
    else if (this.summary?.firstTakenAt) {
      const moved = await shiftPhotoDates(photoIds, this.summary.firstTakenAt, this.shift);
      if (!moved) {
        // Someone else changed the dates, or an earlier try did arrive. The photos are shown as they are now.
        this.shift = 0;
        this.version += 1;
        this.saved = true;
        this.error = "The dates had already changed";
        return false;
      }
    } else await setPhotoDate(photoIds, this.takenAt);
    this.usesFileDates = false;
    this.shift = 0;
    this.takenAt = null;
    this.saved = true;
    return true;
  }
}

function keyOf(name: string): string {
  return name.trim().toLowerCase();
}
