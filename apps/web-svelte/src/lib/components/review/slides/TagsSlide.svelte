<script lang="ts">
  import { counted } from "$lib/review/review-words";
  import type { SlideProps } from "$lib/review/review-slides";
  import ReviewFrame from "../ReviewFrame.svelte";

  let { card, review }: SlideProps<"tags"> = $props();
  const most = $derived(card.tags[0].titleCount);
</script>

<ReviewFrame>
  {#snippet words()}
    <h2 class="review-lead arrive">Your titles had these in common</h2>
  {/snippet}
  <ol>
    {#each card.tags as tag, index (tag.titleId)}
      {@const title = review.title(tag.titleId)}
      <li class="slide-in" style="{title.paper.style}--d:{140 + index * 110};--from-x:{index % 2 ? '110cqw' : '-110cqw'};--share:{tag.titleCount / most};--rank:{index}">
        <b class="review-clip">{title.name}</b>
        <span>{counted(tag.titleCount, "title")}</span>
      </li>
    {/each}
  </ol>
</ReviewFrame>

<style>
  ol { display: grid; gap: clamp(0.5rem, 1.6cqh, 1rem); }

  /* Strips cut to length: the longest is on the most titles. */
  li {
    display: flex;
    align-items: baseline;
    justify-content: space-between;
    gap: 1rem;
    width: calc(100% * (0.5 + 0.5 * var(--share)));
    padding: clamp(0.8rem, 2.2cqh, 1.3rem) 1.1rem;
    border-radius: var(--radius-sm);
    background: var(--paper-grain) 0 0 / 256px color-mix(in srgb, var(--entity-accent) calc(100% - 9% * var(--rank)), #fff4ec);
    box-shadow: var(--shadow-elevated);
    color: var(--color-accent-950);
  }

  li:nth-child(even) { margin-left: auto; }
  b { font: 700 clamp(1.15rem, 5cqmin, 1.9rem) / 1.1 var(--font-heading); letter-spacing: -0.03em; }
  span { flex: none; font-size: 0.875rem; font-weight: 600; }
</style>
