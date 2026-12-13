<script lang="ts">
  import { onMount, untrack } from "svelte";
  import { MediaQuery } from "svelte/reactivity";
  import { Alert, Button } from "@prismedia/ui-svelte";
  import { Camera, SearchX } from "@lucide/svelte";
  import type { EntityCard } from "$lib/api/entities";
  import { updateEntityFlags } from "$lib/api/entity-mutations";
  import type { PhotoDay, PhotoFilters } from "$lib/api/photos";
  import { fetchAccessibleLibraryRoots } from "$lib/api/settings";
  import EntityLightbox from "$lib/components/EntityLightbox.svelte";
  import PageHeader from "$lib/components/PageHeader.svelte";
  import StatePlaceholder from "$lib/components/StatePlaceholder.svelte";
  import DeleteMediaDialog from "$lib/components/entities/DeleteMediaDialog.svelte";
  import { clearEntityIndexPageCache } from "$lib/components/entities/entity-index-page.svelte";
  import { entityAccentForKind } from "$lib/entities/entity-accent";
  import { ENTITY_KIND } from "$lib/entities/entity-codes";
  import {
    buildServerQueryFromFilters,
    entityCardToThumbnailCard,
    type EntityGridBulkAction,
  } from "$lib/entities/entity-grid";
  import { elementSize } from "$lib/hooks/element-size.svelte";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import { firstWeekday, photoAnniversaries } from "$lib/photos/photo-dates";
  import {
    anchorInDays,
    anchorInMonths,
    groupPhotoMonths,
    itemsInRange,
    layoutPhotoDays,
    layoutPhotoMonths,
    marksForDays,
    marksForMonths,
    offsetInDays,
    offsetInMonths,
    photosInRange,
    type PhotoAnchor,
  } from "$lib/photos/photo-layout";
  import { loadPhotoPrefs, PHOTO_VIEW, photoRowHeight, savePhotoPrefs, type PhotoView } from "$lib/photos/photo-prefs";
  import { PhotoScroll } from "$lib/photos/photo-scroll.svelte";
  import { PhotoSelection } from "$lib/photos/photo-selection.svelte";
  import { PHOTO_PAGE_SIZE, PhotoTimelineStore } from "$lib/photos/photo-timeline.svelte";
  import { usePageSnapshots } from "$lib/stores/page-snapshots.svelte";
  import PhotoAnniversaries from "./PhotoAnniversaries.svelte";
  import PhotoDays from "./PhotoDays.svelte";
  import PhotoMonths from "./PhotoMonths.svelte";
  import PhotoScrubber from "./PhotoScrubber.svelte";
  import PhotoToolbar from "./PhotoToolbar.svelte";

  const DAY_HEADING_HEIGHT = 31;
  const MONTH_HEADING_HEIGHT = 56;
  const MONTH_GAP = 28;
  const MONTH_CELL_GAP = 4;
  /** Narrowest calendar at each density, from large photos to small ones. */
  const MONTH_WIDTHS = [900, 620, 420, 320, 240];
  /** Space kept between the bars at the top and the first visible photos. */
  const TOP_SPACING = 8;
  const SEARCH_DELAY_MS = 250;
  const LOAD_DELAY_MS = 80;
  /** Rendered range moves in steps, so that small scrolls do not rebuild the page. */
  const RANGE_STEP = 200;

  const nsfw = useNsfw();
  const snapshots = usePageSnapshots();
  const accent = entityAccentForKind(ENTITY_KIND.image);
  const weekStart = firstWeekday();
  // Matches the width at which the app's sidebar gives way to the bottom navigation.
  const compact = new MediaQuery("max-width: 767px", false);

  let prefs = $state(loadPhotoPrefs());
  let query = $state("");
  let appliedQuery = $state("");
  let libraries = $state.raw<{ id: string; label: string; isNsfw: boolean }[]>([]);
  let actionError = $state<string | null>(null);
  let deleteOpen = $state(false);
  let headerHeight = $state(0);
  let toolbarHeight = $state(0);
  let leadHeight = $state(0);
  let viewerIndex = $state<number | null>(null);
  const viewed = new Set<number>();

  const selection = new PhotoSelection();
  const toolbarSticky = $derived(!compact.current || selection.active || actionError !== null);
  const inset = $derived(headerHeight + (toolbarSticky ? toolbarHeight : 0) + TOP_SPACING);
  const scroll = new PhotoScroll(() => inset);
  const size = elementSize();

  const visibleLibraries = $derived(libraries.filter((library) => nsfw.mode !== "off" || !library.isNsfw));
  const filters = $derived.by((): PhotoFilters => {
    const { favorite, organized, nsfw: nsfwOnly, ratingMin, ratingMax, unrated } = buildServerQueryFromFilters(prefs.filterIds);
    return {
      query: appliedQuery || undefined,
      hideNsfw: nsfw.mode === "off" || undefined,
      libraryRootId: prefs.libraryRootId ?? undefined,
      favorite: favorite ?? undefined,
      organized: organized ?? undefined,
      nsfw: nsfwOnly ?? undefined,
      ratingMin: ratingMin ?? undefined,
      ratingMax: ratingMax ?? undefined,
      unrated: unrated ?? undefined,
    };
  });
  const filterKey = $derived(JSON.stringify(filters));
  const filtered = $derived(Boolean(appliedQuery || prefs.filterIds.length > 0 || prefs.libraryRootId));
  const store = new PhotoTimelineStore(() => filters);

  // ---- Layout ----

  const width = $derived(Math.floor(size.width));
  const gap = $derived(compact.current ? 2 : 4);
  const showsDays = $derived(prefs.view === PHOTO_VIEW.days);
  const days = $derived(showsDays && width > 0
    ? layoutPhotoDays(store.days, {
      width,
      gap,
      rowHeight: photoRowHeight(prefs.density, compact.current),
      headingHeight: DAY_HEADING_HEIGHT,
      sectionGap: compact.current ? 18 : 22,
    })
    : null);
  const months = $derived(!showsDays && width > 0
    ? layoutPhotoMonths(groupPhotoMonths(store.days), {
      width,
      columns: Math.max(1, Math.floor((width + MONTH_GAP) / (MONTH_WIDTHS[compact.current ? 2 : prefs.density - 1] + MONTH_GAP))),
      gap: MONTH_GAP,
      cellGap: MONTH_CELL_GAP,
      headingHeight: MONTH_HEADING_HEIGHT,
      firstWeekday: weekStart,
    })
    : null);
  const layoutHeight = $derived(days?.height ?? months?.height ?? 0);
  const marks = $derived(days ? marksForDays(days) : marksForMonths(months?.blocks ?? []));
  const anniversaries = $derived(photoAnniversaries(store.days.map((day) => day.date)));

  const rangeFrom = $derived(Math.floor((scroll.top - scroll.height) / RANGE_STEP) * RANGE_STEP);
  const rangeTo = $derived(Math.ceil((scroll.top + scroll.height * 2) / RANGE_STEP) * RANGE_STEP);
  const range = $derived({ from: rangeFrom, to: rangeTo });

  // ---- Loading ----

  onMount(() => {
    void fetchAccessibleLibraryRoots()
      .then((roots) => {
        libraries = roots.filter((root) => root.scanImages);
        if (!libraries.some((library) => library.id === prefs.libraryRootId)) prefs.libraryRootId = null;
      })
      .catch(() => {
        // Without the list the page still works; only the library choice is missing.
      });
    return () => store.dispose();
  });

  $effect(() => savePhotoPrefs($state.snapshot(prefs)));

  $effect(() => {
    const next = query.trim();
    const timer = window.setTimeout(() => (appliedQuery = next), SEARCH_DELAY_MS);
    return () => window.clearTimeout(timer);
  });

  $effect(() => {
    void filterKey;
    untrack(() => {
      selection.clear();
      void store.load();
    });
  });

  $effect(() => {
    if (!days) return;
    const { start, end } = photosInRange(days, range.from, range.to);
    const timer = window.setTimeout(() => void store.ensurePhotos(start, end), LOAD_DELAY_MS);
    return () => window.clearTimeout(timer);
  });

  $effect(() => {
    if (!months) return;
    const dates = itemsInRange(months.blocks, range.from, range.to)
      .flatMap(({ month }) => month.days.map((day) => day.date))
      .filter((date) => date !== null);
    const timer = window.setTimeout(() => void store.ensureCovers(dates), LOAD_DELAY_MS);
    return () => window.clearTimeout(timer);
  });

  function retry() {
    actionError = null;
    store.photoError = null;
    void store.load();
  }

  // ---- Position ----

  // The spot at the top of the page. It is found again whenever the page is laid out differently, so a
  // resize, a new photo size, the other view, or a reload keeps the same photos in view.
  let anchor: PhotoAnchor | null = null;
  let anchoredLayout: typeof days | typeof months = null;

  $effect(() => {
    const layout = days ?? months;
    const { top } = scroll;
    if (!layout || store.days.length === 0) return;
    if (layout !== anchoredLayout) {
      anchoredLayout = layout;
      if (anchor) scroll.scrollTo(days ? offsetInDays(days, anchor) : offsetInMonths(months?.blocks ?? [], anchor));
      return;
    }
    if (top <= 0) anchor = null;
    else anchor = days ? anchorInDays(days, top) : anchorInMonths(months?.blocks ?? [], top);
  });

  onMount(() => snapshots.registerSurface<{ anchor: PhotoAnchor | null; query: string }>("photos", {
    capture: () => ({ anchor, query }),
    restore: (saved) => {
      anchor = saved.anchor;
      query = saved.query;
      appliedQuery = saved.query.trim();
    },
  }));

  function changeView(view: PhotoView) {
    selection.close();
    prefs.view = view;
  }

  function openDay(date: string) {
    const target: PhotoAnchor = { date, index: 0, delta: 0 };
    if (days) {
      scroll.scrollTo(offsetInDays(days, target));
      return;
    }
    anchor = target;
    prefs.view = PHOTO_VIEW.days;
  }

  // ---- Viewer ----

  const viewer = $derived(viewerIndex === null ? null : store.loadedAround(viewerIndex));
  const viewerCards = $derived(viewer?.photos.map((photo) => entityCardToThumbnailCard(photo)) ?? []);

  $effect(() => {
    if (viewerIndex === null) return;
    const index = viewerIndex;
    untrack(() => void store.ensurePhotos(index - PHOTO_PAGE_SIZE, index + PHOTO_PAGE_SIZE + 1));
  });

  function openPhoto(index: number) {
    viewed.clear();
    store.hold();
    viewerIndex = index;
  }

  function trackViewer(offset: number) {
    if (!viewer) return;
    viewerIndex = viewer.start + offset;
    viewed.add(viewerIndex);
  }

  function closeViewer() {
    const index = viewerIndex;
    viewerIndex = null;
    if (index !== null) revealPhoto(index);
    if (store.release()) void store.load();
    else void store.refreshPhotos(viewed);
  }

  function revealPhoto(index: number) {
    const section = days?.sections.find(({ day }) => day.start + day.shapes.length > index);
    const row = section?.rows.find((candidate) => candidate.end > index);
    if (!section || !row) return;
    const top = section.top + row.top;
    if (top >= scroll.top && top + row.height <= scroll.top + scroll.height) return;
    scroll.scrollTo(top - Math.max(0, (scroll.height - row.height) / 2));
  }

  // ---- Selection ----

  const allFavorite = $derived(selection.photos.length > 0 && selection.photos.every((photo) => photo.isFavorite));
  const bulkActions = $derived<EntityGridBulkAction[]>([
    {
      id: "favorite",
      label: allFavorite ? "Remove favorite" : "Favorite",
      onRun: () => void changeFlags({ isFavorite: !allFavorite }),
    },
    {
      id: "delete",
      label: "Delete files",
      tone: "danger",
      isAvailable: () => selection.photos.length > 0 && selection.photos.every((photo) => photo.hasSourceMedia),
      onRun: () => (deleteOpen = true),
    },
  ]);

  async function selectDay(day: PhotoDay, selected: boolean) {
    try {
      selection.set(await store.readDay(day), day.date, selected);
    } catch (error) {
      actionError = messageOf(error);
    }
  }

  async function changeFlags(change: Partial<Pick<EntityCard, "isFavorite" | "isNsfw">>) {
    const ids = selection.ids;
    const results = await Promise.allSettled(ids.map((id) => updateEntityFlags(id, change)));
    const failed = results.find((result) => result.status === "rejected");
    actionError = failed ? messageOf(failed.reason) : null;
    clearEntityIndexPageCache();

    const changesMatches = "isNsfw" in change
      ? filters.hideNsfw || filters.nsfw !== undefined
      : filters.favorite !== undefined;
    if (failed || changesMatches) {
      selection.clear();
      await store.load();
      return;
    }
    for (const id of ids) store.updatePhoto(id, change);
    selection.update(change);
  }

  async function reloadAfterDelete() {
    selection.clear();
    clearEntityIndexPageCache();
    await store.load();
  }

  function clearFilters() {
    query = "";
    appliedQuery = "";
    prefs.filterIds = [];
    prefs.libraryRootId = null;
  }

  function messageOf(error: unknown): string {
    return error instanceof Error ? error.message : String(error);
  }
