<script lang="ts">
  import { onMount, tick, untrack, type Snippet } from "svelte";
  import { MediaQuery } from "svelte/reactivity";
  import { Alert, Button, Dialog } from "@prismedia/ui-svelte";
  import { Camera, SearchX } from "@lucide/svelte";
  import type { EntityCard } from "$lib/api/entities";
  import { updateEntityFlags } from "$lib/api/entity-mutations";
  import type { PhotoDay, PhotoFilters } from "$lib/api/photos";
  import StatePlaceholder from "$lib/components/StatePlaceholder.svelte";
  import DeleteMediaDialog from "$lib/components/entities/DeleteMediaDialog.svelte";
  import { clearEntityIndexPageCache } from "$lib/components/entities/entity-index-page.svelte";
  import { entityAccentForKind } from "$lib/entities/entity-accent";
  import { ENTITY_KIND } from "$lib/entities/entity-codes";
  import type { EntityGridBulkAction } from "$lib/entities/entity-grid";
  import { elementSize } from "$lib/hooks/element-size.svelte";
  import type { PhotoControls } from "$lib/photos/photo-controls.svelte";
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
  import { PhotoEdit } from "$lib/photos/photo-edit.svelte";
  import { PHOTO_VIEW, photoRowHeight, type PhotoView } from "$lib/photos/photo-prefs";
  import { PhotoScroll } from "$lib/photos/photo-scroll.svelte";
  import { PhotoSelection } from "$lib/photos/photo-selection.svelte";
  import { PhotoTimelineStore } from "$lib/photos/photo-timeline.svelte";
  import { usePageSnapshots } from "$lib/stores/page-snapshots.svelte";
  import { useSession } from "$lib/stores/session.svelte";
  import PhotoAnniversaries from "./PhotoAnniversaries.svelte";
  import PhotoDays from "./PhotoDays.svelte";
  import PhotoEditForm from "./PhotoEditForm.svelte";
  import PhotoMonths from "./PhotoMonths.svelte";
  import PhotoPageHeader from "./PhotoPageHeader.svelte";
  import PhotoScrubber from "./PhotoScrubber.svelte";
  import PhotoToolbar from "./PhotoToolbar.svelte";
  import PhotoViewer from "./PhotoViewer.svelte";

  /**
   * Photos by day or month, with search, filters, selection, and the full-screen viewer. Pages add what is
   * theirs around it and can narrow which photos it shows.
   */
  interface Props {
    controls: PhotoControls;
    /** Name the position on this page is remembered under. */
    surfaceId: string;
    /** Leaves out photos beyond what the toolbar filters. */
    scope?: PhotoFilters;
    showAnniversaries?: boolean;
    /** Name of the page, when it shows something more specific than all photos. */
    title?: string;
    /** A change loads the photos again. */
    revision?: number;
    /** Extra actions for the selected photos. The photos are loaded again after one ran. */
    selectionActions?: { id: string; label: string; run: (photoIds: string[]) => Promise<void> }[];
    /** Controls beside the photos, or above them where there is no room. */
    aside?: Snippet;
    /** An album header above the sticky controls. */
    heading?: Snippet;
    /** Content between the toolbar and the photos. */
    lead?: Snippet;
    /** Shown in place of the photos. */
    overview?: Snippet;
    /** Shown when there are no photos and no filter hides any. */
    empty?: Snippet;
    /** Starts with every photo selected. */
    startSelected?: boolean;
    /** Called after an action that can change which photos belong here, such as editing tags or deleting. */
    onPhotosChanged?: () => void;
  }

  let {
    controls,
    surfaceId,
    scope = {},
    showAnniversaries = false,
    title,
    revision = 0,
    selectionActions = [],
    aside,
    heading,
    lead,
    overview,
    empty,
    startSelected = false,
    onPhotosChanged,
  }: Props = $props();

  const DAY_HEADING_HEIGHT = 42;
  const MONTH_HEADING_HEIGHT = 56;
  const MONTH_GAP = 28;
  const MONTH_CELL_GAP = 4;
  /** Narrowest calendar at each density, from large photos to small ones. */
  const MONTH_WIDTHS = [900, 620, 420, 320, 240];
  /** Space kept between the bars at the top and the first visible photos. */
  const TOP_SPACING = 8;
  const LOAD_DELAY_MS = 80;
  /** Width, in pixels, from which photos can be edited beside the others, without and with other controls there. */
  const EDIT_WIDTH = { alone: 725, withAside: 975 };
  /** Rendered range moves in steps, so that small scrolls do not rebuild the page. */
  const RANGE_STEP = 200;

  const snapshots = usePageSnapshots();
  const session = useSession();
  const accent = entityAccentForKind(ENTITY_KIND.image);
  const weekStart = firstWeekday();
  // Matches the width at which the app's sidebar gives way to the bottom navigation.
  const compact = new MediaQuery("max-width: 767px", false);

  const prefs = $derived(controls.prefs);
  let actionError = $state<string | null>(null);
  let deleteOpen = $state(false);
  let headerHeight = $state(0);
  let toolbarHeight = $state(0);
  let viewer: PhotoViewer;
  let scrubber: PhotoScrubber | undefined = $state();

  const selection = new PhotoSelection();
  const toolbarSticky = $derived(!compact.current || selection.active || actionError !== null);
  const inset = $derived(headerHeight + (toolbarSticky ? toolbarHeight : 0) + TOP_SPACING);
  const scroll = new PhotoScroll(() => inset);
  const size = elementSize();
  const body = elementSize();

  const showsPhotos = $derived(!overview);
  const filters = $derived<PhotoFilters>({ ...controls.filters, ...scope });
  const filterKey = $derived(JSON.stringify(filters));
  const store = new PhotoTimelineStore(() => filters);

  // ---- Layout ----

  const width = $derived(Math.floor(size.width));
  const gap = $derived(compact.current ? 2 : 4);
  const showsDays = $derived(prefs.view === PHOTO_VIEW.days);
  const days = $derived(showsPhotos && showsDays && width > 0
    ? layoutPhotoDays(store.days, {
      width,
      gap,
      rowHeight: photoRowHeight(prefs.density, compact.current),
      headingHeight: DAY_HEADING_HEIGHT,
      sectionGap: compact.current ? 18 : 22,
    })
    : null);
  const months = $derived(showsPhotos && !showsDays && width > 0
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
  // Room for the track is kept while photos load, so the page is laid out once. One month needs no track.
  const hasTrack = $derived(
    showsPhotos && (store.loadState === "loading" || monthOf(store.days[0]) !== monthOf(store.days[store.days.length - 1])),
  );
  const anniversaries = $derived(showAnniversaries && showsDays ? photoAnniversaries(store.days.map((day) => day.date)) : []);

  const rangeFrom = $derived(Math.floor((scroll.top - scroll.height) / RANGE_STEP) * RANGE_STEP);
  const rangeTo = $derived(Math.ceil((scroll.top + scroll.height * 2) / RANGE_STEP) * RANGE_STEP);
  const range = $derived({ from: rangeFrom, to: rangeTo });

  // ---- Loading ----

  onMount(() => () => store.dispose());

  $effect(() => {
    void filterKey;
    void revision;
    const load = showsPhotos;
    untrack(() => {
      if (load) {
        selection.clear();
        void store.load();
      } else {
        selection.close();
        anchor = null;
      }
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

  onMount(() => snapshots.registerSurface<{ anchor: PhotoAnchor | null; query: string }>(surfaceId, {
    capture: () => ({ anchor, query: controls.query }),
    restore: (saved) => {
      anchor = saved.anchor;
      controls.search(saved.query);
    },
  }));

  function changeView(view: PhotoView) {
    selection.close();
    controls.prefs.view = view;
  }

  function openDay(date: string) {
    const target: PhotoAnchor = { date, index: 0, delta: 0 };
    if (days) {
      scroll.scrollTo(offsetInDays(days, target));
      return;
    }
    anchor = target;
    controls.prefs.view = PHOTO_VIEW.days;
  }

  // ---- Viewer ----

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
    ...selectionActions.map(({ id, label, run }) => ({ id, label, onRun: (ids: string[]) => void runAction(run, ids) })),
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
      await selection.setDay(day.date, selected, () => store.readDay(day));
    } catch (error) {
      actionError = messageOf(error);
    }
  }

  let selectsAll = untrack(() => startSelected);
  $effect(() => {
    if (!selectsAll || store.loadState !== "ready") return;
    selectsAll = false;
    untrack(() => void selectAll());
  });

  async function selectAll() {
    try {
      for (const { date, photos } of await store.readDays()) selection.set(photos, date, true);
    } catch (error) {
      actionError = messageOf(error);
    }
  }

  async function runAction(run: (photoIds: string[]) => Promise<void>, photoIds: string[]) {
    try {
      await run(photoIds);
      actionError = null;
    } catch (error) {
      actionError = messageOf(error);
    }
    await reloadChanged();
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

  async function reloadChanged() {
    selection.clear();
    clearEntityIndexPageCache();
    onPhotosChanged?.();
    await store.load();
  }

  // ---- Editing ----

  /** Changes to the selected photos that are being put together. */
  let edit = $state.raw<PhotoEdit | null>(null);
  const editsBeside = $derived(body.width >= (aside ? EDIT_WIDTH.withAside : EDIT_WIDTH.alone));

  $effect(() => {
    if (!selection.active) edit = null;
  });

  /** Keeps the whole panel in view, also while it has not reached the top of the page yet. */
  function fitToView(panel: HTMLElement) {
    void inset;
    const fit = () => panel.style.setProperty("--edit-top", `${Math.round(panel.getBoundingClientRect().top)}px`);
    fit();
    window.addEventListener("scroll", fit, { capture: true, passive: true });
    window.addEventListener("resize", fit);
    return () => {
      window.removeEventListener("scroll", fit, { capture: true });
      window.removeEventListener("resize", fit);
    };
  }

  async function closeEdit() {
    const saved = edit?.saved;
    edit = null;
    // Some of the changes were saved before one failed.
    if (saved) await reloadChanged();
  }

  async function finishEdit(day: string | null) {
    edit = null;
    await reloadChanged();
    if (!day) return;
    await tick();
    // Photos that left the chosen days or tags have nowhere to go here.
    if (days) openDay(day);
  }

  function monthOf(day: PhotoDay | undefined): string | undefined {
    return day?.date?.slice(0, 7);
  }

  function messageOf(error: unknown): string {
    return error instanceof Error ? error.message : String(error);
  }
</script>

<svelte:head>
  <title>{title ?? "Photos"} · Prismedia</title>
</svelte:head>

<div class="header-probe" bind:offsetHeight={headerHeight} aria-hidden="true"></div>

<section
  class="photo-page"
  class:is-compact={compact.current}
  style:--entity-accent={accent.primary}
  style:--entity-accent-secondary={accent.secondary}
>
  <div class="photo-page-main space-y-3">
    <PhotoPageHeader count={showsPhotos && !heading && store.loadState === "ready" ? store.total : undefined} />
    {@render heading?.()}

    <PhotoToolbar
      {bulkActions}
      compact={compact.current}
      editing={edit !== null}
      errorMessage={actionError ?? store.photoError}
      bind:height={toolbarHeight}
      {marks}
      onJump={(month) => scrubber?.jumpToMonth(month)}
      onRetry={retry}
      onToggleEditing={() => (edit ? void closeEdit() : (edit = new PhotoEdit(() => selection.ids.length)))}
      onToggleNsfw={(isNsfw) => void changeFlags({ isNsfw })}
      onViewChange={changeView}
      {controls}
      {selection}
      {showsPhotos}
      showSize={showsDays || !compact.current}
      sticky={toolbarSticky}
    />

    <div class="browser" style:--photo-page-top={`${inset}px`}>
      <div class="browser-body" use:body.attach>
        {#if aside}
          <div class="browser-aside">{@render aside()}</div>
        {/if}
        <div class="browser-main">
          {@render lead?.()}
          {#if overview}
            {@render overview()}
          {:else if store.loadState === "error"}
            <Alert.Root variant="destructive" class="flex flex-wrap items-center justify-between gap-4 p-4">
              <Alert.Description>{store.errorMessage}</Alert.Description>
              <Button variant="outline" size="sm" onclick={retry}>Retry</Button>
            </Alert.Root>
          {:else if store.loadState === "loading"}
            <StatePlaceholder icon={Camera} title="Loading photos" busy />
          {:else if store.total === 0 && controls.filtered}
            <StatePlaceholder icon={SearchX} title="No matching photos">
              <Button variant="outline" size="sm" onclick={() => controls.clear()}>Clear filters</Button>
            </StatePlaceholder>
          {:else if store.total === 0 && empty}
            {@render empty()}
          {:else if store.total === 0}
            <StatePlaceholder icon={Camera} title="No photos" description={Object.keys(scope).length > 0 ? undefined : "Add a library with images and scan it to get started."} />
          {:else}
            <div class="timeline" class:is-compact={compact.current} class:shows-months={!showsDays}>
              <div class="timeline-main">
                {#if anniversaries.length > 0}
                  <div class="timeline-lead">
                    <PhotoAnniversaries compact={compact.current} dates={anniversaries} onOpenDay={openDay} {store} />
                  </div>
                {/if}
                <div class="timeline-content" style:height={`${layoutHeight}px`} use:size.attach {@attach scroll.attach}>
                  {#if days}
                    <PhotoDays
                      compact={compact.current}
                      {gap}
                      layout={days}
                      onOpen={(index) => viewer.open(index)}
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
            </div>
          {/if}
        </div>
        {#if edit && editsBeside}
          <aside class="browser-edit" aria-label="Edit photos" {@attach fitToView}>{@render editForm(edit)}</aside>
        {/if}
      </div>
    </div>
  </div>
  {#if hasTrack}
    <PhotoScrubber bind:this={scrubber} compact={compact.current} contentHeight={layoutHeight} {marks} {scroll} top={inset} />
  {/if}
</section>

<PhotoViewer {store} onClosed={revealPhoto} bind:this={viewer} />

<DeleteMediaDialog
  open={deleteOpen}
  ids={selection.ids}
  onDeleted={reloadChanged}
  onClose={() => (deleteOpen = false)}
/>

<Dialog open={edit !== null && !editsBeside} ariaLabel="Edit photos" onClose={() => void closeEdit()} dismissible={!edit?.saving} class="w-[28rem]">
  {#if edit}<div class="edit-dialog">{@render editForm(edit)}</div>{/if}
</Dialog>

{#snippet editForm(changes: PhotoEdit)}
  <PhotoEditForm
    edit={changes}
    hideNsfw={filters.hideNsfw}
    onClose={() => void closeEdit()}
    onSaved={finishEdit}
    photos={selection.photos}
    ratingOnly={!session.isAdmin}
  />
{/snippet}

<style>
  /* Measures the app header, whose height is only known to CSS. */
  .header-probe {
    position: absolute;
    visibility: hidden;
    width: 0;
    height: var(--prismedia-canvas-header-height, 3.5rem);
  }

  /* The month track runs beside the whole page, so that it stays where it is while the page scrolls. */
  .photo-page {
    display: flex;
    gap: 1.1rem;
  }

  .photo-page-main {
    flex: 1 1 0;
    min-width: 0;
  }

  .browser {
    container-type: inline-size;
  }

  .browser-body {
    display: flex;
    align-items: flex-start;
    gap: 1.1rem;
  }

  .browser-aside {
    position: sticky;
    top: var(--photo-page-top);
    flex: 0 0 15rem;
    min-width: 0;
  }

  .browser-edit {
    position: sticky;
    top: var(--photo-page-top);
    flex: 0 0 20rem;
    box-sizing: border-box;
    display: flex;
    flex-direction: column;
    min-height: 18rem;
    max-height: calc(100dvh - var(--edit-top) - 1rem);
    min-width: 0;
    padding: var(--edit-padding);
    --edit-padding: 1rem;
    border: 1px solid var(--color-border-subtle);
    border-radius: var(--radius-md, 10px);
    background: var(--color-surface-1);
  }

  .edit-dialog {
    display: flex;
    flex-direction: column;
    min-height: 0;
    padding: var(--edit-padding);
    --edit-padding: 1.25rem;
  }

  .browser-main {
    display: grid;
    flex: 1 1 0;
    grid-template-columns: minmax(0, 1fr);
    gap: 1.1rem;
    min-width: 0;
  }

  @container (max-width: 650px) {
    .browser-body {
      flex-direction: column;
      align-items: stretch;
    }

    .browser-aside {
      position: static;
      flex: none;
    }
  }

  /* Keeps labels on photos below the toolbar they scroll behind. */
  .timeline-main {
    isolation: isolate;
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
  .photo-page.is-compact {
    gap: 0;
  }

  .timeline.is-compact {
    margin-inline: -1.25rem;
  }

  .is-compact.shows-months .timeline-main {
    padding-inline: 1.25rem;
  }
</style>
