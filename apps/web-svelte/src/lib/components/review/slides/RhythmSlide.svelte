<script lang="ts">
  import { clockHour, weekdayName } from "$lib/review/review-words";
  import type { SlideProps } from "$lib/review/review-slides";
  import ReviewFrame from "../ReviewFrame.svelte";

  let { card, review, turn }: SlideProps<"rhythm"> = $props();
  const paper = $derived(review.turnPaper(turn));
  const MARKS = [0, 6, 12, 18];
</script>

<ReviewFrame>
  {#snippet words()}
    <h2 class="review-lead arrive">You most often started something around {clockHour(card.peakHour)}</h2>
    <p class="review-note arrive" style:--d="120">{weekdayName(card.peakWeekday)} was your fullest day of the week</p>
  {/snippet}
  <div class="rhythm" style={paper.style} aria-hidden="true">
    <div class="review-slip hours arrive" style:--d="60">
      {#each card.hours as days, hour (hour)}
        <span class="hour"><span class={["grow-y", hour === card.peakHour && "peak"]} style:--share={days / card.hours[card.peakHour]} style:--d={120 + hour * 30}></span></span>
      {/each}
      {#each MARKS as hour (hour)}<span class="mark" style:grid-column="{hour + 1} / span 6">{clockHour(hour)}</span>{/each}
    </div>
    <div class="review-slip week arrive" style:--d="160">
      {#each card.weekdays as amount, day (day)}
        <span class="weekday"><span class={["grow-x", day === card.peakWeekday && "peak"]} style:--share={amount / card.weekdays[card.peakWeekday]} style:--d={260 + day * 50}></span><b>{weekdayName(day)}</b></span>
      {/each}
    </div>
  </div>
</ReviewFrame>

<style>
  .rhythm { display: grid; gap: 1rem; }

  .hours {
    display: grid;
    grid-template: min(22cqh, 15rem) auto / repeat(24, minmax(0, 1fr));
    gap: 0.4rem clamp(2px, 0.5cqw, 6px);
    padding: 1rem;
  }

  .hour { display: grid; align-items: end; grid-row: 1; }
  .hour > span { height: calc(100% * var(--share)); min-height: 3px; border-radius: 2px; background: var(--entity-mid); }
  .hour > .peak, .weekday > .peak { background: var(--paper-grain) 0 0 / 256px var(--entity-accent); }
  .mark { grid-row: 2; font-size: 0.75rem; color: var(--color-text-muted); }
  .week { display: grid; gap: 0.35rem; padding: 1rem; }

  .weekday { position: relative; display: grid; align-items: center; height: clamp(1.5rem, 3.4cqh, 2.2rem); }
  .weekday > span { grid-area: 1 / 1; width: calc(100% * var(--share)); min-width: 3px; height: 100%; border-radius: var(--radius-xs); background: var(--entity-mid); }
  .weekday > b { grid-area: 1 / 1; position: relative; padding-inline: 0.6rem; font-size: 0.875rem; font-weight: 600; }
  .weekday > .peak + b { color: var(--color-accent-950); font-weight: 700; }
</style>
