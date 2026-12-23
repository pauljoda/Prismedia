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
  /** The last tone lies under every sheet and reaches the far edge. */
  const sheets = $derived(paperRays(tones.length - 1).map((ray, index) => ({ ...ray, tone: tones[index] })).reverse());
</script>

<div class={cn("paper-cut", className)} style:--at={at} style:--steps={sheets.length} style:--rest={tones.at(-1)} aria-hidden="true">
  {#each sheets as sheet (sheet.foot)}
    <div class="sheet" style:--ray={sheet.slope} style:--foot-at={sheet.foot} style:--tone={sheet.tone}>
      <div class="face"></div>
    </div>
  {/each}
</div>

<style>
  .paper-cut {
    position: absolute;
    inset: 0;
    overflow: hidden;
    container-type: size;
    background: var(--paper-grain) 0 0 / 256px var(--rest);
    pointer-events: none;
  }

  .sheet {
    position: absolute;
    inset: 0;
    filter: var(--shadow-cut);
  }

  .face {
    --spread: max(100cqw - var(--at), 1.5rem * var(--steps));
    --foot: calc(var(--at) + var(--spread) * var(--foot-at) * 0.92);
    position: absolute;
    inset: 0;
    background: var(--paper-grain) 0 0 / 256px var(--tone);
    clip-path: polygon(0 0, calc(var(--foot) + 100cqh * var(--ray)) 0, var(--foot) 100%, 0 100%);
  }
</style>
