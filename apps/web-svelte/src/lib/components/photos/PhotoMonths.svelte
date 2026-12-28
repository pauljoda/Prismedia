<script lang="ts">
  import { localDateKey } from "$lib/calendar/release-calendar";
  import { formatPhotoDay, formatPhotoMonth, weekdayNames } from "$lib/photos/photo-dates";
  import { itemsInRange, type PhotoMonthBlock } from "$lib/photos/photo-layout";
  import type { PhotoTimelineStore } from "$lib/photos/photo-timeline.svelte";
  import PhotoCover from "./PhotoCover.svelte";

  /** Months as calendars, each day with photos shown by one of them. */
  interface Props {
    blocks: readonly PhotoMonthBlock[];
    cellGap: number;
    firstWeekday: number;
    headingHeight: number;
    onOpenDay: (date: string) => void;
    /** Rendered range, as offsets into the layout. */
    range: { from: number; to: number };
    store: PhotoTimelineStore;
  }

  let { blocks, cellGap, firstWeekday, headingHeight, onOpenDay, range, store }: Props = $props();

  const weekdays = $derived(weekdayNames(firstWeekday));
  const today = localDateKey(new Date());
</script>

{#each itemsInRange(blocks, range.from, range.to) as block (block.month.key)}
  {@const days = new Map(block.month.days.map((day) => [Number(day.date?.slice(8)), day]))}
  <section
    class="photo-month"
    style:top={`${block.top}px`}
    style:left={`${block.left}px`}
    style:width={`${block.width}px`}
    style:--cell={`${block.cell}px`}
    style:--cell-gap={`${cellGap}px`}
  >
    <div class="photo-month-head" style:height={`${headingHeight}px`}>
      <h2>{formatPhotoMonth(block.month.key)} <span>{block.month.count}</span></h2>
      <div class="photo-month-grid photo-month-weekdays" aria-hidden="true">
        {#each weekdays as weekday, index (index)}<span>{weekday}</span>{/each}
      </div>
    </div>
    <div class="photo-month-grid">
      {#each { length: block.length }, index (index)}
        {@const number = index + 1}
        {@const date = `${block.month.key}-${String(number).padStart(2, "0")}`}
        {@const day = days.get(number)}
        <div
          class="photo-month-day"
          class:has-photos={day !== undefined}
          class:is-today={date === today}
          style:grid-column-start={index === 0 ? block.leading + 1 : undefined}
        >
          {#if day}
            <PhotoCover
              label={`${formatPhotoDay(date)}, ${day.shapes.length} ${day.shapes.length === 1 ? "photo" : "photos"}`}
              photo={store.coverFor(date)}
              width={block.cell}
              height={block.cell}
              onOpen={() => onOpenDay(date)}
            />
          {/if}
          <span class="photo-month-number" aria-hidden="true">{number}</span>
        </div>
      {/each}
    </div>
  </section>
{/each}

<style>
  .photo-month {
    position: absolute;
  }

  .photo-month-head {
    display: flex;
    flex-direction: column;
    justify-content: space-between;
    padding-bottom: 0.3rem;
  }

  .photo-month-head h2 {
    margin: 0;
    font-family: var(--font-heading);
    font-size: 1rem;
    font-weight: 600;
    line-height: 1.3;
  }

  .photo-month-head h2 span {
    margin-left: 0.4rem;
    color: var(--color-text-muted);
    font-variant-numeric: tabular-nums;
    font-size: 0.75rem;
    font-weight: 400;
  }

  .photo-month-grid {
    display: grid;
    grid-template-columns: repeat(7, var(--cell));
    grid-auto-rows: var(--cell);
    gap: var(--cell-gap);
  }

  .photo-month-weekdays {
    grid-auto-rows: auto;
    color: var(--color-text-muted);
    font-variant-numeric: tabular-nums;
    font-size: var(--text-caption);
    line-height: 1;
  }

  .photo-month-day {
    position: relative;
    border-radius: var(--radius-md);
    box-shadow: inset 0 0 0 1px var(--color-border-subtle);
    color: var(--color-text-disabled);
  }

  .photo-month-day.has-photos {
    box-shadow: none;
    color: var(--color-text-primary);
  }

  .photo-month-day.has-photos::after {
    content: "";
    position: absolute;
    inset: 0 0 auto;
    z-index: 4;
    height: min(2.2rem, 60%);
    /* Slightly squarer than the photo, so its softened corner pixels are shaded too and do not show as a rim. */
    border-radius: calc(var(--radius-md) - 1px) calc(var(--radius-md) - 1px) 0 0;
    background: linear-gradient(180deg, rgb(0 0 0 / 0.6), transparent);
    pointer-events: none;
  }

  .photo-month-day.is-today {
    outline: 2px solid var(--color-text-primary);
    outline-offset: -2px;
  }

  .photo-month-number {
    position: absolute;
    top: 0.4rem;
    left: 0.45rem;
    z-index: 5;
    font-variant-numeric: tabular-nums;
    font-size: var(--text-caption);
    line-height: 1;
    pointer-events: none;
  }
</style>
