<script lang="ts">
  import { spokenDay } from "$lib/review/review-words";
  import type { SlideProps } from "$lib/review/review-slides";
  import ReviewArt from "../ReviewArt.svelte";
  import ReviewFrame from "../ReviewFrame.svelte";

  let { card, review }: SlideProps<"first"> = $props();
  const title = $derived(review.title(card.titleId));
</script>

<ReviewFrame>
  {#snippet words()}
    <p class="review-note arrive">First up, {spokenDay(card.at.slice(0, 10), review.spansYears)}</p>
    <h2 class="review-lead arrive" style:--d="100">{title.name}</h2>
    {#if card.part}<p class="review-note arrive" style:--d="180">{card.part}</p>{/if}
  {/snippet}
  <div class="cover dealt" style:--d="220" style:--tilt="-3deg" style:--shape={title.aspect}><ReviewArt {title} large /></div>
</ReviewFrame>

<style>
  .cover {
    justify-self: center;
    width: min(74cqw, 52cqh * var(--shape), 30rem);
  }
</style>
