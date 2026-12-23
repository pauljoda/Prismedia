<script lang="ts">
  import { percent, spokenAmount, spokenRange } from "$lib/review/review-words";
  import type { SlideProps } from "$lib/review/review-slides";
  import ReviewFrame from "../ReviewFrame.svelte";

  let { card, review, turn }: SlideProps<"comparison"> = $props();
  const papers = $derived([review.turnPaper(turn + 1), review.turnPaper(turn + 2)]);
  const change = $derived(card.amount / card.previousAmount - 1);
  const most = $derived(Math.max(card.amount, card.previousAmount));
  const before = $derived(spokenRange(card.previousFirstDay, card.previousLastDay));
  const sides = $derived([
    { name: before, amount: card.previousAmount },
    { name: review.label, amount: card.amount },
  ]);
</script>

<ReviewFrame>
  {#snippet words()}
    {#if Math.abs(change) < 0.02}
      <h2 class="review-lead arrive">Nearly the same as before</h2>
    {:else}
      <h2 class="arrive"><span class="review-figure">{percent(Math.abs(change))}</span> <span class="review-unit">{change > 0 ? "more" : "less"} than before</span></h2>
    {/if}
    <p class="review-note arrive" style:--d="140">Against {before}</p>
  {/snippet}
  <div class="sides">
    {#each sides as side, index (side.name)}
      <div class="side" style={papers[index].style}>
        <span class="sheet grow-y" style:--share={side.amount / most} style:--d={120 + index * 220} aria-hidden="true"></span>
        <span class="review-slip label arrive" style:--d={300 + index * 220}><b>{spokenAmount(review.measureCode, side.amount)}</b><span class="quiet">{side.name}</span></span>
      </div>
    {/each}
  </div>
</ReviewFrame>

<style>
  .sides { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 1rem; width: min(100%, 34rem); height: min(56cqh, 34rem); margin-inline: auto; }
  .side { display: grid; grid-template-rows: minmax(0, 1fr) auto; align-items: end; justify-items: center; }
  .sheet { width: 74%; height: calc(100% * var(--share)); border-radius: var(--radius-lg) var(--radius-lg) 0 0; background: var(--paper-grain) 0 0 / 256px var(--entity-accent); box-shadow: var(--shadow-elevated); }
  .side:first-child .sheet { background-color: var(--entity-mid); }
  .label { position: relative; display: grid; gap: 0.1rem; width: 100%; padding: 0.7rem 0.8rem; text-align: center; line-height: 1.25; }
  .label b { font-weight: 650; }
  .quiet { font-size: 0.8125rem; }
</style>
