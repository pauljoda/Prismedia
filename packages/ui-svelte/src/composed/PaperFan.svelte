<script lang="ts">
  import { cn } from "../lib/utils";
  import { paperRays, paperTone } from "./paper-rays";

  /**
   * Stands in for missing artwork: sheets of the kind's own paper fanned across the whole cover, rising
   * from behind a title sheet. The same title always gets the same fan.
   */
  interface Props {
    title?: string;
    class?: string;
  }

  let { title = "", class: className }: Props = $props();

  const RAYS = paperRays(8);
  /** Where the first edge meets the bottom, left of the frame, in hundredths of its width. */
  const STARTS = [-24, -18, -12, -6];
  const END = 92;

  const start = $derived(STARTS[[...title].reduce((sum, letter) => sum + letter.charCodeAt(0), 0) % STARTS.length]);
  /** Each sheet lies left of its edge and shows the tone of the gap before it; the first is the deep one. */
  const sheets = $derived(
    RAYS.map(({ foot, slope }, index) => {
      const x = start + (END - start) * foot;
      return {
        tone: index === 0 ? "var(--entity-deep)" : paperTone(RAYS[index - 1].brightness),
        path: `M-60 -60H${x + 160 * slope}L${x - 60 * slope} 160H-60Z`,
      };
    }).reverse(),
  );
</script>

<span class={cn("paper-fan", className)} aria-hidden="true">
  <svg viewBox="0 0 100 100" preserveAspectRatio="xMinYMax slice">
    {#each sheets as sheet, index (index)}
      <path d={sheet.path} fill={sheet.tone} />
    {/each}
  </svg>
  <span class="grain"></span>
  {#if title}<span class="title" data-title={title}></span>{/if}
</span>

<style>
  .paper-fan {
    position: absolute;
    inset: 0;
    overflow: hidden;
    container-type: inline-size;
    border-radius: inherit;
    background: color-mix(in srgb, var(--entity-deep) 80%, #000);
  }

  svg,
  .grain {
    position: absolute;
    inset: 0;
    width: 100%;
    height: 100%;
  }

  .grain {
    background: var(--paper-grain) 0 0 / 256px;
  }

  path {
    filter: drop-shadow(1px 1.4px 1.6px rgb(0 0 0 / 0.42));
  }

  .title {
    position: absolute;
    inset: auto 0 0;
    display: -webkit-box;
    overflow: hidden;
    padding: 0.6em 0.65em 0.7em;
    -webkit-box-orient: vertical;
    -webkit-line-clamp: 3;
    line-clamp: 3;
    background: var(--paper-grain) 0 0 / 256px var(--entity-deep);
    box-shadow: 0 -2px 5px rgb(0 0 0 / 0.34), 0 -6px 14px rgb(0 0 0 / 0.24);
    color: var(--color-text-primary);
    font: 600 clamp(0.85rem, 9.5cqi, 1.5rem) / 1.12 var(--font-heading);
    letter-spacing: -0.025em;
    overflow-wrap: anywhere;
  }

  /* Drawn rather than written: the caption beside the cover already holds the words. */
  .title::before { content: attr(data-title); }

  @container (max-width: 6rem) {
    .title { display: none; }
  }
</style>
