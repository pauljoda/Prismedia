<script lang="ts">
  import { ACTIVITY_REVIEW_SPAN } from "$lib/api/generated/codes";
  import { formatDayKey } from "$lib/stats/consumption-stats";
  import { spokenAmount } from "$lib/review/review-words";
  import { stepName, type SlideProps } from "$lib/review/review-slides";
  import ReviewArt from "../ReviewArt.svelte";
  import ReviewFrame from "../ReviewFrame.svelte";

  let { card, review }: SlideProps<"timeline"> = $props();
  const peak = $derived(card.steps[card.peakIndex]);
  /** More steps than fit a screen keep the most recent. */
  const steps = $derived(card.steps.slice(-20));

  function label(day: string): string {
    return formatDayKey(day, card.span === ACTIVITY_REVIEW_SPAN.year ? { year: "numeric" }
      : card.span === ACTIVITY_REVIEW_SPAN.month ? { month: "short" } : { month: "short", day: "numeric" });
  }
</script>

<ReviewFrame>
  {#snippet words()}
    <h2 class="review-lead arrive">{stepName(card.span, peak)} was your busiest {card.span}</h2>
    <p class="review-note arrive" style:--d="100">{spokenAmount(review.measureCode, peak.amount)}</p>
  {/snippet}
  <ol class="review-slip arrive" style:--count={steps.length}>
    {#each steps as step, index (step.firstDay)}
      {@const title = step.titleId ? review.title(step.titleId) : null}
      <li class:peak={step === peak} style="{title?.paper.style ?? ''}--share:{step.amount / peak.amount};--d:{180 + index * 45}">
        <span class="when">{label(step.firstDay)}</span>
        <span class="track">
          {#if title}<span class="bar grow-x" aria-hidden="true"></span>{/if}
          {#if title}<span class="name review-clip">{title.name}</span>{/if}
        </span>
        {#if title}<span class="thumb"><ReviewArt {title} /></span>{/if}
      </li>
    {/each}
  </ol>
</ReviewFrame>

<style>
  ol {
    display: grid;
    grid-template-rows: repeat(var(--count), minmax(0, 1fr));
    height: min(64cqh, var(--count) * 3.6rem);
    padding: 0.5rem 0.75rem;
  }

  li {
    display: grid;
    grid-template-columns: 3.4rem minmax(0, 1fr) 1.9rem;
    align-items: center;
    gap: 0.6rem;
    min-height: 0;
  }

  .when { font-size: 0.8125rem; color: var(--color-text-muted); white-space: nowrap; }
  .peak .when { color: var(--color-text-primary); font-weight: 700; }

  .track {
    position: relative;
    display: flex;
    align-items: center;
    height: min(100% - 4px, 2.3rem);
    border-radius: var(--radius-xs);
    background: var(--color-bg);
    box-shadow: var(--shadow-well);
  }

  .bar {
    position: absolute;
    inset: 0 auto 0 0;
    width: max(5px, 100% * var(--share));
    border-radius: inherit;
    background: var(--paper-grain) 0 0 / 256px var(--entity-mid);
  }

  .peak .bar { background-color: var(--entity-accent); }
  .peak .name { color: var(--color-accent-950); font-weight: 700; }
  .name { position: relative; padding-inline: 0.6rem; font-size: 0.8125rem; line-height: 1.2; }
  .thumb { display: grid; place-items: center; height: 100%; min-height: 0; overflow: hidden; }
  .thumb :global(.art) { height: min(100% - 6px, 2.6rem); border-radius: 3px; box-shadow: var(--shadow-card); }

  @container stage (min-width: 48rem) and (min-aspect-ratio: 1 / 1) {
    ol { height: min(78cqh, var(--count) * 4rem); }
  }
</style>
