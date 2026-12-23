<script lang="ts">
  import { counted, spokenDay } from "$lib/review/review-words";
  import type { SlideProps } from "$lib/review/review-slides";
  import ReviewArt from "../ReviewArt.svelte";
  import ReviewFrame from "../ReviewFrame.svelte";
  import ReviewCount from "../ReviewCount.svelte";

  let { card, review }: SlideProps<"on-repeat"> = $props();
  const title = $derived(review.title(card.titleId));
  const plays = $derived(Math.min(card.playCount, 24));
</script>

<ReviewFrame>
  {#snippet words()}
    <h2 class="arrive"><span class="review-figure"><ReviewCount value={card.playCount} /></span> <span class="review-unit">plays in one day</span></h2>
    <p class="review-lead arrive" style:--d="140">{title.name}</p>
    <p class="review-note arrive" style:--d="220">{[title.creator, spokenDay(card.day, review.spansYears)].filter(Boolean).join(" · ")}</p>
    {#if card.totalPlayCount > card.playCount}<p class="review-note arrive" style:--d="280">{counted(card.totalPlayCount, "play")} in all</p>{/if}
  {/snippet}
  <div class="record" style="{title.paper.style}--plays:{plays}">
    {#each { length: plays } as _, index (index)}
      <span class="turn" style:--turn="{(index * 360) / plays}deg" aria-hidden="true"><span class="arrive" style:--d={160 + index * 55}></span></span>
    {/each}
    <span class="cover dealt" style:--d="120"><ReviewArt {title} large /></span>
  </div>
</ReviewFrame>

<style>
  .record {
    --size: min(82cqw, 54cqh, 34rem);
    position: relative;
    display: grid;
    place-items: center;
    justify-self: center;
    width: var(--size);
    aspect-ratio: 1;
  }

  /* One tab for every play, set around the cover. */
  .turn { position: absolute; inset: 0; rotate: var(--turn); }

  .turn > span {
    position: absolute;
    top: 0;
    left: 50%;
    width: min(calc(var(--size) * 2.1 / var(--plays)), 2.4rem);
    height: calc(var(--size) * 0.13);
    margin-left: calc(min(calc(var(--size) * 2.1 / var(--plays)), 2.4rem) / -2);
    border-radius: var(--radius-xs);
    background: var(--paper-grain) 0 0 / 256px var(--entity-accent);
    box-shadow: var(--shadow-panel);
  }

  .cover { width: 54%; }
</style>
