<script lang="ts">
  import { ENTITY_KIND } from "$lib/api/generated/codes";
  import { kindNoun, spokenAmount } from "$lib/review/review-words";
  import type { SlideProps } from "$lib/review/review-slides";
  import ReviewArt from "../ReviewArt.svelte";
  import ReviewFrame from "../ReviewFrame.svelte";

  let { card, review }: SlideProps<"ranking"> = $props();
  const entries = $derived(card.entries.map((entry) => ({ ...entry, title: review.title(entry.titleId) })));
  const first = $derived(entries[0]);
  const round = $derived(card.entityKind === ENTITY_KIND.musicArtist || card.entityKind === ENTITY_KIND.bookAuthor);
</script>

<ReviewFrame>
  {#snippet words()}
    <p class="review-note arrive">Top {kindNoun(card.entityKind, 2)}, out of {card.count.toLocaleString()}</p>
    <h2 class="review-lead arrive" style:--d="80">{first.title.name}</h2>
    <p class="review-note arrive" style:--d="150">
      {[first.title.creator, spokenAmount(card.measure, first.amount, card.entityKind)].filter(Boolean).join(" · ")}
    </p>
  {/snippet}
  <div class="board">
    <div class="first dealt" style:--d="120" style:--tilt="-2deg" style:--shape={round ? 1 : first.title.aspect}><ReviewArt title={first.title} large {round} /></div>
    <ol start="2">
      {#each entries.slice(1) as entry, index (entry.titleId)}
        <li class="review-slip slide-in" style="{entry.title.paper.style}--d:{260 + index * 90};--from-x:110cqw;--share:{entry.amount / first.amount}">
          <span class="rank" aria-hidden="true">{index + 2}</span>
          <span class="thumb"><ReviewArt title={entry.title} {round} /></span>
          <span class="text">
            <b class="review-clip">{entry.title.name}</b>
            <span class="quiet review-clip">{spokenAmount(card.measure, entry.amount, card.entityKind)}</span>
            <span class="bar" aria-hidden="true"></span>
          </span>
        </li>
      {/each}
    </ol>
  </div>
</ReviewFrame>

<style>
  .board { display: grid; gap: clamp(1rem, 3cqh, 2rem); justify-items: center; }
  .first { width: min(62cqw, 30cqh * var(--shape), 22rem); }
  ol { display: grid; gap: 0.5rem; width: min(100%, 32rem); }

  li {
    display: grid;
    grid-template-columns: 1.4rem 3rem minmax(0, 1fr);
    align-items: center;
    gap: 0.6rem;
    min-height: 3.6rem;
    padding: 0.35rem 0.9rem 0.35rem 0.6rem;
  }

  .rank { font: 750 1.4rem / 1 var(--font-heading); text-align: center; color: var(--entity-accent); }
  .thumb { display: grid; place-items: center; height: 2.9rem; }
  .thumb :global(.art) { height: 100%; max-width: 100%; border-radius: var(--radius-xs); box-shadow: var(--shadow-card); }
  .thumb :global(.art.round) { border-radius: 50%; }
  .text { display: grid; gap: 0.1rem; min-width: 0; line-height: 1.2; }
  .text b { font-weight: 650; }
  .quiet { font-size: 0.8125rem; }
  .bar { width: calc(100% * var(--share)); height: 4px; margin-top: 0.2rem; border-radius: 2px; background: var(--entity-accent); }

  @container stage (min-width: 48rem) and (min-aspect-ratio: 1 / 1) {
    .board { grid-template-columns: auto minmax(0, 1fr); align-items: center; gap: 2.5rem; }
    .first { width: min(26cqw, 58cqh * var(--shape), 24rem); }
  }
</style>
