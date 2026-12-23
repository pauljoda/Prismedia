<script lang="ts">
  import { cn } from "../lib/utils";

  /**
   * Sheets of one kind's paper, cut along the mark's rays. Fills its positioned parent and sits behind
   * the content laid over it. The papers come from `--entity-accent`, `--entity-mid` and `--entity-deep`.
   */
  interface Props {
    /** Where the title sheet's edge meets the bottom, as a CSS length from the left. */
    at?: string;
    /** How many sheets show, the title sheet included. */
    sheets?: 2 | 3 | 4;
    /** For pages that belong to no single kind: a neutral title sheet over the mark's own papers. */
    spectrum?: boolean;
    class?: string;
  }

  let { at = "50%", sheets = 3, spectrum = false, class: className }: Props = $props();

  /** Slope of each ray off vertical: 18.1, 26.6, 35 and 43.3 degrees, then on in the same steps. */
  const RAYS = [0.3268, 0.5008, 0.7002, 0.9424, 1.26, 1.72];
  const TONES = [
    "var(--entity-deep)",
    "var(--entity-accent)",
    "var(--entity-mid)",
    "color-mix(in srgb, var(--entity-mid) 55%, var(--entity-deep))",
  ];
  const SPECTRUM = [
    "var(--color-surface-2)",
    "var(--color-paper-coral)",
    "var(--color-paper-butter)",
    "var(--color-paper-green)",
    "var(--color-paper-sky)",
    "var(--color-paper-violet)",
  ];
  const tones = $derived(spectrum ? SPECTRUM : TONES.slice(0, sheets));
  const stack = $derived(tones.map((_, index) => tones.length - 1 - index));
</script>

<div class={cn("paper-cut", className)} style:--at={at} aria-hidden="true">
  {#each stack as sheet (sheet)}
    <div class="sheet" style:--ray={RAYS[sheet]} style:--sheet={sheet} style:--tone={tones[sheet]}>
      <div class="face"></div>
    </div>
  {/each}
</div>

<style>
  .paper-cut {
    position: absolute;
    inset: 0;
    container-type: size;
    pointer-events: none;
  }

  .sheet {
    position: absolute;
    inset: 0;
    filter: var(--shadow-cut);
    animation: slide-sheet var(--duration-slow) var(--ease-enter) backwards;
    animation-delay: calc(var(--sheet) * 60ms);
  }

  .face {
    --start: calc(var(--at) - 15px);
    --foot: calc(var(--start) + 46px * var(--ray));
    position: absolute;
    inset: 0;
    background: var(--paper-grain) 0 0 / 256px var(--tone);
    clip-path: polygon(0 0, calc(var(--foot) + 100cqh * var(--ray)) 0, var(--foot) 100%, 0 100%);
  }

  /* Each sheet starts tucked under the one above it, so only its edge appears to slide out. */
  @keyframes slide-sheet {
    from {
      translate: calc(-40px - var(--sheet) * 26px) 0;
      opacity: 0;
    }
  }
</style>
