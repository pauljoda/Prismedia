import { onMount } from "svelte";
import type { PhotoFilters } from "$lib/api/photos";
import { fetchAccessibleLibraryRoots } from "$lib/api/settings";
import { buildServerQueryFromFilters } from "$lib/entities/entity-grid";
import { useNsfw } from "$lib/nsfw/store.svelte";
import { loadPhotoPrefs, savePhotoPrefs } from "./photo-prefs";

const SEARCH_DELAY_MS = 250;

/**
 * The search, library, and filter choices shared by the photo pages, and the photo filters they amount to.
 * Create it while a component initializes; everything except the search text is remembered on this device.
 */
export class PhotoControls {
  prefs = $state(loadPhotoPrefs());
  query = $state("");

  private appliedQuery = $state("");
  private libraries = $state.raw<{ id: string; label: string; isNsfw: boolean }[]>([]);
  private readonly nsfw = useNsfw();

  readonly visibleLibraries = $derived(this.libraries.filter((library) => this.nsfw.mode !== "off" || !library.isNsfw));
  /** Whether anything the viewer chose leaves photos out. */
  readonly filtered = $derived(Boolean(this.appliedQuery || this.prefs.filterIds.length > 0 || this.prefs.libraryRootId));
  readonly filters = $derived.by((): PhotoFilters => {
    const { favorite, organized, nsfw, ratingMin, ratingMax, unrated } = buildServerQueryFromFilters(this.prefs.filterIds);
    return {
      query: this.appliedQuery || undefined,
      hideNsfw: this.nsfw.mode === "off" || undefined,
      libraryRootId: this.prefs.libraryRootId ?? undefined,
      favorite: favorite ?? undefined,
      organized: organized ?? undefined,
      nsfw: nsfw ?? undefined,
      ratingMin: ratingMin ?? undefined,
      ratingMax: ratingMax ?? undefined,
      unrated: unrated ?? undefined,
    };
  });

  constructor() {
    onMount(() => {
      void fetchAccessibleLibraryRoots()
        .then((roots) => {
          this.libraries = roots.filter((root) => root.scanImages);
          if (!this.libraries.some((library) => library.id === this.prefs.libraryRootId)) this.prefs.libraryRootId = null;
        })
        .catch(() => {
          // Without the list the page still works; only the library choice is missing.
        });
    });

    $effect(() => savePhotoPrefs($state.snapshot(this.prefs)));

    $effect(() => {
      const next = this.query.trim();
      const timer = window.setTimeout(() => (this.appliedQuery = next), SEARCH_DELAY_MS);
      return () => window.clearTimeout(timer);
    });
  }

  /** Searches right away, without waiting for typing to pause. */
  search(query: string): void {
    this.query = query;
    this.appliedQuery = query.trim();
  }

  clear(): void {
    this.search("");
    this.prefs.filterIds = [];
    this.prefs.libraryRootId = null;
  }
}
