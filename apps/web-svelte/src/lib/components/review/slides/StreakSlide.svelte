<script lang="ts">
  import { formatDayShort } from "$lib/stats/consumption-stats";
  import { counted } from "$lib/review/review-words";
  import { daysAround, type SlideProps } from "$lib/review/review-slides";
  import ReviewCount from "../ReviewCount.svelte";
  import ReviewFrame from "../ReviewFrame.svelte";

  let { card, turn, review }: SlideProps<"streak"> = $props();
  const paper = $derived(review.turnPaper(turn));
  const days = $derived(daysAround(card));
  const first = $derived(days.findIndex((day) => day.inRun));
</script>

<ReviewFrame>
  {#snippet words()}
    <h2 class="arrive"><span class="review-figure"><ReviewCount value={card.length} /></span> <span class="review-unit">days in a row</span></h2>
    <p class="review-note arrive" style:--d="140">{formatDayShort(card.firstDay)} to {formatDayShort(card.lastDay)}</p>
    <p class="review-note arrive" style:--d="200">Active on {counted(card.activeDays, "day")} altogether</p>
  {/snippet}
  <div class="days arrive" style="{paper.style}--count:{days.length}" style:--d="120" aria-hidden="true">
    {#each days as day, index (day.day)}
      <span class={day.inRun ? "run" : day.active ? "active" : ""}
        style:--d={day.inRun ? 500 + Math.min(900, (index - first) * (900 / card.length)) : 0}></span>
    {/each}
  </div>
</ReviewFrame>

<style>
  /* Every day of the period in order; the run is one unbroken line of cream. */
  .days {
    --columns: 14;
    display: grid;
    grid-template-columns: repeat(var(--columns), minmax(0, 1fr));
    gap: clamp(2px, 0.7cqmin, 6px);
    width: min(100%, 52cqh);
    margin-inline: auto;
    padding: 0.9rem;
    border-radius: var(--radius-xl);
    background: var(--paper-grain) 0 0 / 256px var(--color-surface-1);
    box-shadow: var(--shadow-elevated);
  }

  .days:has(> :nth-child(120)) { --columns: 19; }
  .days:not(:has(> :nth-child(43))) { --columns: 7; }
  .days > span { aspect-ratio: 1; border-radius: 2px; background: var(--color-bg); box-shadow: var(--shadow-well); }
  .days > .active { background: var(--entity-mid); box-shadow: none; }
  .days > .run { background: var(--color-text-primary); box-shadow: var(--shadow-card); animation: review-stamp 320ms var(--ease-settle) calc(var(--d) * 1ms) backwards; }
  :global([data-review-still]) .days > .run { animation: none; }
  @keyframes review-stamp { from { scale: 1.9; opacity: 0; } }
</style>
