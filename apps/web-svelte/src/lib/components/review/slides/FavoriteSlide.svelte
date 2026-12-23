<script lang="ts">
  import { getContext, onMount, untrack } from "svelte";
  import { Button } from "@prismedia/ui-svelte";
  import { ACTIVITY_REVIEW_MEASURE } from "$lib/api/generated/codes";
  import { counted, percent, spokenAmount } from "$lib/review/review-words";
  import type { SlideProps } from "$lib/review/review-slides";
  import { sayFavorite } from "$lib/review/review-slides";
  import ReviewArt from "../ReviewArt.svelte";
  import ReviewFrame from "../ReviewFrame.svelte";

  let { card, review, player }: SlideProps<"favorite"> = $props();
  const title = $derived(review.title(card.entry.titleId));
  const choices = $derived(card.choices.map((id) => review.title(id)));
  // Coming back to a guess that was already made shows the answer.
  const still = getContext<boolean>("review-still");
  let asking = $state(!still && untrack(() => card.choices.length > 0));
  let guess = $state<string | null>(null);

  onMount(() => {
    if (!asking) return;
    player.answer = () => (reveal(null), true);
  });

  function reveal(id: string | null) {
    if (!asking) return;
    guess = id;
    // The pressed cover is about to go, so focus returns to the story instead of being lost.
    document.activeElement?.closest<HTMLElement>("[role=dialog]")?.focus();
    asking = false;
    player.elapsed = 0;
    player.answer = null;
  }
</script>

<p class="sr-only" role="status">{card.choices.length && !asking ? sayFavorite(card, review) : ""}</p>
<ReviewFrame>
  {#snippet words()}
    {#if asking}
      <h2 class="review-lead arrive">Which one {review.measure.most}?</h2>
    {:else}
      <p class="review-note arrive">{guess === title.id ? "You guessed it" : guess ? "Not quite" : `Your most ${review.measureCode === ACTIVITY_REVIEW_MEASURE.time ? "active" : review.measureCode} title`}</p>
      <h2 class="review-lead arrive" style:--d="60">{title.name}</h2>
      {#if title.creator}<p class="review-note arrive" style:--d="100">{title.creator}</p>{/if}
      <p class="review-note arrive" style:--d="180">
        {spokenAmount(review.measureCode, card.entry.amount)} over {counted(card.entry.activeDays, "day")}, {percent(card.share)} {review.measure.share}
      </p>
    {/if}
  {/snippet}
  {#if asking}
    <div class="choices">
      {#each choices as choice, index (choice.id)}
        <Button variant="ghost" class="review-choice dealt" style="--d:{index * 90 + 120};--tilt:{[-2.5, 2, 1.5, -2][index]}deg" onclick={() => reveal(choice.id)}>
          <span class="pick" style:--shape={choice.aspect}><ReviewArt title={choice} /></span>
          <span class="review-slip caption"><span class="review-clip">{choice.name}</span></span>
        </Button>
      {/each}
    </div>
  {:else}
    <div class="winner dealt" style:--d="60" style:--tilt="2deg" style:--shape={title.aspect}><ReviewArt {title} large /></div>
  {/if}
</ReviewFrame>

<style>
  .choices {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 1rem 1.25rem;
    width: min(100%, 30rem);
    margin-inline: auto;
  }

  .choices :global(.review-choice) {
    display: grid;
    justify-items: center;
    align-content: end;
    height: auto;
    padding: 0;
    background: none;
    color: inherit;
    transition: translate var(--duration-normal) var(--ease-default), scale var(--duration-normal) var(--ease-default);
  }

  .choices :global(.review-choice:hover) { translate: 0 -4px; scale: 1.03; }
  .choices :global(.review-choice:active) { scale: 0.98; }
  .choices :global(.review-choice:focus-visible) { outline: 2px solid var(--review-ink); outline-offset: 4px; }

  .pick { width: min(100%, 20cqh * var(--shape), 14rem); }

  .caption {
    position: relative;
    max-width: 100%;
    margin-top: 0.45rem;
    padding: 0.35rem 0.7rem;
    border-radius: var(--radius-sm);
    font-size: 0.875rem;
    font-weight: 600;
  }

  .winner { justify-self: center; width: min(80cqw, 54cqh * var(--shape), 32rem); }
</style>
