<script lang="ts">
  import { formatPhotoDay } from "$lib/photos/photo-dates";
  import type { PhotoTimelineStore } from "$lib/photos/photo-timeline.svelte";
  import PhotoCover from "./PhotoCover.svelte";

  /** Earlier years that have photos from today's date. */
  interface Props {
    compact: boolean;
    dates: string[];
    onOpenDay: (date: string) => void;
    store: PhotoTimelineStore;
  }

  let { compact, dates, onOpenDay, store }: Props = $props();

  const width = $derived(compact ? 138 : 190);
  const height = $derived(compact ? 88 : 100);

  $effect(() => {
    void store.ensureCovers(dates);
  });
</script>

<section class="anniversaries" class:is-compact={compact}>
  <h2>On this day</h2>
  <div class="anniversary-strip">
    {#each dates as date (date)}
      <div class="anniversary" style:width={`${width}px`} style:height={`${height}px`}>
        <PhotoCover label={formatPhotoDay(date)} photo={store.coverFor(date)} {width} {height} onOpen={() => onOpenDay(date)} />
        <span class="anniversary-year" aria-hidden="true">{date.slice(0, 4)}</span>
      </div>
    {/each}
  </div>
</section>

<style>
  .anniversaries h2 {
    margin: 0 0 0.55rem;
    font-family: var(--font-heading);
    font-size: 1rem;
    font-weight: 600;
  }

  .anniversary-strip {
    display: flex;
    gap: 0.4rem;
    overflow-x: auto;
    scrollbar-width: none;
  }

  /* Phones run the strip edge to edge, so that it reads as scrollable. */
  .is-compact > * {
    padding-inline: 1.25rem;
  }

  .anniversary {
    position: relative;
    flex: none;
  }

  .anniversary-year {
    position: absolute;
    inset: auto 0 0;
    z-index: 4;
    padding: 1.4rem 0.6rem 0.5rem;
    /* Slightly squarer than the photo, so its softened corner pixels are shaded too and do not show as a rim. */
    border-radius: 0 0 calc(var(--radius-md) - 1px) calc(var(--radius-md) - 1px);
    background: linear-gradient(180deg, transparent, rgb(0 0 0 / 0.75));
    font-family: var(--font-heading);
    font-size: 1rem;
    font-weight: 600;
    line-height: 1;
    pointer-events: none;
  }
</style>
