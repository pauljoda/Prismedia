<script lang="ts">
  import { onMount, tick, untrack } from "svelte";
  import { goto } from "$app/navigation";
  import { page } from "$app/state";
  import { Images, MapPinOff, Maximize, Minus, Plus, Route } from "@lucide/svelte";
  import { Alert, Button, buttonVariants, cn, ToggleButton } from "@prismedia/ui-svelte";
  import { PHOTO_REVIEW_LIST } from "$lib/api/generated/codes";
  import {
    areaParam,
    fetchPhotoMap,
    fetchPhotoMapPlaces,
    fetchPhotoTrips,
    makeTripAlbum,
    renameTown,
    renameTrip,
    type DayRange,
    type MapArea,
    type PhotoMapOverview,
    type PhotoMapPlace,
    type PhotoTrip,
  } from "$lib/api/photo-map";
  import type { PhotoFilters } from "$lib/api/photos";
  import NameInputDialog from "$lib/components/entities/NameInputDialog.svelte";
  import { computeContainedScrollHeight, entityGridScrollContainerBottom } from "$lib/components/entities/entity-grid-viewport.svelte";
  import { elementSize } from "$lib/hooks/element-size.svelte";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import { PhotoControls } from "$lib/photos/photo-controls.svelte";
  import { daysFrom, timelineHref, withDays } from "$lib/photos/photo-places";
  import { PhotoTimelineStore } from "$lib/photos/photo-timeline.svelte";
  import { usePageSnapshots } from "$lib/stores/page-snapshots.svelte";
  import { useSession } from "$lib/stores/session.svelte";
  import NewAlbumDialog from "../NewAlbumDialog.svelte";
  import PhotoBrowser from "../PhotoBrowser.svelte";
  import PhotoViewer from "../PhotoViewer.svelte";
  import PhotoDateBar from "./PhotoDateBar.svelte";
  import PhotoMap, { type MapCamera } from "./PhotoMap.svelte";
  import PhotoMapPanel from "./PhotoMapPanel.svelte";
  import PhotoTripList from "./PhotoTripList.svelte";

  /** Width below which the panel goes under the map instead of beside it. */
  const COMPACT_WIDTH = 700;
  const PANEL_WIDTH = 342;
  const EDGE = 14;
  const CONTROL_SIZE = 34;
  const DATE_BAR_HEIGHT = 108;

  interface Snapshot {
    camera: MapCamera | null;
    selected: PhotoMapPlace | null;
    showsTrips: boolean | null;
  }

  const controls = new PhotoControls();
  const nsfw = useNsfw();
  const session = useSession();
  const snapshots = usePageSnapshots();
  const size = elementSize();

  let map = $state<PhotoMap>();
  let viewer = $state<PhotoViewer>();
  let stageHeight = $state("");
  let sheetHeight = $state(0);
  let failed = $state(false);

  let camera = $state.raw<MapCamera | null>(null);
  let view = $state.raw<{ zoom: number; area: MapArea } | null>(null);
  let overview = $state.raw<PhotoMapOverview | null>(null);
  /** The filters the overview was loaded for. */
  let overviewKey = $state<string | null>(null);
  let places = $state.raw<PhotoMapPlace[]>([]);
  let trips = $state.raw<PhotoTrip[]>([]);
  let tripsRead = $state(false);
  let selected = $state.raw<PhotoMapPlace | null>(null);
  /** What the viewer chose; until then it follows from the room there is. */
  let showsTripsChoice = $state<boolean | null>(null);
  let error = $state<string | null>(null);
  /** Raised to load everything again. */
  let version = $state(0);
  let namingAlbum = $state(false);
  let renaming = $state(false);

  const compact = $derived(size.width < COMPACT_WIDTH);
  const showsTrips = $derived(showsTripsChoice ?? !compact);
  // The days live in the address, so that Back, a reload, and links keep them.
  const days = $derived(daysFrom(new URLSearchParams(page.url.search)));
  const filterKey = $derived(JSON.stringify({
    ...controls.filters,
    takenFrom: days?.from,
    takenTo: days?.to,
  } satisfies PhotoFilters));
  const filters = $derived<PhotoFilters>(JSON.parse(filterKey));
  const trip = $derived(trips.find((candidate) => candidate.days.from === days?.from && candidate.days.to === days.to) ?? null);
  const tripsThen = $derived(days ? trips.filter((one) => one.days.from <= days.to && one.days.to >= days.from) : trips);
  const routes = $derived(showsTrips || trip ? tripsThen : []);
  const listsTrips = $derived(!selected && !trip && showsTrips && tripsThen.length > 0);
  const panel = $derived(selected
    ? {
      name: selected.name ?? "Unknown place",
      days: selected.days,
      link: { area: selected.area, days, name: selected.name },
      filters: { ...filters, area: areaParam(selected.area) },
    }
    : trip && { name: trip.name, days: trip.days, link: { days: trip.days, name: trip.name }, filters });
  const panelKey = $derived(panel && JSON.stringify(panel.filters));
  const store = $derived.by(() => {
    if (!panelKey) return null;
    const scope = JSON.parse(panelKey) as PhotoFilters;
    return new PhotoTimelineStore(() => scope);
  });
  /** What the name in the panel belongs to, when the viewer may change it. */
  const renamable = $derived(selected
    ? selected.town && session.isAdmin && { title: "Rename place", name: selected.town.name, isRenamed: selected.town.isRenamed }
    : trip && { title: "Rename trip", name: trip.name, isRenamed: trip.isRenamed });
  const hasPanel = $derived(panel !== null || listsTrips);
  const covered = $derived(compact
    ? { top: EDGE + CONTROL_SIZE, bottom: hasPanel ? sheetHeight : 0, left: 0, right: 0 }
    : {
      top: 0,
      bottom: DATE_BAR_HEIGHT + EDGE,
      left: EDGE + CONTROL_SIZE,
      right: hasPanel ? PANEL_WIDTH + EDGE : 0,
    });

  // ---- Loading ----

  $effect(() => {
    void version;
    const key = filterKey;
    return read((signal) => fetchPhotoMap(filters, { signal }), (loaded) => {
      overview = loaded;
      overviewKey = key;
    });
  });

  $effect(() => {
    void version;
    if (!view) return;
    const { zoom, area } = view;
    return read((signal) => fetchPhotoMapPlaces(filters, zoom, area, { signal }), (loaded) => {
      places = loaded;
      if (selected) selected = loaded.find((place) => isSame(place, selected)) ?? selected;
    });
  });

  $effect(() => {
    void version;
    return read((signal) => fetchPhotoTrips(nsfw.mode === "off", { signal }), (loaded) => {
      trips = loaded;
      tripsRead = true;
    });
  });

  $effect(() => {
    const current = store;
    if (!current) return;
    void current.load();
    return () => current.dispose();
  });

  function read<T>(request: (signal: AbortSignal) => Promise<T>, onLoaded: (result: T) => void): () => void {
    const abort = new AbortController();
    request(abort.signal)
      .then((result) => {
        if (abort.signal.aborted) return;
        error = null;
        onLoaded(result);
      })
      .catch((cause: unknown) => {
        if (!abort.signal.aborted) error = cause instanceof Error ? cause.message : String(cause);
      });
    return () => abort.abort();
  }

  // ---- Position ----

  const unregister = snapshots.registerSurface<Snapshot>("photo-map-view", {
    capture: () => ({ camera, selected, showsTrips: showsTripsChoice }),
    restore: (saved) => {
      ({ camera, selected } = saved);
      showsTripsChoice = saved.showsTrips;
      if (!saved.camera) return;
      restored = true;
      map?.show(saved.camera);
    },
  });
  onMount(() => unregister);

  /** Gives the map the rest of the window, so that the page does not scroll under it. */
  function fill(element: HTMLElement) {
    const measure = () => {
      const scrolled = element.closest("main")?.scrollTop ?? 0;
      stageHeight = computeContainedScrollHeight({
        top: element.getBoundingClientRect().top + scrolled,
        viewportHeight: entityGridScrollContainerBottom(element),
        bottomPadding: parseFloat(getComputedStyle(element).getPropertyValue("--stage-gap")) || 0,
      });
    };
    const observer = new ResizeObserver(measure);
    for (let parent = element.parentElement; parent; parent = parent.parentElement) observer.observe(parent);
    window.addEventListener("resize", measure);
    measure();
    return () => {
      observer.disconnect();
      window.removeEventListener("resize", measure);
    };
  }

  /** The photos the map last moved to, so that it only moves by itself when the viewer asked for others. */
  let shownKey: string | null = null;
  /** Going back returns to the same spot instead of to all photos. */
  let restored = false;

  // Trips decide whether there is a panel, and with it how much room the map has.
  $effect(() => {
    const key = overviewKey;
    if (!key || !tripsRead || !map || key === shownKey) return;
    const first = shownKey === null;
    shownKey = key;
    untrack(() => {
      if (!(first && restored)) void showAll(!first);
    });
  });

  async function showAll(animate = true) {
    const area = trip?.area ?? overview?.area;
    // The panel of a trip that was just chosen has to be there to know how much room it leaves.
    await tick();
    if (area) map?.fit(area, animate);
  }

  function isSame(place: PhotoMapPlace, other: PhotoMapPlace | null): boolean {
    return other !== null && areaParam(place.area) === areaParam(other.area);
  }

  async function rename(name: string | null) {
    if (selected?.town) {
      await renameTown(selected.town, name);
      // The marker may be out of sight, and then it is not loaded again.
      if (name) selected = { ...selected, name, town: { ...selected.town, name, isRenamed: true } };
    } else if (trip) {
      await renameTrip(trip.days, name);
    }
    version += 1;
  }

  function choose(place: PhotoMapPlace) {
    if (isSame(place, selected)) {
      map?.fit(place.area);
      return;
    }
    selected = place;
    void tick().then(() => map?.reveal(place));
  }

  function chooseDays(next: DayRange | null) {
    selected = null;
    void goto(withDays(new URL(page.url.href), next), { reset: false, replaceState: days !== null && next !== null });
  }

  function toggleTrips(shown: boolean) {
    showsTripsChoice = shown;
    if (shown) selected = null;
    if (!shown && trip) chooseDays(null);
  }
