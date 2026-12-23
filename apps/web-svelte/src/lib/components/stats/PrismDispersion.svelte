<script lang="ts">
  import { ToggleButton, cn } from "@prismedia/ui-svelte";
  import { entityKindIcon } from "$lib/entities/entity-kind-icons";
  import {
    formatActiveDuration,
    type ConsumptionDispersionBand,
  } from "$lib/stats/consumption-stats";

  /** Time spent per kind, as one stack of papers cut along the mark's first ray. */
  interface Props {
    bands: ConsumptionDispersionBand[];
    /** Family currently narrowing the page, kept bright while the rest step back. */
    activeKind?: string | null;
    /** Called with the band's kind, or null when the active band is chosen again. */
    onSelect?: (kind: string | null) => void;
    class?: string;
  }

  let { bands, activeKind = null, onSelect, class: className }: Props = $props();

  let hoveredKind = $state<string | null>(null);
  const focusKind = $derived(hoveredKind ?? activeKind);

  /** Each sheet reaches from the left edge to where its family's share ends. */
  const sheets = $derived.by(() => {
    let end = 0;
    return bands.map((band, index) => {
      end += band.share;
      return { band, index, end: index === bands.length - 1 ? 1 : end };
    }).reverse();
  });

  function shareLabel(share: number): string {
    const percent = share * 100;
    if (percent > 0 && percent < 1) return "<1%";
    return `${Math.round(percent)}%`;
  }

  function select(kind: string) {
    onSelect?.(activeKind === kind ? null : kind);
  }
</script>

<div class={cn("grid gap-4", className)}>
  <!-- The stack restates the list below it, which carries the values and the controls. -->
  <div class="stack" aria-hidden="true">
    {#each sheets as sheet (sheet.band.kind)}
      <div class="sheet" class:is-quiet={focusKind !== null && focusKind !== sheet.band.kind} style:--sheet={sheet.index}>
        <div class="face" class:is-last={sheet.end === 1} style:--end={sheet.end} style:--tone={sheet.band.paper.bright}></div>
      </div>
    {/each}
  </div>

  <ul class="legend">
    {#each bands as band (band.kind)}
      {@const Icon = entityKindIcon(band.kind)}
      <li>
        <ToggleButton variant="default"
          class="legend-row"
          style={band.paper.style}
          bind:pressed={() => activeKind === band.kind, () => select(band.kind)}
          onpointerenter={() => (hoveredKind = band.kind)}
          onpointerleave={() => (hoveredKind = null)}
          onfocus={() => (hoveredKind = band.kind)}
          onblur={() => (hoveredKind = null)}
        >
          <Icon class="size-5 shrink-0" color="var(--entity-accent)" aria-hidden="true" />
          <span class="legend-text">
            <span class="legend-label">{band.label}<strong>{shareLabel(band.share)}</strong></span>
            <span class="legend-detail">
              {band.accessedCount.toLocaleString()} opened · {formatActiveDuration(band.activeSeconds)}
            </span>
          </span>
        </ToggleButton>
      </li>
    {/each}
  </ul>
</div>

<style>
  .stack {
    position: relative;
    height: clamp(5.5rem, 13vw, 8.5rem);
    overflow: hidden;
    border-radius: var(--radius-lg);
    box-shadow: var(--shadow-card);
  }

  .sheet {
    position: absolute;
    inset: 0;
    filter: var(--shadow-cut);
    transition: filter var(--duration-normal) var(--ease-default);
    animation: slide-out 520ms var(--ease-enter) backwards;
    animation-delay: calc(var(--sheet) * 45ms);
  }

  .sheet.is-quiet { filter: var(--shadow-cut) brightness(0.45) saturate(0.7); }

  /* Every edge has the same slope, so the widths between edges stay true to the shares. */
  .face {
    --edge: calc(var(--end) * 100%);
    position: absolute;
    inset: 0;
    background: var(--paper-grain) 0 0 / 256px var(--tone);
    clip-path: polygon(0 0, calc(var(--edge) + 1.3rem) 0, calc(var(--edge) - 1.3rem) 100%, 0 100%);
  }
  .face.is-last { clip-path: none; }

  @keyframes slide-out { from { translate: calc(-6rem - var(--sheet) * 2rem) 0; opacity: 0; } }

  .legend { display: grid; grid-template-columns: repeat(auto-fill, minmax(min(100%, 13.5rem), 1fr)); gap: 0.35rem; min-width: 0; margin: 0; padding: 0; list-style: none; }
  .legend :global(.legend-row) { justify-content: flex-start; gap: 0.75rem; width: 100%; height: auto; padding: 0.55rem 0.75rem; text-align: left; }
  .legend-text { display: grid; flex: 1; min-width: 0; }
  .legend-label { display: flex; justify-content: space-between; gap: 0.5rem; color: var(--color-text-primary); font-size: var(--text-control); font-weight: 600; }
  .legend-label strong { font-weight: 600; }
  .legend-detail { overflow: hidden; color: var(--color-text-muted); font-size: var(--text-caption); font-weight: 500; text-overflow: ellipsis; white-space: nowrap; }
</style>
