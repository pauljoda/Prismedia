<script lang="ts">
  import type { Snippet } from "svelte";
  import { Camera, ImageOff, ListChecks, Pencil, X } from "@lucide/svelte";
  import { Button, buttonVariants, cn } from "@prismedia/ui-svelte";
  import type { DayRange } from "$lib/api/photo-map";
  import StatePlaceholder from "$lib/components/StatePlaceholder.svelte";
  import { elementSize } from "$lib/hooks/element-size.svelte";
  import { layoutPhotoDays } from "$lib/photos/photo-layout";
  import { formatDays, SELECT_LIMIT } from "$lib/photos/photo-places";
  import { PhotoScroll } from "$lib/photos/photo-scroll.svelte";
  import { PHOTO_PAGE_SIZE, type PhotoTimelineStore } from "$lib/photos/photo-timeline.svelte";
  import PhotoCover from "../PhotoCover.svelte";
  import PhotoDays from "../PhotoDays.svelte";

  /** The photos of one place or trip beside the map. On phones they are a strip below it. */
  interface Props {
    /** Further things to do with the photos. */
    actions?: Snippet;
    compact: boolean;
    days: DayRange | null;
    name: string;
    onClose: () => void;
    onOpen: (index: number) => void;
    /** Changes the name. Without it the name is fixed. */
    onRename?: () => void;
    selectHref: string;
    store: PhotoTimelineStore;
    timelineHref: string;
  }

  let { actions, compact, days, name, onClose, onOpen, onRename, selectHref, store, timelineHref }: Props = $props();

  const GAP = 4;
  const ROW_HEIGHT = 120;
  const STRIP_HEIGHT = 120;
  const HEADING_HEIGHT = 31;
  const SECTION_GAP = 18;
  const LOAD_DELAY_MS = 80;

  const size = elementSize();
  const scroll = new PhotoScroll(() => 0);

  /** Most photos in the strip, which grows as the viewer gets near its end. */
  let stripLimit = $state(PHOTO_PAGE_SIZE);

  const width = $derived(Math.floor(size.width));
  const layout = $derived(!compact && width > 0
    ? layoutPhotoDays(store.days, { width, gap: GAP, rowHeight: ROW_HEIGHT, headingHeight: HEADING_HEIGHT, sectionGap: SECTION_GAP })
    : null);
  const stripLength = $derived(compact ? Math.min(stripLimit, store.total) : 0);
  const range = $derived({ from: scroll.top - scroll.height, to: scroll.top + scroll.height * 2 });

  $effect(() => {
    if (!layout) return;
    const last = layout.sections.findLast((section) => section.top < range.to);
    const first = layout.sections.find((section) => section.top + section.height > range.from);
    if (!first || !last) return;
    const timer = window.setTimeout(
      () => void store.ensurePhotos(first.day.start, last.day.start + last.day.shapes.length),
      LOAD_DELAY_MS,
    );
    return () => window.clearTimeout(timer);
  });

  $effect(() => {
    if (stripLength > 0) void store.ensurePhotos(0, stripLength);
  });

  function growStrip({ currentTarget: strip }: { currentTarget: HTMLElement }) {
    const isNearEnd = strip.scrollLeft + strip.clientWidth * 3 > strip.scrollWidth;
    if (isNearEnd && stripLimit < store.total) stripLimit += PHOTO_PAGE_SIZE;
  }
</script>

<aside class="panel" class:is-compact={compact} aria-label={name}>
  <header>
    <div class="title">
      <h2>{name}</h2>
      <p>
        {#if days}{formatDays(days)} ·{" "}{/if}<span class="count">{store.loadState === "ready" ? store.total.toLocaleString() : "…"}</span>
      </p>
    </div>
    {#if onRename}
      <Button variant="ghost" size="icon-sm" aria-label={`Rename ${name}`} title="Rename" onclick={onRename}><Pencil class="size-4" /></Button>
    {/if}
    <Button variant="ghost" size="icon-sm" aria-label="Close" title="Close" onclick={onClose}><X class="size-4" /></Button>
  </header>
  <div class="actions">
    <a href={timelineHref} class={buttonVariants({ variant: "secondary", size: "sm" })}><Camera class="size-3.5" />Timeline</a>
    {#if store.total <= SELECT_LIMIT}
      <a href={selectHref} class={cn(buttonVariants({ variant: "outline", size: "sm" }))}><ListChecks class="size-3.5" />Select all</a>
    {/if}
    {@render actions?.()}
  </div>

  {#if store.loadState === "error"}
    <StatePlaceholder icon={ImageOff} title="Photos did not load">
      <Button variant="outline" size="sm" onclick={() => void store.load()}>Retry</Button>
    </StatePlaceholder>
  {:else if compact}
    <div class="strip" style:height={`${STRIP_HEIGHT}px`} onscroll={growStrip}>
      {#each { length: stripLength }, index (index)}
        {@const photo = store.photoAt(index)}
        <div style:width={`${STRIP_HEIGHT}px`}>
          <PhotoCover label={photo?.title ?? ""} {photo} width={STRIP_HEIGHT} height={STRIP_HEIGHT} onOpen={() => onOpen(index)} />
        </div>
      {/each}
    </div>
  {:else}
    <div class="photos">
      <div class="photos-content" style:height={`${layout?.height ?? 0}px`} use:size.attach {@attach scroll.attach}>
        {#if layout}
          <PhotoDays compact={false} gap={GAP} {layout} {onOpen} {range} {store} {width} />
        {/if}
      </div>
    </div>
  {/if}
</aside>

<style>
  .panel {
    display: grid;
    grid-template-columns: minmax(0, 1fr);
    grid-template-rows: auto auto minmax(0, 1fr);
    gap: 0.75rem;
    height: 100%;
    padding: 0.95rem 0 0;
  }

  header {
    display: flex;
    align-items: flex-start;
    gap: 0.3rem;
    padding: 0 0.7rem 0 1rem;
  }

  .title {
    display: grid;
    flex: 1 1 0;
    gap: 0.35rem;
    min-width: 0;
  }

  h2 {
    margin: 0;
    overflow-wrap: anywhere;
    font-family: var(--font-heading);
    font-size: 1rem;
    font-weight: 600;
    line-height: 1.25;
  }

  p {
    margin: 0;
    color: var(--color-text-muted);
    font-size: 0.8125rem;
    line-height: 1.2;
  }

  .count {
    font-variant-numeric: tabular-nums;
    font-size: 0.75rem;
  }

  .actions {
    display: flex;
    flex-wrap: wrap;
    gap: 0.4rem;
    padding: 0 1rem;
  }

  .actions > :global(*) {
    flex: 1 1 auto;
  }

  .photos {
    overflow-y: auto;
    overscroll-behavior: contain;
    padding: 0 1rem 1rem;
  }

  .photos-content {
    position: relative;
    isolation: isolate;
  }

  .strip {
    position: relative;
    display: flex;
    gap: 4px;
    overflow-x: auto;
    padding-inline: 1rem;
    scrollbar-width: none;
  }

  .strip > div {
    flex: none;
  }

  .is-compact {
    height: auto;
    padding-bottom: 1rem;
  }

  .is-compact .actions {
    flex-wrap: nowrap;
    overflow-x: auto;
    scrollbar-width: none;
  }
</style>
