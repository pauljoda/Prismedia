<script lang="ts">
  import { paperRays, paperTone } from "@prismedia/ui-svelte";
  import type { ReviewLook } from "$lib/review/review-slides";

  /**
   * The paper a slide is told on. Every sheet sweeps in from the left behind its own cut edge, the farthest
   * first, until the title sheet lands on top. Laid still, it is the shared paper cut filling a whole screen.
   */
  let { look, papers }: { look: ReviewLook; papers: readonly string[] } = $props();

  const tones = $derived(
    look.paper
      ? [look.bright ? "var(--entity-accent)" : "var(--entity-deep)", ...paperRays(5).map((ray) => paperTone(look.bright ? 0.85 * ray.brightness : ray.brightness))]
      : ["var(--color-surface-1)", ...papers],
  );
  const edges = $derived(paperRays(Math.max(2, tones.length - 1)));
  /** Back to front; the last tone fills the room behind every edge. */
  const sheets = $derived(tones.map((tone, index) => ({
    tone,
    foot: index === tones.length - 1 ? 1.6 : edges[index].foot,
    slope: edges[Math.min(index, edges.length - 1)].slope,
  })).reverse());
</script>

<div class="sheets" class:open={look.open} aria-hidden="true">
  {#each sheets as sheet, index (index)}
    <div class="sheet" style:--order={index} style:--foot-at={sheet.foot} style:--ray={sheet.slope}>
      <div class="face" style:--tone={sheet.tone}></div>
    </div>
  {/each}
</div>

<style>
  .sheets {
    /* Far enough right that words on the title sheet never reach the first ray. */
    --at: 56cqw;
    position: absolute;
    inset: 0;
    overflow: hidden;
    pointer-events: none;
  }

  
  @container stage (min-width: 48rem) and (min-aspect-ratio: 1 / 1) {
    .sheets { --at: 44cqw; }
    .open { --at: 52cqw; }
  }

  .sheet {
    position: absolute;
    inset: 0;
    filter: var(--shadow-cut);
    will-change: transform;
    animation: sweep 720ms var(--ease-enter) calc(var(--order) * 55ms) backwards;
  }

  .face {
    --foot: calc(var(--at) + max(100cqw - var(--at), 9rem) * var(--foot-at) * 0.92);
    position: absolute;
    inset: 0 auto 0 0;
    width: calc(180cqw + 140cqh);
    background: var(--paper-grain) 0 0 / 256px var(--tone);
    clip-path: polygon(0 0, calc(var(--foot) + 100cqh * var(--ray)) 0, var(--foot) 100%, 0 100%);
  }

  :global([data-review-still]) .sheet { animation: none; }

  @keyframes sweep { from { transform: translateX(calc(-100cqw - 90cqh)); } }
</style>