</script>

<PhotoBrowser {controls} surfaceId="photo-map" title="Map" overview={stage} />

{#if store}<PhotoViewer {store} bind:this={viewer} />{/if}

<NewAlbumDialog
  open={namingAlbum}
  create={async (title) => {
    if (!trip) throw new Error("Choose a trip first.");
    return makeTripAlbum(trip.days, title, nsfw.mode === "off");
  }}
  onClose={() => (namingAlbum = false)}
  suggestedTitle={trip?.name}
/>

{#if renamable}
  <NameInputDialog
    confirmLabel="Rename"
    initialValue={renamable.name}
    onClose={() => (renaming = false)}
    onConfirm={rename}
    onReset={renamable.isRenamed ? () => rename(null) : undefined}
    open={renaming}
    title={renamable.title}
  />
{/if}

{#snippet stage()}
  {#if error}
    <Alert.Root variant="destructive" class="flex flex-wrap items-center justify-between gap-4 p-4">
      <Alert.Description>{error}</Alert.Description>
      <Button variant="outline" size="sm" onclick={() => (version += 1)}>Retry</Button>
    </Alert.Root>
  {/if}
  <div class="stage" class:is-compact={compact} style:height={stageHeight} use:size.attach {@attach fill}>
    {#if failed}
      <p class="no-map">This browser cannot draw the map</p>
    {:else if size.width > 0}
      <PhotoMap
        bind:this={map}
        bind:camera
        {compact}
        {covered}
        onFailed={() => (failed = true)}
        onSelect={choose}
        onSettle={(zoom, area) => (view = { zoom, area })}
        {places}
        {selected}
        trips={routes}
      />
    {/if}

    <div class="controls">
      {#if compact && overview}<PhotoDateBar chosen={days} compact days={overview.days} onChoose={chooseDays} />{/if}
      {#if trips.length > 0}
        <ToggleButton variant="outline" size="sm" class="map-control" bind:pressed={() => showsTrips, toggleTrips}>
          <Route class="size-3.5" />Trips
        </ToggleButton>
      {/if}
      {#if session.isAdmin && overview && overview.unplaced > 0 && !days && !controls.filtered}
        <a
          href={`/photos/review?list=${PHOTO_REVIEW_LIST.noPlace}`}
          class={cn(buttonVariants({ variant: "outline", size: "sm" }), "map-control")}
        >
          <MapPinOff class="size-3.5" />No place<span class="count">{overview.unplaced.toLocaleString()}</span>
        </a>
      {/if}
    </div>

    <div class="zoom">
      {#if !compact}
        <Button variant="ghost" size="icon-sm" aria-label="Zoom in" title="Zoom in" onclick={() => map?.zoomBy(1)}><Plus class="size-4" /></Button>
        <Button variant="ghost" size="icon-sm" aria-label="Zoom out" title="Zoom out" onclick={() => map?.zoomBy(-1)}><Minus class="size-4" /></Button>
      {/if}
      <Button variant="ghost" size="icon-sm" aria-label="Show all photos" title="Show all photos" onclick={() => void showAll()}><Maximize class="size-4" /></Button>
    </div>

    <div class="bottom" style:right={`${hasPanel && !compact ? PANEL_WIDTH + EDGE * 2 : EDGE}px`} style:bottom={`${compact && hasPanel ? sheetHeight + 6 : EDGE}px`}>
      <a class="credit" href="https://www.geonames.org" target="_blank" rel="noreferrer">Places: GeoNames</a>
      {#if !compact && overview && overview.days.length > 0}
        <PhotoDateBar chosen={days} compact={false} days={overview.days} onChoose={chooseDays} />
      {/if}
    </div>

    {#if hasPanel}
      <div class="panel" style:width={compact ? undefined : `${PANEL_WIDTH}px`} bind:offsetHeight={sheetHeight}>
        {#if panel && store}
          {#key panelKey}
            <PhotoMapPanel
              actions={selected || !trip ? undefined : albumAction}
              {compact}
              days={panel.days}
              name={panel.name}
              onClose={() => (selected ? (selected = null) : chooseDays(null))}
              onOpen={(index) => viewer?.open(index)}
              onRename={renamable ? () => (renaming = true) : undefined}
              selectHref={timelineHref({ ...panel.link, select: true })}
              {store}
              timelineHref={timelineHref(panel.link)}
            />
          {/key}
        {:else if listsTrips}
          <PhotoTripList {compact} onChoose={(chosen) => chooseDays(chosen.days)} onClose={() => toggleTrips(false)} trips={tripsThen} />
        {/if}
      </div>
    {/if}

    {#if overview && overview.placed === 0}
      <p class="no-photos">{overview.unplaced > 0 || days || controls.filtered ? "No photos with a place" : "No photos"}</p>
    {/if}
  </div>
{/snippet}

{#snippet albumAction()}
  {#if trip?.albumId}
    <a href={`/photos/albums/${trip.albumId}`} class={cn(buttonVariants({ variant: "outline", size: "sm" }))}><Images class="size-3.5" />Album</a>
  {:else}
    <Button variant="outline" size="sm" onclick={() => (namingAlbum = true)}><Images class="size-3.5" />Make album</Button>
  {/if}
{/snippet}

<style>
  .stage {
    --stage-gap: 20;
    position: relative;
    isolation: isolate;
    overflow: clip;
    border: 1px solid var(--color-border-subtle);
    border-radius: var(--radius-lg);
    background: var(--color-bg);
  }

  .controls,
  .zoom,
  .bottom,
  .panel {
    position: absolute;
    z-index: 2;
  }

  .controls {
    top: 14px;
    left: 14px;
    display: flex;
    flex-wrap: wrap;
    gap: 6px;
  }

  .stage :global(.map-control) {
    background: var(--color-surface-1);
  }

  .stage :global(.map-control[aria-pressed="true"]) {
    background: var(--color-surface-4);
  }

  .count {
    color: var(--color-text-muted);
    font-variant-numeric: tabular-nums;
    font-size: var(--text-caption);
  }

  .zoom {
    top: 58px;
    left: 14px;
    display: grid;
    border: 1px solid var(--color-border-default);
    border-radius: var(--radius-base);
    background: var(--color-surface-1);
  }

  .bottom {
    left: 14px;
    display: grid;
    grid-template-columns: minmax(0, 1fr);
    gap: 6px;
    pointer-events: none;
  }

  .bottom > :global(*) {
    pointer-events: auto;
  }

  .credit {
    justify-self: end;
    color: var(--color-text-muted);
    font-size: 11px;
    line-height: 1.2;
    text-shadow: 0 0 4px #000, 0 0 4px #000;
  }

  .credit:hover {
    color: var(--color-text-secondary);
  }

  .panel {
    inset: 14px 14px 14px auto;
    overflow: hidden;
    border: 1px solid var(--color-border-default);
    border-radius: var(--radius-lg);
    background: var(--color-surface-1);
  }

  .is-compact .panel {
    inset: auto 0 0;
    border-width: 1px 0 0;
    border-radius: var(--radius-xl) var(--radius-xl) 0 0;
  }

  .no-map,
  .no-photos {
    position: absolute;
    inset: 50% 1rem auto;
    z-index: 1;
    margin: 0;
    color: var(--color-text-muted);
    text-align: center;
    pointer-events: none;
  }

  /* Phones run the map to the edges of the page. */
  @media (max-width: 767px) {
    .stage {
      --stage-gap: 0;
      margin: 0 calc(-1 * var(--spacing-gutter)) calc(-1 * var(--spacing-gutter));
      border-width: 1px 0 0;
      border-radius: 0;
    }
  }
</style>
