<script lang="ts">
  import { counted, kindNoun, listed } from "$lib/review/review-words";
  import type { SlideProps } from "$lib/review/review-slides";
  import ReviewFrame from "../ReviewFrame.svelte";

  let { card, review }: SlideProps<"opening"> = $props();
</script>

<ReviewFrame>
  {#snippet words()}
    <h2 class="arrive {review.isYear ? 'year' : 'range'}">{review.label}</h2>
    <p class="review-lead arrive" style:--d="140">{counted(card.titleCount, "title")}</p>
    <p class="review-note kinds arrive" style:--d="240">{listed(card.kinds.map((kind) => kindNoun(kind, 2)))}</p>
  {/snippet}
  <span></span>
</ReviewFrame>

<style>
  .year {
    font: 780 clamp(7rem, 38cqmin, 24rem) / 0.82 var(--font-heading);
    letter-spacing: -0.08em;
    margin: 0 0 0.12em -0.04em;
  }

  .kinds { max-width: 15em; }

  .range {
    max-width: 8em;
    margin-bottom: 0.4em;
    font: 750 clamp(3rem, 14cqmin, 7.5rem) / 0.96 var(--font-heading);
    letter-spacing: -0.055em;
    text-wrap: balance;
  }
</style>
