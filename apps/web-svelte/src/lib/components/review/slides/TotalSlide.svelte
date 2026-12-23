<script lang="ts">
  import { BookOpen, Headphones, Tv } from "@lucide/svelte";
  import { ACTIVITY_REVIEW_MEASURE, ENTITY_KIND } from "$lib/api/generated/codes";
  import { entityPaper } from "$lib/entities/entity-paper";
  import { counted, inDays, spokenTime } from "$lib/review/review-words";
  import type { SlideProps } from "$lib/review/review-slides";
  import ReviewCount from "../ReviewCount.svelte";
  import ReviewFrame from "../ReviewFrame.svelte";

  let { card, review }: SlideProps<"total"> = $props();
  const amount = $derived({
    [ACTIVITY_REVIEW_MEASURE.time]: card.activeSeconds,
    [ACTIVITY_REVIEW_MEASURE.opened]: card.openedCount,
    [ACTIVITY_REVIEW_MEASURE.completed]: card.completedCount,
    [ACTIVITY_REVIEW_MEASURE.skipped]: card.skippedCount,
  }[review.measureCode]);
  const figure = $derived(review.measure.figure(amount));
  const days = $derived(inDays(card.activeSeconds));
  const modes = $derived([
    { label: "Watching", seconds: card.viewingSeconds, icon: Tv, paper: entityPaper(ENTITY_KIND.movie) },
    { label: "Listening", seconds: card.listeningSeconds, icon: Headphones, paper: entityPaper(ENTITY_KIND.audioTrack) },
    { label: "Reading", seconds: card.readingSeconds, icon: BookOpen, paper: entityPaper(ENTITY_KIND.book) },
  ].filter((mode) => mode.seconds > 0).sort((a, b) => b.seconds - a.seconds));
</script>

<ReviewFrame>
  {#snippet words()}
    <h2 class="arrive"><span class="review-figure"><ReviewCount value={figure.value} /></span> <span class="review-unit">{figure.unit}</span></h2>
    {#if days}<p class="review-lead arrive" style:--d="160">That is {days}.</p>{/if}
    <p class="review-note arrive" style:--d="260">
      {counted(card.titleCount, "title")} on {counted(card.activeDays, "day")}
    </p>
  {/snippet}
  <ul>
    {#each modes as mode, index (mode.label)}
      <li class="review-slip slide-in" style="{mode.paper.style}--d:{240 + index * 110};--share:{mode.seconds / modes[0].seconds}">
        <span class="label"><mode.icon aria-hidden="true" /><span>{mode.label}</span><b>{spokenTime(mode.seconds)}</b></span>
        <span class="well" aria-hidden="true"><span class="bar grow-x" style:--d={420 + index * 110}></span></span>
      </li>
    {/each}
  </ul>
</ReviewFrame>

<style>
  ul { display: grid; gap: clamp(0.75rem, 2.5cqh, 1.5rem); }

  li { display: grid; gap: 0.75rem; padding: 1rem; }
  .label { display: flex; align-items: center; gap: 0.7rem; font-size: clamp(1rem, 3.2cqmin, 1.3rem); }
  .label :global(svg) { width: 1.35em; color: var(--entity-accent); }
  .label b { margin-left: auto; font-weight: 650; text-align: right; }
  .well { height: clamp(1.1rem, 4cqh, 2.4rem); overflow: hidden; border-radius: var(--radius-sm); background: var(--color-bg); box-shadow: var(--shadow-well); }
  .bar { display: block; width: max(0.5rem, 100% * var(--share)); height: 100%; border-radius: inherit; background: var(--paper-grain) 0 0 / 256px var(--entity-accent); }
</style>
