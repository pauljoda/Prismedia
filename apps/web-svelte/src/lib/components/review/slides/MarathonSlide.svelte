<script lang="ts">
  import { kindNoun, spokenDay, spokenTime } from "$lib/review/review-words";
  import type { SlideProps } from "$lib/review/review-slides";
  import ReviewArt from "../ReviewArt.svelte";
  import ReviewFrame from "../ReviewFrame.svelte";
  import ReviewCount from "../ReviewCount.svelte";

  let { card, review }: SlideProps<"marathon"> = $props();
  const title = $derived(review.title(card.titleId));
  /** One sheet per part, up to what a stack can show. */
  const sheets = $derived(Math.min(card.partCount, 14));
</script>

<ReviewFrame>
  {#snippet words()}
    <h2 class="arrive">
      <span class="review-figure"><ReviewCount value={card.partCount} /></span>
      <span class="review-unit">{kindNoun(card.partKind, card.partCount)} in one day</span>
    </h2>
    <p class="review-lead arrive" style:--d="140">{title.name}</p>
    <p class="review-note arrive" style:--d="220">{spokenDay(card.day, review.spansYears)} · {spokenTime(card.activeSeconds)}</p>
  {/snippet}
  <div class="stack" style="{title.paper.style}--shape:{title.aspect};--sheets:{sheets}">
    {#each { length: sheets - 1 } as _, index (index)}
      <span class="sheet dealt" style:--n={sheets - 1 - index} style:--d={index * 80} aria-hidden="true"></span>
    {/each}
    <span class="top dealt" style:--d={sheets * 80}><ReviewArt {title} large /></span>
  </div>
</ReviewFrame>

<style>
  .stack {
    --w: min(52cqw, 40cqh * var(--shape), 22rem);
    --step: min(1.1rem, 22cqw / var(--sheets));
    position: relative;
    justify-self: center;
    width: var(--w);
    margin: calc(var(--step) * var(--sheets) * 0.55) calc(var(--step) * var(--sheets)) 0 0;
  }

  .sheet {
    position: absolute;
    inset: 0;
    border-radius: var(--radius-md);
    background: var(--paper-grain) 0 0 / 256px color-mix(in srgb, var(--entity-accent) calc(100% - 100% * var(--n) / var(--sheets)), var(--entity-deep));
    box-shadow: var(--shadow-panel);
    transform: translate(calc(var(--step) * var(--n)), calc(var(--step) * var(--n) * -0.55));
  }

  .top { position: relative; display: block; }
</style>
