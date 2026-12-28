<script lang="ts">
  import { cn } from "../lib/utils";
  import { paperRays, paperTone } from "./paper-rays";

  /**
   * Sheets of one kind's paper, opening from a title sheet to the far edge. Fills its positioned parent and
   * sits behind the content laid over it. The papers come from `--entity-accent`, `--entity-mid` and `--entity-deep`.
   */
  interface Props {
    /** Where the title sheet's edge meets the bottom, as a CSS length from the left. */
    at?: string;
    /** For pages that belong to no single kind: a neutral title sheet over the mark's own papers. */
    spectrum?: boolean;
    class?: string;
  }

  let { at = "50%", spectrum = false, class: className }: Props = $props();

  const KIND = paperRays(8);
  const SPECTRUM = ["coral", "butter", "green", "sky", "violet"].map((paper) => `var(--color-paper-${paper})`);
  const tones = $derived(
    spectrum
      ? ["var(--color-surface-2)", ...SPECTRUM]
      : ["var(--entity-deep)", ...KIND.map((ray) => paperTone(ray.brightness))],
  );
  const edges = $derived(paperRays(tones.length - 1));
  /**
   * Each sheet starts just under the one above it and the last reaches the far edge. Sheets never lie stacked
   * under the whole title sheet: a rounded corner softens every layer separately, so bright papers there
   * would shine through as a light rim.
   */
  const sheets = $derived(tones.map((tone, index) => ({ tone, from: edges[index - 1], to: edges[index] })).reverse());
</script>

<div class={cn("paper-cut", className)} style:--at={at} style:--steps={edges.length} aria-hidden="true">
  {#each sheets as { tone, from, to } (tone)}
    <div class="sheet" style:--tone={tone}>
      <div
        class={["face", from && "tucked", !to && "last"]}
        style:--from-ray={from?.slope}
        style:--from-at={from?.foot}
        style:--to-ray={to?.slope}
        style:--to-at={to?.foot}
      ></div>
    </div>
  {/each}
</div>

<style>
  .paper-cut {
    position: absolute;
    inset: 0;
    overflow: hidden;
    container-type: size;
    pointer-events: none;
  }

  .sheet {
    position: absolute;
    inset: 0;
    filter: var(--shadow-cut);
  }

  .face {
    --spread: max(100cqw - var(--at), 1.5rem * var(--steps));
    --from-foot: 0px;
    --from-top: 0px;
    --to-foot: calc(var(--at) + var(--spread) * var(--to-at) * 0.92);
    --to-top: calc(var(--to-foot) + 100cqh * var(--to-ray));
    position: absolute;
    inset: 0;
    background: var(--paper-grain) 0 0 / 256px var(--tone);
    clip-path: polygon(var(--from-top) 0, var(--to-top) 0, var(--to-foot) 100%, var(--from-foot) 100%);
  }

  /* The overlap hides the seam and catches the shadow of the sheet above. */
  .tucked {
    --from-foot: calc(var(--at) + var(--spread) * var(--from-at) * 0.92 - 2px);
    --from-top: calc(var(--from-foot) + 100cqh * var(--from-ray));
  }

  .last {
    --to-foot: calc(100cqw + 100cqh + var(--spread) * 2);
    --to-top: calc(var(--to-foot) + 200cqh);
  }
</style>
