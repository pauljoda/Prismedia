import {
  fetchPhotoDayCovers,
  fetchPhotos,
  fetchPhotoTimeline,
  type PhotoDay,
  type PhotoFilters,
} from "$lib/api/photos";
import type { EntityCard } from "$lib/api/entities";

/** Photos loaded per request. */
export const PHOTO_PAGE_SIZE = 100;
/** Loaded pages kept in memory; the ones used longest ago are dropped first. */
const MAX_PAGES = 40;
/** Days a single cover request may ask for. */
const MAX_COVER_DAYS = 31;
/** Shortest time between reloads caused by the library changing while the page is open. */
const REFRESH_INTERVAL_MS = 5000;

type LoadState = "loading" | "ready" | "error";

/**
 * Holds the timeline and loads its photos as they are needed. Day sizes and photo shapes arrive first, so
 * the whole page can be laid out; photos and covers fill in by position afterwards.
 */
export class PhotoTimelineStore {
  days = $state.raw<readonly PhotoDay[]>([]);
  total = $state(0);
  loadState = $state<LoadState>("loading");
  errorMessage = $state<string | null>(null);
  /** Set when photos inside the timeline could not be loaded. */
  photoError = $state<string | null>(null);

  private pages = $state.raw<ReadonlyMap<number, readonly EntityCard[]>>(new Map());
  private covers = $state.raw<ReadonlyMap<string, EntityCard>>(new Map());
  private readonly loadingPages = new Map<number, Promise<void>>();
  private readonly loadingCovers = new Set<string>();
  private refreshing = false;
  private abort = new AbortController();
  private loadedAt = 0;
  private held = false;
  private outdated = false;

  constructor(private readonly filters: () => PhotoFilters) {}

  /** Loads the timeline for the current filters. The previous one stays visible until the new one arrives. */
  async load(): Promise<void> {
    this.abort.abort();
    const abort = new AbortController();
    this.abort = abort;
    this.refreshing = true;
    this.loadingPages.clear();
    this.loadingCovers.clear();
    this.loadedAt = Date.now();
    this.outdated = false;
    if (this.loadState === "error") this.loadState = "loading";
    try {
      const timeline = await fetchPhotoTimeline(this.filters(), { signal: abort.signal });
      if (abort.signal.aborted) return;
      this.days = timeline.days;
      this.total = timeline.total;
      this.pages = new Map();
      this.covers = new Map();
      this.photoError = null;
      this.errorMessage = null;
      this.loadState = "ready";
    } catch (error) {
      if (abort.signal.aborted) return;
      this.errorMessage = messageOf(error);
      this.loadState = "error";
    } finally {
      if (!abort.signal.aborted) this.refreshing = false;
    }
  }

  /** Keeps positions as they are while a photo is open, even if the library changes meanwhile. */
  hold(): void {
    this.held = true;
  }

  /** Ends {@link hold} and reports whether the library changed, so that the timeline needs loading again. */
  release(): boolean {
    this.held = false;
    return this.outdated;
  }

  /** Stops outstanding requests when the page goes away. */
  dispose(): void {
    this.abort.abort();
  }

  /** The photo at a position, once loaded. */
  photoAt(index: number): EntityCard | undefined {
    return this.pages.get(Math.floor(index / PHOTO_PAGE_SIZE))?.[index % PHOTO_PAGE_SIZE];
  }

  /** The photo that represents a day, once loaded. */
  coverFor(date: string): EntityCard | undefined {
    return this.covers.get(date);
  }

  /** The loaded photos around a position, in whole pages, with the position of the first one. */
  loadedAround(index: number): { start: number; photos: EntityCard[] } {
    const page = Math.floor(index / PHOTO_PAGE_SIZE);
    const first = this.pages.has(page - 1) ? page - 1 : page;
    const photos: EntityCard[] = [];
    for (let next = first; next <= page + 1; next += 1) {
      const loaded = this.pages.get(next);
      if (!loaded) break;
      photos.push(...loaded);
    }
    return { start: first * PHOTO_PAGE_SIZE, photos };
  }

  /** Reads every photo of a day, without keeping the ones that are not on screen. */
  readDay(day: PhotoDay): Promise<EntityCard[]> {
    return this.readPhotos(day.start, day.start + day.shapes.length);
  }

  /** Reads every photo of the timeline by day, without keeping the ones that are not on screen. */
  async readDays(): Promise<{ date: string | null; photos: EntityCard[] }[]> {
    const { days } = this;
    const photos = await this.readPhotos(0, this.total);
    return days.map(({ date, start, shapes }) => ({ date, photos: photos.slice(start, start + shapes.length) }));
  }

