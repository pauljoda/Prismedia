<script lang="ts">
  import { onDestroy } from "svelte";
  import { Heart } from "@lucide/svelte";
  import type { EntityCard } from "$lib/api/entities";
  import EntityThumbnail from "$lib/components/thumbnails/EntityThumbnail.svelte";
  import { entityCardToThumbnailCard } from "$lib/entities/entity-grid";
  import { formatDuration } from "$lib/utils/format";

  /** One photo, filling a box its host has already sized to the photo's shape. */
  interface Props {
    photo: EntityCard;
    width: number;
    height: number;
    onOpen: () => void;
    /** Picks the photo. Left out where photos are only looked at. */
    onSelectedChange?: (selected: boolean) => void;
    selected?: boolean;
    selectMode?: boolean;
  }

  let { photo, width, height, onOpen, onSelectedChange, selected = false, selectMode = false }: Props = $props();

  const card = $derived({ ...entityCardToThumbnailCard(photo), aspectRatio: { width, height } });
  const duration = $derived(formatDuration(Number(photo.durationSeconds ?? 0)));

  // Touch has no hover to reveal the checkbox, so holding a photo picks it. A scroll cancels the hold.
  const HOLD_MS = 450;
  let holdTimer: number | undefined;
  let held = false;

  function startHold(event: PointerEvent) {
    held = false;
    if (event.pointerType !== "touch" || selectMode || !onSelectedChange) return;
    holdTimer = window.setTimeout(() => {
      held = true;
      onSelectedChange?.(true);
    }, HOLD_MS);
  }

  function endHold() {
    window.clearTimeout(holdTimer);
  }

  function swallowHeldClick(event: MouseEvent) {
    if (!held) return;
    held = false;
    event.preventDefault();
    event.stopPropagation();
  }

  onDestroy(endHold);
</script>

<div
  class="photo-tile"
  class:is-selected={selected}
  role="presentation"
  onpointerdown={startHold}
  onpointerup={endHold}
  onpointercancel={endHold}
  onpointerleave={endHold}
  onclickcapture={swallowHeldClick}
>
  <EntityThumbnail
    {card}
    artworkReactive={false}
    hoverPreviewsEnabled={false}
    imageSizes={`${width}px`}
    linkable={false}
    mediaOnly
    onActivate={selectMode ? undefined : onOpen}
    {onSelectedChange}
    selectable={onSelectedChange !== undefined}
    {selectMode}
    {selected}
  />
  {#if photo.isFavorite || duration}
    <div class="photo-marks">
      {#if photo.isFavorite}<span class="photo-mark" title="Favorite"><Heart class="size-3" fill="currentColor" aria-label="Favorite" /></span>{/if}
      {#if duration}<span class="photo-mark">{duration}</span>{/if}
    </div>
  {/if}
</div>

<style>
  .photo-tile {
    position: relative;
    height: 100%;
    user-select: none;
    -webkit-touch-callout: none;
  }

  .photo-tile.is-selected::after {
    content: "";
    position: absolute;
    inset: 0;
    z-index: 5;
    border-radius: var(--radius-sm, 6px);
    box-shadow: inset 0 0 0 3px var(--color-accent-300);
    pointer-events: none;
  }

  .photo-marks {
    position: absolute;
    bottom: 0.4rem;
    left: 0.4rem;
    z-index: 4;
    display: flex;
    gap: 0.25rem;
    pointer-events: none;
  }

  .photo-mark {
    display: inline-flex;
    align-items: center;
    height: 1.2rem;
    padding: 0 0.3rem;
    border-radius: var(--radius-xs, 4px);
    background: rgb(0 0 0 / 0.6);
    color: var(--color-text-primary);
    font-family: var(--font-mono);
    font-size: 0.7rem;
    line-height: 1;
  }
</style>
