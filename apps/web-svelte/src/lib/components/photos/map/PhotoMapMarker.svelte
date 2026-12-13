<script lang="ts">
  import { Button } from "@prismedia/ui-svelte";
  import type { PhotoMapPlace } from "$lib/api/photo-map";
  import PhotoCover from "../PhotoCover.svelte";

  /** A photo on the map that stands for everything taken around it. */
  interface Props {
    compact: boolean;
    onSelect: () => void;
    place: PhotoMapPlace;
    selected: boolean;
  }

  let { compact, onSelect, place, selected }: Props = $props();

  /** From here on, counts are rounded to keep the badge short. */
  const ROUNDED_FROM = 10_000;

  const size = $derived(compact ? 50 : 58);
  const count = $derived(new Intl.NumberFormat(undefined, place.count < ROUNDED_FROM ? {} : { notation: "compact" }).format(place.count));
  const label = $derived(`${place.name ?? "Unknown place"}, ${place.count.toLocaleString()} ${place.count === 1 ? "photo" : "photos"}`);
</script>

<div class="marker" class:is-selected={selected} style:--marker-size={`${size}px`}>
  <Button variant="ghost" class="marker-button" aria-label={label} aria-pressed={selected} onclick={onSelect} />
  <span class="marker-photo" aria-hidden="true"><PhotoCover label="" photo={place.cover} width={size} height={size} /></span>
  <span class="marker-ring"></span>
  {#if place.count > 1}<span class="marker-count" aria-hidden="true">{count}</span>{/if}
  {#if !compact && place.name}<span class="marker-name" aria-hidden="true">{place.name}</span>{/if}
</div>

<style>
  .marker {
    position: absolute;
    top: calc(var(--marker-size) / -2);
    left: calc(var(--marker-size) / -2);
    isolation: isolate;
    width: var(--marker-size);
    height: var(--marker-size);
  }

  /* Covers everything that shows the place, so that all of it can be pressed. */
  .marker > :global(.marker-button) {
    position: absolute;
    inset: 0;
    z-index: 5;
    width: 100%;
    height: 100%;
    padding: 0;
    border-radius: var(--radius-lg, 14px);
    background: none;
    cursor: pointer;
  }

  .marker > :global(span) {
    pointer-events: none;
  }

  .marker-photo,
  .marker-ring {
    position: absolute;
    inset: 0;
    border-radius: var(--radius-lg, 14px);
  }

  .marker-photo {
    overflow: hidden;
    background: var(--color-surface-2);
    box-shadow: 0 4px 14px rgb(0 0 0 / 0.6);
  }

  .marker-photo :global(.entity-thumbnail) {
    height: 100%;
    pointer-events: none;
  }

  /* Thumbnails have layers of their own, which the ring and the count have to stay above. */
  .marker-ring {
    z-index: 3;
    box-shadow: inset 0 0 0 2px rgb(255 255 255 / 0.85);
    pointer-events: none;
  }

  .marker:hover .marker-ring {
    box-shadow: inset 0 0 0 2px #fff;
  }

  .marker.is-selected .marker-ring {
    box-shadow: inset 0 0 0 3px #fff, 0 0 0 3px var(--entity-accent);
  }

  .marker-count {
    position: absolute;
    top: -7px;
    right: -7px;
    z-index: 4;
    height: 20px;
    padding: 0 6px;
    border-radius: var(--radius-sm, 6px);
    background: var(--color-surface-3);
    color: var(--color-text-primary);
    font: 500 11px/20px var(--font-mono);
  }

  .is-selected .marker-count {
    background: #fff;
    color: var(--color-accent-950);
  }

  .marker-name {
    position: absolute;
    top: calc(100% + 5px);
    left: 50%;
    transform: translateX(-50%);
    color: var(--color-text-primary);
    font: 500 12px/1 var(--font-body);
    white-space: nowrap;
    text-shadow: 0 0 4px #000, 0 0 8px #000, 0 1px 2px #000;
  }
</style>
