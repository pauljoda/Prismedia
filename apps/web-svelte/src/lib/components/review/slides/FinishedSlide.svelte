<script lang="ts">
  import { counted, kindNoun, listed } from "$lib/review/review-words";
  import type { SlideProps } from "$lib/review/review-slides";
  import ReviewArt from "../ReviewArt.svelte";
  import ReviewFrame from "../ReviewFrame.svelte";
  import { spread } from "$lib/review/review-slides";
  import ReviewCount from "../ReviewCount.svelte";

  let { card, review }: SlideProps<"finished"> = $props();
  const titles = $derived(card.titleIds.map((id) => review.title(id)));
  /** A little lean, always the same for the same place. */
  const lean = (index: number) => ((index * 7) % 9) - 4;
</script>

<ReviewFrame>
  {#snippet words()}
    <h2 class="arrive"><span class="review-figure"><ReviewCount value={card.count} /></span> <span class="review-unit">finished</span></h2>
    <p class="review-note arrive" style:--d="140">
      {listed(card.kinds.map((kind) => counted(kind.count, kindNoun(kind.kind, 1), kindNoun(kind.kind, 2))))}
    </p>
  {/snippet}
  <div class="wall" style:--spread={spread(titles)}>
    {#each titles as title, index (title.id)}
      <span class="dealt" style:--d={120 + index * 55} style:--tilt="{lean(index)}deg" style:--shape={title.aspect}><ReviewArt {title} /></span>
    {/each}
  </div>
</ReviewFrame>

<style>
  .wall {
    --h: min(86cqw / var(--spread), 46cqh / var(--spread), 26cqh, 18rem);
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: center;
    gap: 0.5rem 0.4rem;
  }

  .wall > span { width: calc(var(--h) * var(--shape)); }

  @container stage (min-width: 48rem) and (min-aspect-ratio: 1 / 1) {
    .wall { --h: min(40cqw / var(--spread), 64cqh / var(--spread), 34cqh); }
  }
</style>
