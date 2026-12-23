<script lang="ts">
  import { setContext, untrack } from "svelte";
  import type { Review } from "$lib/review/review";
  import type { ReviewLayer, ReviewPlayer } from "$lib/review/review-player.svelte";
  import ReviewSheets from "./ReviewSheets.svelte";

  /** One slide with its paper. Everything on it moves once, when the sheet is laid down. */
  let { layer, player, review }: { layer: ReviewLayer; player: ReviewPlayer; review: Review } = $props();

  setContext("review-still", untrack(() => layer.still));
  const slide = $derived(player.slides[layer.index]);
  const current = $derived(layer.index === player.index && !layer.leaving);
</script>

<section
  class="layer"
  class:leaving={layer.leaving}
  class:bright={slide.look.bright}
  data-review-still={layer.still || undefined}
  style={slide.look.paper?.style}
  inert={!current}
  aria-label="{layer.index + 1} of {player.slides.length}"
>
  <ReviewSheets look={slide.look} papers={review.papers.map((paper) => paper.bright)} />
  <slide.component card={slide.card} {review} {player} turn={layer.index} />
</section>

<style>
  .layer {
    --review-ink: var(--color-text-primary);
    --review-ink-soft: color-mix(in srgb, var(--color-text-primary) 86%, transparent);
    position: absolute;
    inset: 0;
    overflow: hidden;
  }

  .bright {
    --review-ink: var(--color-accent-950);
    --review-ink-soft: color-mix(in srgb, var(--color-accent-950) 90%, transparent);
  }

  .leaving { animation: leave 400ms var(--ease-exit) forwards; }

  @keyframes leave { to { transform: translateX(-104%) rotate(-3deg); } }
</style>
