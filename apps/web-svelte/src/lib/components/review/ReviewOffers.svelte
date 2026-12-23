<script lang="ts">
  import { Play } from "@lucide/svelte";
  import { PaperCut } from "@prismedia/ui-svelte";
  import { fetchActivityReviewYears, type ReviewYears } from "$lib/api/activity-review";
  import { reviewHref } from "$lib/review/review-window";

  /** The review of the year while it is in season, and the earlier years that have something to tell. */
  let { hideNsfw }: { hideNsfw: boolean } = $props();
  let years = $state.raw<ReviewYears | null>(null);

  $effect(() => {
    const controller = new AbortController();
    // The statistics below stand on their own, so a failed offer is simply not made.
    fetchActivityReviewYears(hideNsfw, controller.signal).then((found) => (years = found), () => {});
    return () => controller.abort();
  });
</script>

{#if years?.promoted != null}
  <a class="promoted" href={reviewHref({ year: years.promoted })}>
    <PaperCut spectrum at="min(58%, 30rem)" />
    <span class="year">{years.promoted}</span>
    <span class="name">Year in review</span>
    <span class="play" aria-hidden="true"><Play fill="currentColor" /></span>
  </a>
{/if}
{#if years?.earlier.length}
  <section aria-labelledby="earlier-reviews">
    <h2 id="earlier-reviews">Earlier years</h2>
    <ul>
      {#each years.earlier as year (year)}
        <li><a class="earlier" href={reviewHref({ year })} aria-label="{year} in review"><PaperCut spectrum at="calc(100% - 3.5rem)" /><span>{year}</span></a></li>
      {/each}
    </ul>
  </section>
{/if}

<style>
  a {
    position: relative;
    display: grid;
    overflow: hidden;
    color: var(--color-text-primary);
    transition: translate var(--duration-normal) var(--ease-default), box-shadow var(--duration-normal) var(--ease-default);
  }

  a:hover { translate: 0 -2px; box-shadow: var(--shadow-elevated); }
  a:active { translate: 0 0; }
  a:focus-visible { outline: 2px solid var(--color-text-primary); outline-offset: 3px; }
  a > :global(:not(.paper-cut)) { position: relative; }

  .promoted {
    grid-template: auto auto / minmax(0, 1fr) auto;
    align-items: center;
    padding: 1.1rem 1.25rem 1.2rem;
    border-radius: var(--radius-lg);
    box-shadow: var(--shadow-panel);
  }

  .year { font: 780 clamp(3.4rem, 15vw, 5.5rem) / 0.9 var(--font-heading); letter-spacing: -0.07em; }
  .name { grid-area: 2 / 1; margin-top: 0.45rem; font: 650 1.15rem / 1.1 var(--font-heading); letter-spacing: -0.03em; }

  .play {
    grid-area: 1 / 2 / span 2;
    display: grid;
    place-items: center;
    width: 3.25rem;
    aspect-ratio: 1;
    border-radius: 50%;
    background: var(--color-text-primary);
    box-shadow: var(--shadow-elevated);
    color: var(--color-accent-950);
  }

  .play :global(svg) { width: 1.3rem; height: 1.3rem; translate: 1px 0; }

  h2 { margin-bottom: 0.5rem; font: 600 0.875rem / 1.3 var(--font-heading); letter-spacing: -0.01em; }
  ul { display: grid; grid-template-columns: repeat(auto-fill, minmax(8.5rem, 1fr)); gap: 0.5rem; }

  .earlier {
    padding: 0.6rem 0.6rem 0.6rem 0.9rem;
    border-radius: var(--radius-md);
    box-shadow: var(--shadow-card);
    font: 700 1.25rem / 1.2 var(--font-heading);
    letter-spacing: -0.04em;
  }
</style>
