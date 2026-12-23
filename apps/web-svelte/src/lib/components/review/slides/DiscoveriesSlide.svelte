<script lang="ts">
  import { counted } from "$lib/review/review-words";
  import type { SlideProps } from "$lib/review/review-slides";
  import ReviewArt from "../ReviewArt.svelte";
  import ReviewFrame from "../ReviewFrame.svelte";
  import { spread } from "$lib/review/review-slides";
  import ReviewCount from "../ReviewCount.svelte";

  let { card, review }: SlideProps<"discoveries"> = $props();
  const titles = $derived(card.titleIds.map((id) => review.title(id)));
</script>

<ReviewFrame>
  {#snippet words()}
    <h2 class="arrive"><span class="review-figure"><ReviewCount value={card.newCount} /></span> <span class="review-unit">new to you here</span></h2>
    <p class="review-note arrive" style:--d="140">Out of {counted(card.titleCount, "title")}</p>
  {/snippet}
  <div class="spread" style:--spread={spread(titles)}>
    {#each titles as title, index (title.id)}
      <span class="dealt" style:--tilt="{index % 2 ? 3 : -3}deg" style:--d={100 + index * 90} style:--shape={title.aspect}><ReviewArt {title} large /></span>
    {/each}
  </div>
</ReviewFrame>

<style>
  /* Laid out in a zigzag, every cover whole. */
  .spread {
    --h: min(70cqw / var(--spread), 36cqh / var(--spread), 30cqh);
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: center;
    gap: 1.6rem 1rem;
  }

  .spread > span { width: calc(var(--h) * var(--shape)); }
  .spread > span:nth-child(even) { translate: 0 1.1rem; }

  @container stage (min-width: 48rem) and (min-aspect-ratio: 1 / 1) {
    .spread { --h: min(36cqw / var(--spread), 58cqh / var(--spread), 36cqh); gap: 2.4rem 1.6rem; }
  }
</style>
