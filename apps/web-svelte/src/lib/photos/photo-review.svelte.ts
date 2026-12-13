import type { EntityCard } from "$lib/api/entities";
import { updateEntityFlags } from "$lib/api/entity-mutations";
import {
  fetchPhotoGroups,
  fetchPhotosToReview,
  setPhotoDate,
  setPhotoPlace,
  setPhotosCompared,
  setPhotosKept,
  type PhotoGroupMember,
  type PhotoReviewScope,
} from "$lib/api/photo-review";
import type { Place } from "$lib/api/photo-map";
import type { PhotoReviewListCode } from "$lib/api/generated/codes";
import type { PhotoTrash } from "./photo-trash.svelte";

/** What was decided about a photo in this visit. */
export const REVIEW_DECISION = { kept: "kept", skipped: "skipped", trashed: "trashed" } as const;
export type ReviewDecision = (typeof REVIEW_DECISION)[keyof typeof REVIEW_DECISION];

export interface ReviewEntry {
  photo: EntityCard;
  decision: ReviewDecision | null;
}

/** Tags offered for a single press, one for each digit from 1. */
export const QUICK_TAG_LIMIT = 9;

const PAGE_SIZE = 40;
/** More photos load once this few are left to look at. */
const LOAD_AHEAD = 12;
const GROUP_PAGE_SIZE = 20;

/** What both ways of reviewing share: loading from one list, reporting errors, and undoing. */
abstract class ReviewQueue {
  loaded = $state(false);
  error = $state<string | null>(null);
  readonly #undo = $state<{ steps: (() => Promise<void>)[] }>({ steps: [] });
  readonly #abort = new AbortController();

  constructor(
    protected readonly list: PhotoReviewListCode,
    protected readonly trash: PhotoTrash,
    protected readonly hideNsfw: boolean,
  ) {}

  get canUndo(): boolean {
    return this.#undo.steps.length > 0;
  }

  dispose(): void {
    this.#abort.abort();
  }

  async undo(): Promise<void> {
    const step = this.#undo.steps.pop();
    if (step) await this.attempt(step);
  }

  protected get signal(): AbortSignal {
    return this.#abort.signal;
  }

  protected remember(step: () => Promise<void>): void {
    this.#undo.steps.push(step);
  }

  protected scope(loadedIds: string[]): PhotoReviewScope {
    return { hideNsfw: this.hideNsfw, excludedPhotoIds: [...new Set([...this.trash.ids, ...loadedIds])] };
  }

  /** Runs a change and reports a failure instead of throwing. */
  protected async attempt(change: () => Promise<void>): Promise<boolean> {
    try {
      await change();
      this.error = null;
      return true;
    } catch (error) {
      if (!this.signal.aborted) this.error = error instanceof Error ? error.message : String(error);
      return false;
    }
  }

  /** Takes back that photos were kept. Photos that were new before are new again. */
  protected async unkeep(photos: EntityCard[]): Promise<void> {
    if (photos.length === 0) return;
    await setPhotosKept(photos.map((photo) => photo.id), false);
    await Promise.all(photos
      .filter((photo) => !photo.isOrganized)
      .map((photo) => updateEntityFlags(photo.id, { isOrganized: false })));
  }
}

/** Goes through the photos of a list one at a time. */
export class PhotoReviewSession extends ReviewQueue {
  entries = $state.raw<ReviewEntry[]>([]);
  index = $state(0);
  /** Photos of the list that are not loaded yet. */
  #waiting = $state(0);
  #loading: Promise<void> | null = null;

  readonly current = $derived(this.entries[this.index]?.photo);
  readonly #open = $derived(this.entries.filter((entry) => entry.decision === null).length);
  /** Photos nobody has decided on yet. */
  readonly left = $derived(this.#open + this.#waiting);
  readonly total = $derived(this.entries.length + this.#waiting);
  readonly finished = $derived(this.loaded && this.left === 0 && !this.current);

  count(decision: ReviewDecision): number {
    return this.entries.filter((entry) => entry.decision === decision).length;
  }

  async load(): Promise<void> {
    await this.#loadMore();
    this.loaded = true;
  }

  goTo(index: number): void {
    this.index = index;
  }

  /** Replaces details of a loaded photo after they were saved. */
  update(id: string, change: Partial<EntityCard>): void {
    this.entries = this.entries.map((entry) =>
      entry.photo.id === id ? { ...entry, photo: { ...entry.photo, ...change } } : entry);
  }

  keep(): Promise<void> {
    return this.#decide(REVIEW_DECISION.kept, (photo) => setPhotosKept([photo.id], true), (photo) => this.unkeep([photo]));
  }

  /** Gives the photo a date, which is all that photos without one need. */
  keepWithDate(takenAt: string): Promise<void> {
    return this.#decide(
      REVIEW_DECISION.kept,
      (photo) => setPhotoDate([photo.id], takenAt),
      (photo) => setPhotoDate([photo.id], null),
    );
  }

  /** Gives the photo a place, which is all that photos without one need. */
  keepWithPlace(place: Place): Promise<void> {
    return this.#decide(
      REVIEW_DECISION.kept,
      (photo) => setPhotoPlace([photo.id], place),
      (photo) => setPhotoPlace([photo.id], null),
    );
  }

  skip(): Promise<void> {
    return this.#decide(REVIEW_DECISION.skipped);
  }

