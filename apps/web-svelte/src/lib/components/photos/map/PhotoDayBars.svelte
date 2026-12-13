<script lang="ts">
  import type { DayRange, PhotoMapDay } from "$lib/api/photo-map";
  import { elementSize } from "$lib/hooks/element-size.svelte";
  import { barLabels, dayBars, portionOf, shownYears, type DayBar } from "$lib/photos/photo-places";

  /** How many photos were taken when, as bars. Drawing over them chooses their days. */
  interface Props {
    chosen: DayRange | null;
    /** Days with photos, oldest first. */
    days: PhotoMapDay[];
    onChoose: (days: DayRange) => void;
  }

  let { chosen, days, onChoose }: Props = $props();

  const BAR_WIDTH = 9;
  const LABEL_WIDTH = 34;
  const size = elementSize();

  let drawn = $state<{ start: number; end: number } | null>(null);

  const years = $derived(shownYears(days, chosen));
  const bars = $derived(years && size.width > 0 ? dayBars(days, years, Math.floor(size.width / BAR_WIDTH)) : []);
  const most = $derived(Math.max(1, ...bars.map(({ count }) => count)));
  const labels = $derived.by(() => {
    if (!years) return [];
    const all = barLabels(years);
    const step = Math.max(1, Math.ceil((all.length * LABEL_WIDTH) / Math.max(1, size.width)));
    return all.filter((_, index) => index % step === 0);
  });
  const window = $derived.by(() => {
    if (!years) return null;
    const range = drawn ? { from: bars[drawn.start].days.from, to: bars[drawn.end].days.to } : chosen;
    return range && { range, ...portionOf(range, years) };
  });

  /** Makes a single photo visible beside hundreds. */
  const heightOf = ({ count }: DayBar) => (count === 0 ? 0 : 12 + 88 * Math.sqrt(count / most));

  function barAt(event: PointerEvent): number {
    const { left, width } = (event.currentTarget as HTMLElement).getBoundingClientRect();
    return Math.min(bars.length - 1, Math.max(0, Math.floor(((event.clientX - left) / width) * bars.length)));
  }

  let first = 0;

  function startDrawing(event: PointerEvent) {
    if (bars.length === 0 || event.button !== 0) return;
    (event.currentTarget as HTMLElement).setPointerCapture(event.pointerId);
    first = barAt(event);
    drawn = { start: first, end: first };
  }

  function keepDrawing(event: PointerEvent) {
    if (!drawn) return;
    const at = barAt(event);
    drawn = { start: Math.min(first, at), end: Math.max(first, at) };
  }

  function finishDrawing() {
    const range = window?.range;
    if (!drawn || !range) return;
    drawn = null;
    onChoose(range);
  }
</script>

<!-- The dates can also be typed, so the bars are a shortcut that needs no description of its own. -->
<div class="day-bars" aria-hidden="true">
  <div
    class="bars"
    role="presentation"
    use:size.attach
    onpointerdown={startDrawing}
    onpointermove={keepDrawing}
    onpointerup={finishDrawing}
    onpointercancel={() => (drawn = null)}
  >
    {#each bars as bar (bar.days.from)}
      <span
        class:is-chosen={window && bar.days.to >= window.range.from && bar.days.from <= window.range.to}
        style:height={`${heightOf(bar)}%`}
      ></span>
    {/each}
    {#if window}
      <span class="window" style:left={`${window.start * 100}%`} style:width={`${(window.end - window.start) * 100}%`}></span>
    {/if}
  </div>
  <div class="labels">
    {#each labels as { label, start } (start)}
      <span style:left={`${start * 100}%`}>{label}</span>
    {/each}
  </div>
</div>

<style>
  .day-bars {
    display: grid;
    gap: 0.4rem;
    user-select: none;
  }

  .bars {
    position: relative;
    display: flex;
    align-items: flex-end;
    gap: 2px;
    height: 2.6rem;
    cursor: crosshair;
    touch-action: none;
  }

  .bars > span {
    flex: 1 1 0;
    min-width: 0;
    border-radius: 2px;
    background: var(--color-accent-700);
  }

  .bars > .is-chosen {
    background: color-mix(in srgb, var(--entity-accent) 70%, #fff);
  }

  .bars > .window {
    position: absolute;
    inset-block: -3px;
    min-width: 8px;
    border: 2px solid var(--color-accent-300);
    border-radius: var(--radius-xs, 4px);
    background: none;
    pointer-events: none;
  }

  .labels {
    position: relative;
    height: 0.7rem;
    overflow: hidden;
    color: var(--color-text-muted);
    font: 400 11px/1 var(--font-mono);
  }

  .labels span {
    position: absolute;
    top: 0;
  }
</style>
