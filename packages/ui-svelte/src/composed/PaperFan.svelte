<script lang="ts">
  import { cn } from "../lib/utils";

  /**
   * Stands in for missing artwork: the mark's fan in the kind's own papers, rising from behind a title
   * sheet. The same title always gets the same fan.
   */
  interface Props {
    title?: string;
    class?: string;
  }

  let { title = "", class: className }: Props = $props();

  const RAYS = [0.3268, 0.5008, 0.7002, 0.9424];
  const DEEP = "var(--entity-deep)";
  const BRIGHT = "var(--entity-accent)";
  const MID = "var(--entity-mid)";
  const BETWEEN = "color-mix(in srgb, var(--entity-accent) 62%, var(--entity-deep))";
  /** Where the fan's pivot sits below the frame, and the order its papers show in. */
  const FANS = [
    { x: -6, y: 108, tones: [DEEP, MID, BRIGHT, BETWEEN] },
    { x: 8, y: 112, tones: [DEEP, BRIGHT, BETWEEN, MID] },
    { x: -20, y: 116, tones: [DEEP, MID, BRIGHT, BETWEEN] },
    { x: -2, y: 124, tones: [DEEP, BRIGHT, BETWEEN, MID] },
  ];

  const fan = $derived(FANS[[...title].reduce((sum, letter) => sum + letter.charCodeAt(0), 0) % FANS.length]);
  const sheets = $derived(
    RAYS.map((ray, index) => ({
      tone: fan.tones[index],
      path: `M-60 -60H${fan.x + (fan.y + 60) * ray}L${fan.x - 60 * ray} ${fan.y + 60}H-60Z`,
    })).reverse(),
  );
</script>

<span class={cn("paper-fan", className)} aria-hidden="true">
  <svg viewBox="0 0 100 100" preserveAspectRatio="xMinYMax slice">
    {#each sheets as sheet, index (index)}
      <path d={sheet.path} fill={sheet.tone} style:--sheet={index} />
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
    transform-origin: 0 110%;
    animation: open-fan var(--duration-slow) var(--ease-enter) backwards;
    animation-delay: calc(120ms - var(--sheet) * 30ms);
  }

  @keyframes open-fan {
    from { transform: rotate(-9deg); }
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