</script>

<svelte:head>
  <title>Photos · Prismedia</title>
</svelte:head>

<div class="header-probe" bind:offsetHeight={headerHeight} aria-hidden="true"></div>

<section
  class="space-y-5"
  style:--entity-accent={accent.primary}
  style:--entity-accent-secondary={accent.secondary}
>
  <PageHeader icon={Camera} title="Photos" />

  <PhotoToolbar
    {bulkActions}
    compact={compact.current}
    errorMessage={actionError ?? store.photoError}
    bind:height={toolbarHeight}
    libraries={visibleLibraries}
    onClearFilters={clearFilters}
    onRetry={retry}
    onToggleNsfw={(isNsfw) => void changeFlags({ isNsfw })}
    onViewChange={changeView}
    bind:prefs
    bind:query
    {selection}
    showSize={showsDays || !compact.current}
    sticky={toolbarSticky}
  />

  {#if store.loadState === "error"}
    <Alert.Root variant="destructive" class="flex flex-wrap items-center justify-between gap-4 p-4">
      <Alert.Description>{store.errorMessage}</Alert.Description>
      <Button variant="outline" size="sm" onclick={retry}>Retry</Button>
    </Alert.Root>
  {:else if store.loadState === "loading"}
    <StatePlaceholder icon={Camera} title="Loading photos" busy />
  {:else if store.total === 0 && filtered}
    <StatePlaceholder icon={SearchX} title="No matching photos">
      <Button variant="outline" size="sm" onclick={clearFilters}>Clear filters</Button>
    </StatePlaceholder>
  {:else if store.total === 0}
    <StatePlaceholder icon={Camera} title="No photos" description="Add a library with images and scan it to get started." />
  {:else}
    <div class="timeline" class:is-compact={compact.current} class:shows-months={!showsDays}>
      <div class="timeline-main">
        {#if showsDays && anniversaries.length > 0}
          <div class="timeline-lead" bind:offsetHeight={leadHeight}>
            <PhotoAnniversaries compact={compact.current} dates={anniversaries} onOpenDay={openDay} {store} />
          </div>
        {/if}
        <div class="timeline-content" style:height={`${layoutHeight}px`} use:size.attach {@attach scroll.attach}>
          {#if days}
            <PhotoDays
              compact={compact.current}
              {gap}
              layout={days}
              onOpen={openPhoto}
              onSelectDay={selectDay}
              {range}
              {selection}
              {store}
              {width}
            />
          {:else if months}
            <PhotoMonths
              blocks={months.blocks}
              cellGap={MONTH_CELL_GAP}
              firstWeekday={weekStart}
              headingHeight={MONTH_HEADING_HEIGHT}
              onOpenDay={openDay}
              {range}
              {store}
            />
          {/if}
        </div>
      </div>
      <PhotoScrubber
        compact={compact.current}
        contentHeight={layoutHeight}
        leadHeight={showsDays && anniversaries.length > 0 ? leadHeight : 0}
        {marks}
        {scroll}
        top={inset}
      />
    </div>
  {/if}
</section>

{#if viewer && viewerIndex !== null}
  <EntityLightbox
    cards={viewerCards}
    initialIndex={viewerIndex - viewer.start}
    counterStart={viewer.start}
    counterTotal={store.total}
    loop={false}
    onClose={closeViewer}
    onIndexChange={trackViewer}
    onRatingChange={(id, rating) => {
      store.updatePhoto(id, { rating });
      clearEntityIndexPageCache();
    }}
    sharedKey="photos"
  />
{/if}

<DeleteMediaDialog
  open={deleteOpen}
  ids={selection.ids}
  onDeleted={reloadAfterDelete}
  onClose={() => (deleteOpen = false)}
/>

<style>
  /* Measures the app header, whose height is only known to CSS. */
  .header-probe {
    position: absolute;
    visibility: hidden;
    width: 0;
    height: var(--prismedia-canvas-header-height, 3.5rem);
  }

  .timeline {
    display: flex;
    gap: 1.1rem;
  }

  /* Keeps labels on photos below the toolbar they scroll behind. */
  .timeline-main {
    isolation: isolate;
    flex: 1 1 0;
    min-width: 0;
  }

  .timeline-lead {
    padding-bottom: 1.4rem;
  }

  /* Positions are kept by the page itself; the browser's own adjustment would fight it. */
  .timeline-content {
    position: relative;
    overflow-anchor: none;
  }

  /* Phones run photos and the date handle to the edges of the page. */
  .timeline.is-compact {
    gap: 0;
    margin-inline: -1.25rem;
  }

  .is-compact.shows-months .timeline-main {
    padding-inline: 1.25rem;
  }
</style>