  /** Loads the photos at positions from `start` up to `end` that are not here yet. */
  async ensurePhotos(start: number, end: number): Promise<void> {
    const first = Math.floor(Math.max(0, start) / PHOTO_PAGE_SIZE);
    const last = Math.floor((Math.min(end, this.total) - 1) / PHOTO_PAGE_SIZE);
    const loads: Promise<void>[] = [];
    for (let page = first; page <= last; page += 1) {
      if (!this.pages.has(page)) loads.push(this.loadPage(page));
    }
    await Promise.all(loads);
  }

  /** Reads photos at the given positions again, for changes made elsewhere. */
  async refreshPhotos(indexes: Iterable<number>): Promise<void> {
    const pages = new Set([...indexes].map((index) => Math.floor(index / PHOTO_PAGE_SIZE)));
    await Promise.all([...pages].map((page) => this.loadPage(page)));
  }

  /** Loads the cover photos for days that do not have one yet. */
  async ensureCovers(dates: readonly string[]): Promise<void> {
    const missing = dates.filter((date) => !this.covers.has(date) && !this.loadingCovers.has(date));
    const signal = this.abort.signal;
    for (const date of missing) this.loadingCovers.add(date);
    const batches = Array.from(
      { length: Math.ceil(missing.length / MAX_COVER_DAYS) },
      (_, index) => missing.slice(index * MAX_COVER_DAYS, (index + 1) * MAX_COVER_DAYS),
    );
    await Promise.all(batches.map(async (batch) => {
      try {
        const covers = await fetchPhotoDayCovers(this.filters(), batch, { signal });
        if (!signal.aborted) this.covers = new Map([...this.covers, ...covers]);
      } catch (error) {
        if (!signal.aborted) this.photoError = messageOf(error);
      } finally {
        if (!signal.aborted) for (const date of batch) this.loadingCovers.delete(date);
      }
    }));
  }

  /** Applies a saved change to a photo wherever it is shown. */
  updatePhoto(id: string, change: Partial<EntityCard>): void {
    const apply = (photo: EntityCard) => (photo.id === id ? { ...photo, ...change } : photo);
    this.pages = new Map([...this.pages].map(([page, photos]) => [page, photos.map(apply)]));
    this.covers = new Map([...this.covers].map(([date, photo]) => [date, apply(photo)]));
  }

  private async readPhotos(start: number, end: number): Promise<EntityCard[]> {
    // Offsets belong to the snapshot that supplied the day headers. A pending filter change
    // or a changed item count makes those offsets unsafe for a bulk action.
    if (this.refreshing) throw new Error("Wait for the timeline to finish updating.");
    const { signal } = this.abort;
    const filters = this.filters();
    const photos: EntityCard[] = [];
    for (let offset = start; offset < end; offset += PHOTO_PAGE_SIZE) {
      const limit = Math.min(PHOTO_PAGE_SIZE, end - offset);
      const { items, total } = await fetchPhotos(filters, offset, limit, { signal });
      signal.throwIfAborted();
      if (total !== this.total || items.length !== limit) throw new Error("The timeline changed. Reload it before selecting photos.");
      photos.push(...items);
    }
    return photos;
  }

  private loadPage(page: number): Promise<void> {
    const running = this.loadingPages.get(page);
    if (running) return running;

    const signal = this.abort.signal;
    const load = fetchPhotos(this.filters(), page * PHOTO_PAGE_SIZE, PHOTO_PAGE_SIZE, { signal })
      .then(({ items, total }) => {
        if (signal.aborted) return;
        if (total !== this.total) {
          // Photos were added or removed, so positions no longer line up.
          this.outdated = true;
          if (this.held) return;
          if (Date.now() - this.loadedAt > REFRESH_INTERVAL_MS) {
            void this.load();
            return;
          }
        }
        const pages = new Map(this.pages);
        pages.delete(page);
        pages.set(page, items);
        for (const oldest of pages.keys()) {
          if (pages.size <= MAX_PAGES) break;
          pages.delete(oldest);
        }
        this.pages = pages;
        this.photoError = null;
      })
      .catch((error: unknown) => {
        if (!signal.aborted) this.photoError = messageOf(error);
      })
      .finally(() => {
        if (this.loadingPages.get(page) === load) this.loadingPages.delete(page);
      });
    this.loadingPages.set(page, load);
    return load;
  }
}

function messageOf(error: unknown): string {
  return error instanceof Error ? error.message : String(error);
}
