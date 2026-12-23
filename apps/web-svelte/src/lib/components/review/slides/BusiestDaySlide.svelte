<script lang="ts">
  import { formatDayKey } from "$lib/stats/consumption-stats";
  import { spokenAmount } from "$lib/review/review-words";
  import { spread } from "$lib/review/review-slides";
  import type { SlideProps } from "$lib/review/review-slides";
  import ReviewArt from "../ReviewArt.svelte";
  import ReviewFrame from "../ReviewFrame.svelte";

  let { card, review }: SlideProps<"busiest-day"> = $props();
  const titles = $derived(card.titleIds.map((id) => review.title(id)));
  const part = (options: Intl.DateTimeFormatOptions) => formatDayKey(card.day, options);
</script>

<ReviewFrame>
  {#snippet words()}
    <p class="review-note arrive">Your fullest day</p>
    <h2 class="review-lead arrive" style:--d="80">{spokenAmount(review.measureCode, card.amount)}</h2>
    <p class="review-note arrive" style:--d="150">A usual active day had {spokenAmount(review.measureCode, card.typicalAmount)}</p>
  {/snippet}
  <div class="day">
    <time class="leaf dealt" datetime={card.day} style:--d="80" style:--tilt="-3deg">
      <span class="month">{part({ month: "long", year: review.spansYears ? "numeric" : undefined })}</span>
      <span class="number">{part({ day: "numeric" })}</span>
      <span class="weekday">{part({ weekday: "long" })}</span>
    </time>
    <div class="covers" style:--widths={spread(titles) ** 2}>
      {#each titles as title, index (title.id)}
        <span class="dealt" style:--d={260 + index * 100} style:--tilt="{[4, -3, 2, -5][index]}deg" style:--shape={title.aspect}><ReviewArt {title} /></span>
      {/each}
    </div>
  </div>
</ReviewFrame>

<style>
  .day { display: grid; justify-items: center; }

  .leaf {
    display: grid;
    justify-items: center;
    width: min(66cqw, 38cqh, 22rem);
    overflow: hidden;
    border-radius: var(--radius-lg);
    background: var(--paper-grain) 0 0 / 256px var(--color-text-primary);
    box-shadow: var(--shadow-elevated);
    color: var(--color-accent-950);
    font-family: var(--font-heading);
    font-weight: 700;
  }

  .month { width: 100%; padding: 0.7rem; background: var(--paper-grain) 0 0 / 256px var(--entity-accent); font-size: clamp(1rem, 4.4cqmin, 1.6rem); text-align: center; }
  .number { padding-block: 0.08em 0.04em; font-size: clamp(6rem, 36cqmin, 15rem); font-weight: 780; line-height: 0.95; letter-spacing: -0.07em; }
  .weekday { padding-bottom: 1rem; font-size: clamp(1rem, 4.4cqmin, 1.6rem); }
  .covers { display: flex; align-items: end; justify-content: center; gap: 0.75rem; margin-top: 1rem; }
  .covers > span { position: relative; width: calc(var(--shape) * min(15cqh, 12rem, 74cqw / var(--widths))); }

  @container stage (min-width: 48rem) and (min-aspect-ratio: 1 / 1) {
    .covers > span { width: calc(var(--shape) * min(18cqh, 40cqw / var(--widths))); }
  }
</style>
