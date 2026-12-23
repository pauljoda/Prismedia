<script lang="ts">
  import { counted } from "$lib/review/review-words";
  import type { SlideProps } from "$lib/review/review-slides";
  import ReviewArt from "../ReviewArt.svelte";
  import ReviewFrame from "../ReviewFrame.svelte";

  let { card, review }: SlideProps<"revisited"> = $props();
  const first = $derived(card.entries[0]);
  const title = $derived(review.title(first.titleId));
  const copies = $derived(Math.min(first.finishedDays, 6));
</script>

<ReviewFrame>
  {#snippet words()}
    <p class="review-note arrive">Finished on {counted(first.finishedDays, "different day")}</p>
    <h2 class="review-lead arrive" style:--d="80">{title.name}</h2>
  {/snippet}
  <div class="again">
    <div class="echo" style:--shape={title.aspect} style:--copies={copies}>
      {#each { length: copies } as _, index (index)}
        <span class="dealt" style:--n={copies - 1 - index} style:--d={index * 160} style:--tilt="{(index - copies + 1) * -3}deg"><ReviewArt {title} large /></span>
      {/each}
    </div>
    {#if card.entries.length > 1}
      <ul>
        {#each card.entries.slice(1) as entry, index (entry.titleId)}
          {@const other = review.title(entry.titleId)}
          <li class="review-slip arrive" style:--d={420 + index * 80}>
            <span class="thumb"><ReviewArt title={other} /></span>
            <b class="review-clip">{other.name}</b>
            <span class="quiet">{counted(entry.finishedDays, "day")}</span>
          </li>
        {/each}
      </ul>
    {/if}
  </div>
</ReviewFrame>

<style>
  .again { display: grid; gap: clamp(1.25rem, 4cqh, 2.5rem); justify-items: center; }

  .echo {
    --w: min(46cqw, 34cqh * var(--shape), 20rem);
    --step: calc(var(--w) * 0.09);
    display: grid;
    width: var(--w);
    margin-right: calc(var(--step) * (var(--copies) - 1));
  }

  .echo > span { grid-area: 1 / 1; transform: translateX(calc(var(--step) * var(--n))); transform-origin: 50% 100%; }
  ul { display: grid; gap: 0.5rem; width: min(100%, 30rem); }
  li { display: grid; grid-template-columns: 2.6rem minmax(0, 1fr) auto; align-items: center; gap: 0.75rem; padding: 0.45rem 0.9rem 0.45rem 0.5rem; }
  .thumb { display: grid; place-items: center; height: 2.6rem; }
  .thumb :global(.art) { height: 100%; max-width: 100%; border-radius: var(--radius-xs); }
  b { font-weight: 650; }
  .quiet { font-size: 0.875rem; }
</style>
