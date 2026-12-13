<script lang="ts">
  import { X } from "@lucide/svelte";
  import { Button } from "@prismedia/ui-svelte";
  import type { PhotoTrip } from "$lib/api/photo-map";
  import { formatDays } from "$lib/photos/photo-places";
  import PhotoCover from "../PhotoCover.svelte";

  /** Every trip beside the map. On phones they are a strip below it. */
  interface Props {
    compact: boolean;
    onChoose: (trip: PhotoTrip) => void;
    onClose: () => void;
    trips: PhotoTrip[];
  }

  let { compact, onChoose, onClose, trips }: Props = $props();

  const COVER = 56;
</script>

<aside class="trips" class:is-compact={compact} aria-label="Trips">
  <header>
    <h2>Trips</h2>
    <Button variant="ghost" size="icon-sm" aria-label="Close" title="Close" onclick={onClose}><X class="size-4" /></Button>
  </header>
  <ul>
    {#each trips as trip (trip.days.from)}
      <li>
        <button type="button" class="trip" onclick={() => onChoose(trip)}>
          <span class="cover" aria-hidden="true"><PhotoCover label="" photo={trip.covers[0]} width={COVER} height={COVER} /></span>
          <span class="text">
            <span class="name">{trip.name}</span>
            <span class="meta">{formatDays(trip.days)}</span>
            <span class="meta count">{trip.count.toLocaleString()}</span>
          </span>
        </button>
      </li>
    {/each}
  </ul>
</aside>

<style>
  .trips {
    display: grid;
    grid-template-columns: minmax(0, 1fr);
    grid-template-rows: auto minmax(0, 1fr);
    gap: 0.5rem;
    height: 100%;
    padding-top: 0.8rem;
  }

  header {
    display: flex;
    align-items: center;
    justify-content: space-between;
    padding: 0 0.7rem 0 1rem;
  }

  h2 {
    margin: 0;
    font-family: var(--font-heading);
    font-size: 1.1rem;
    font-weight: 600;
  }

  ul {
    display: grid;
    align-content: start;
    gap: 0.15rem;
    margin: 0;
    padding: 0 0.5rem 0.75rem;
    overflow-y: auto;
    overscroll-behavior: contain;
    list-style: none;
  }

  .trip {
    display: flex;
    align-items: center;
    gap: 0.75rem;
    width: 100%;
    padding: 0.5rem;
    border-radius: var(--radius-md, 10px);
    text-align: left;
    cursor: pointer;
    transition: background var(--duration-fast, 120ms);
  }

  .trip:hover {
    background: var(--color-surface-2);
  }

  .cover {
    flex: none;
    width: 56px;
    height: 56px;
  }

  .cover :global(.entity-thumbnail) {
    height: 100%;
  }

  .text {
    display: grid;
    flex: 1 1 0;
    grid-template-columns: minmax(0, 1fr) auto;
    align-items: baseline;
    gap: 0.3rem 0.5rem;
    min-width: 0;
  }

  .name {
    grid-column: 1 / -1;
    overflow: hidden;
    color: var(--color-text-primary);
    font-size: 0.92rem;
    font-weight: 500;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  .meta {
    overflow: hidden;
    color: var(--color-text-muted);
    font-size: 0.8rem;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  .count {
    font-family: var(--font-mono);
    font-size: 0.75rem;
  }

  .is-compact {
    height: auto;
  }

  .is-compact ul {
    grid-auto-flow: column;
    grid-auto-columns: min(17rem, 75vw);
    overflow: auto hidden;
    scrollbar-width: none;
  }
</style>