  moveToTrash(): Promise<void> {
    return this.#decide(
      REVIEW_DECISION.trashed,
      async (photo) => this.trash.add([photo.id]),
      async (photo) => this.trash.remove([photo.id]),
    );
  }

  async #decide(
    decision: ReviewDecision,
    apply: (photo: EntityCard) => Promise<void> = async () => {},
    revert: (photo: EntityCard) => Promise<void> = async () => {},
  ): Promise<void> {
    const { index } = this;
    const entry = this.entries[index];
    if (!entry) return;
    // Changing one's mind about an earlier photo starts from where it was before.
    if (entry.decision === REVIEW_DECISION.trashed) this.trash.remove([entry.photo.id]);

    this.#mark(entry.photo.id, decision);
    this.#advance();
    const saved = await this.attempt(() => apply(entry.photo));
    if (!saved) {
      this.#mark(entry.photo.id, entry.decision);
      this.index = index;
      return;
    }
    this.remember(async () => {
      await revert(entry.photo);
      if (entry.decision === REVIEW_DECISION.trashed) this.trash.add([entry.photo.id]);
      this.#mark(entry.photo.id, entry.decision);
      this.index = this.entries.findIndex((candidate) => candidate.photo.id === entry.photo.id);
    });
  }

  #mark(id: string, decision: ReviewDecision | null): void {
    this.entries = this.entries.map((entry) => entry.photo.id === id ? { ...entry, decision } : entry);
  }

  /** Moves to the next open photo, then to one passed over earlier, then past the end. */
  #advance(): void {
    const isOpen = (entry: ReviewEntry) => entry.decision === null;
    const next = this.entries.findIndex((entry, index) => index > this.index && isOpen(entry));
    const earlier = this.#waiting > 0 ? -1 : this.entries.findIndex(isOpen);
    this.index = next >= 0 ? next : earlier >= 0 ? earlier : this.entries.length;
    if (this.#waiting > 0 && this.#open < LOAD_AHEAD) void this.#loadMore();
  }

  #loadMore(): Promise<void> {
    return this.#loading ??= this.attempt(async () => {
      const page = await fetchPhotosToReview(
        this.list,
        this.scope(this.entries.map((entry) => entry.photo.id)),
        PAGE_SIZE,
        { signal: this.signal },
      );
      this.entries = [...this.entries, ...page.items.map((photo) => ({ photo, decision: null }))];
      this.#waiting = Math.max(0, page.total - page.items.length);
    }).then(() => {
      this.#loading = null;
    });
  }
}

/** Copies or repeated shots to choose between. */
export interface ReviewGroup {
  key: string;
  members: PhotoGroupMember[];
  /** Photos of the group that will go to the trash. */
  rejected: string[];
}

/** Compares the groups of a list. Choosing only marks photos; settling a group carries the choice out. */
export class PhotoGroupReview extends ReviewQueue {
  groups = $state.raw<ReviewGroup[]>([]);
  total = $state(0);

  readonly rejected = $derived(this.groups.flatMap((group) =>
    group.members.filter((member) => group.rejected.includes(member.photo.id))));

  async load(): Promise<void> {
    await this.attempt(async () => {
      const page = await fetchPhotoGroups(this.list, this.scope([]), GROUP_PAGE_SIZE, { signal: this.signal });
      const shown = new Map(this.groups.map((group) => [group.key, group]));
      this.groups = page.groups.filter((members) => members.length > 1).map((members) => {
        const key = members.map((member) => member.photo.id).sort().join();
        return shown.get(key) ?? { key, members, rejected: [] };
      });
      this.total = page.total;
    });
    this.loaded = true;
  }

  toggle(group: ReviewGroup, id: string): void {
    this.#reject(group, group.rejected.includes(id)
      ? group.rejected.filter((rejected) => rejected !== id)
      : [...group.rejected, id]);
  }

  keepBest(group: ReviewGroup): void {
    this.#reject(group, group.members.slice(1).map((member) => member.photo.id));
  }

  keepBestInAll(): void {
    this.groups.forEach((group) => this.keepBest(group));
  }

  keepAll(group: ReviewGroup): Promise<void> {
    return this.settle([{ ...group, rejected: [] }]);
  }

  /** Moves the rejected photos of the groups to the trash and records that the others were compared. */
  async settle(groups: ReviewGroup[]): Promise<void> {
    const keys = new Set(groups.map((group) => group.key));
    const rejected = groups.flatMap((group) => group.rejected);
    const kept = groups.flatMap((group) => group.members)
      .map((member) => member.photo)
      .filter((photo) => !rejected.includes(photo.id));
    const keptIds = kept.map((photo) => photo.id);
    const saved = await this.attempt(async () => {
      if (keptIds.length > 0) {
        await setPhotosCompared(keptIds, true);
        await setPhotosKept(keptIds, true);
      }
      this.trash.add(rejected);
    });
    if (!saved) return;

    this.groups = this.groups.filter((group) => !keys.has(group.key));
    this.total = Math.max(0, this.total - keys.size);
    this.remember(async () => {
      this.trash.remove(rejected);
      if (keptIds.length > 0) await setPhotosCompared(keptIds, false);
      await this.unkeep(kept);
      this.groups = [...groups, ...this.groups];
      this.total += keys.size;
    });
    if (this.groups.length === 0 && this.total > 0) await this.load();
  }

  #reject(group: ReviewGroup, rejected: string[]): void {
    this.groups = this.groups.map((candidate) => candidate.key === group.key ? { ...candidate, rejected } : candidate);
  }
}
