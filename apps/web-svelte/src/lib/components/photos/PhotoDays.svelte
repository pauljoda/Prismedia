<script lang="ts">
  import { Checkbox } from "@prismedia/ui-svelte";
  import type { PhotoDay } from "$lib/api/photos";
  import { formatPhotoDay } from "$lib/photos/photo-dates";
  import { itemsInRange, placePhotos, type PhotoDaysLayout } from "$lib/photos/photo-layout";
  import type { PhotoSelection } from "$lib/photos/photo-selection.svelte";
  import type { PhotoTimelineStore } from "$lib/photos/photo-timeline.svelte";
  import PhotoTile from "./PhotoTile.svelte";

  /** Photos grouped by the day they were taken. Only the part near the visible range is rendered. */
  interface Props {
    compact: boolean;
    gap: number;
    layout: PhotoDaysLayout;
    onOpen: (index: number) => void;
    onSelectDay?: (day: PhotoDay, selected: boolean) => void;
    /** Rendered range, as offsets into the layout. */
    range: { from: number; to: number };
    /** Left out where photos are only looked at. */
    selection?: PhotoSelection;
    store: PhotoTimelineStore;
    width: number;
  }

  let { compact, gap, layout, onOpen, onSelectDay, range, selection, store, width }: Props = $props();

  const sections = $derived(itemsInRange(layout.sections, range.from, range.to));
</script>

{#each sections as section (section.day.date)}
  {@const { day } = section}
  {@const picked = selection?.countOn(day.date) ?? 0}
  <section class="photo-day" class:is-compact={compact} class:selectable={!!selection} style:top={`${section.top}px`} style:height={`${section.height}px`}>
    <div class="photo-day-head">
      <h2>{formatPhotoDay(day.date, { short: compact || width < 450 })}</h2>
      <span class="photo-day-count">{#if picked > 0}{picked.toLocaleString()} / {/if}{day.shapes.length.toLocaleString()}</span>
      {#if selection && onSelectDay}
        <div class="day-toggle">
          <Checkbox
            class="size-5 border-text-muted/70"
            size="md"
            disabled={selection.loadingDay(day.date)}
            checked={picked === day.shapes.length}
            indeterminate={picked > 0 && picked < day.shapes.length}
            aria-label={`Select ${formatPhotoDay(day.date)}`}
            onchange={(checked) => onSelectDay?.(day, checked)}
          />
        </div>
      {/if}
    </div>
    {#each itemsInRange(section.rows, range.from - section.top, range.to - section.top) as row (row.start)}
      {@const shapes = day.shapes.slice(row.start - day.start, row.end - day.start)}
      {#each placePhotos(row, shapes, width, gap) as box, offset (row.start + offset)}
        {@const photo = store.photoAt(row.start + offset)}
        <div
          class="photo-box"
          data-photo-index={row.start + offset}
          style:top={`${row.top}px`}
          style:left={`${box.left}px`}
          style:width={`${box.width}px`}
          style:height={`${row.height}px`}
        >
          {#if photo}
            <PhotoTile
              {photo}
              width={box.width}
              height={row.height}
              onOpen={() => onOpen(row.start + offset)}
              onSelectedChange={selection && ((selected) => selection.set([photo], day.date, selected))}
              selected={selection?.has(photo.id)}
              selectMode={selection?.active}
            />
          {/if}
        </div>
      {/each}
    {/each}
  </section>
{/each}

<style>
  .photo-day {
    position: absolute;
    inset-inline: 0;
  }

  .photo-day-head {
    display: flex;
    align-items: center;
    gap: 0.6rem;
    height: 1.5rem;
  }

  .selectable .photo-day-head {
    height: 2.125rem;
  }

  .selectable h2 {
    font-size: 1.1rem;
    letter-spacing: -0.015em;
  }

  .day-toggle {
    display: flex;
    margin-left: auto;
  }

  .photo-day-head h2 {
    margin: 0;
    font-family: var(--font-heading, Geist, sans-serif);
    font-weight: 600;
    line-height: 1.05;
  }

  .is-compact .day-toggle { order: -1; margin-left: 0; }

  .is-compact h2 { font-size: 0.96rem; }

  .photo-day-count {
    white-space: nowrap;
    color: var(--color-text-muted);
    font-family: var(--font-mono);
    font-size: 0.8rem;
  }

  .photo-box {
    position: absolute;
    border-radius: var(--radius-sm, 6px);
    background: var(--color-surface-1);
  }

  /* Phones run the photos edge to edge, so only the heading keeps the page gutter. */
  .is-compact {
    --radius-sm: 0px;
    --color-border-subtle: transparent;
  }

  .is-compact .photo-day-head {
    padding-inline: 1.25rem;
  }
</style>
