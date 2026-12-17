<script lang="ts">
  import { ArrowUpDown } from "@lucide/svelte";
  import { formatPhotoMonth } from "$lib/photos/photo-dates";
  import {
    offsetAtTrackPosition,
    photoDensity,
    trackPositionAt,
    type PhotoMark,
    type PhotoTrackPage,
  } from "$lib/photos/photo-layout";
  import type { PhotoScroll } from "$lib/photos/photo-scroll.svelte";

  /**
   * Moves through the whole timeline by month. Every month with photos has the same share of the track, and
   * its color shows how many photos it has. The track keeps its place and height however far the page is
   * scrolled, so nothing shifts under the pointer. Phones show it only while the photos are in view.
   */
  interface Props {
    compact: boolean;
    /** Height of the part of the page that the track moves through. */
    contentHeight: number;
    marks: readonly PhotoMark[];
    scroll: PhotoScroll;
    /** Height of the bars that cover the top of the scrolling area. */
    top: number;
  }

  let { compact, contentHeight, marks, scroll, top }: Props = $props();

  const HANDLE_HEIGHT = 44;
  const LABEL_HEIGHT = 22;
  const LABEL_SPACING = 18;
  /** Months with less of the track than this are jumped to as a whole. */
  const SNAP_HEIGHT = 12;
  const MOVING_MS = 1200;
  /** Density with the plain accent color. Below it the color fades into the page, above it the color gets lighter. */
  const ACCENT_DENSITY = 0.6;

  let rail = $state<HTMLElement>();
  let height = $state(0);
  let dragging = $state(false);
  let moving = $state(false);
  let hovered = $state<number | null>(null);
  let grabOffset = 0;
  // The spot picked here. It can differ from the first month on screen: the photos move by whole months, and
  // calendars share rows. It holds until the page is scrolled some other way.
  let picked = $state.raw<{ position: number; top: number } | null>(null);

  const page = $derived<PhotoTrackPage>({ marks, height: contentHeight, viewport: scroll.height });
  const scrollable = $derived(marks.length > 1 && contentHeight > scroll.height);
  // The middle of the phone handle runs along the track, so the track ends half a handle early.
  const inset = $derived(compact ? HANDLE_HEIGHT / 2 : 0);
  const length = $derived(Math.max(1, height - inset * 2));
  const position = $derived(
    picked && (dragging || Math.abs(picked.top - scroll.top) < 2)
      ? picked.position
      : trackPositionAt(page, Math.max(0, scroll.top)),
  );
  const index = $derived(monthAt(position));
  const place = $derived(placeOf(position));
  const shown = $derived(!compact || dragging || scroll.top >= 0);
  // Each month has its color in the middle of its share, and colors blend from one month to the next.
  const heat = $derived(`linear-gradient(to bottom, ${photoDensity(marks)
    .map((density, markIndex) => `${heatColor(density)} ${(((markIndex + 0.5) / marks.length) * 100).toFixed(2)}%`)
    .join(", ")})`);

  const years = $derived.by(() => {
    const labels: { year: string; top: number }[] = [];
    let lastYear: string | null = null;
    for (const [markIndex, mark] of marks.entries()) {
      const year = mark.month?.slice(0, 4) ?? null;
      if (!year || year === lastYear) continue;
      lastYear = year;
      const labelTop = placeOf(markIndex);
      if (labels.length > 0 && labelTop - labels[labels.length - 1].top < LABEL_SPACING) continue;
      labels.push({ year, top: labelTop });
    }
    return labels;
  });

  // The phone handle names the month while the page moves, then shrinks so it covers less of the photos.
  $effect(() => {
    if (scroll.top <= 0) {
      moving = false;
      return;
    }
    moving = true;
    const timer = window.setTimeout(() => (moving = false), MOVING_MS);
    return () => window.clearTimeout(timer);
  });

  function heatColor(density: number): string {
    if (density < ACCENT_DENSITY) {
      const accent = 8 + (density / ACCENT_DENSITY) * 92;
      return `color-mix(in oklab, var(--entity-accent) ${accent.toFixed(1)}%, var(--color-surface-2))`;
    }
    const white = ((density - ACCENT_DENSITY) / (1 - ACCENT_DENSITY)) * 45;
    return `color-mix(in oklab, white ${white.toFixed(1)}%, var(--entity-accent))`;
  }

  function monthAt(value: number): number {
    return Math.min(marks.length - 1, Math.max(0, Math.floor(value)));
  }

  /** Distance of a position from the top of the rail. */
  function placeOf(value: number): number {
    return inset + (value / marks.length) * length;
  }

  function monthName(markIndex: number): string {
    return formatPhotoMonth(marks[markIndex]?.month ?? null, "short");
  }

  /** A toolbar jump goes directly to the month's first row, even when months share the last screen. */
  export function jumpToMonth(month: number) {
    const mark = marks[month];
    if (!mark) return;
    scroll.scrollTo(mark.top);
    picked = { position: month, top: scroll.top };
  }

  function moveTo(next: number) {
    const target = Math.min(marks.length, Math.max(0, next));
    if (target === 0) scroll.scrollToStart();
    else scroll.scrollTo(offsetAtTrackPosition(page, length / marks.length < SNAP_HEIGHT ? monthAt(target) : target));
    picked = { position: target, top: scroll.top };
  }

  function positionAt(event: PointerEvent): number {
    const offset = event.clientY - (rail?.getBoundingClientRect().top ?? 0) - grabOffset - inset;
    return (offset / length) * marks.length;
  }

  function handlePointerDown(event: PointerEvent) {
    if (event.button !== 0 || !rail) return;
    (event.currentTarget as HTMLElement).setPointerCapture(event.pointerId);
    dragging = true;
    hovered = null;
    grabOffset = compact ? event.clientY - rail.getBoundingClientRect().top - place : 0;
    if (!compact) moveTo(positionAt(event));
  }

  function handlePointerMove(event: PointerEvent) {
    if (dragging) moveTo(positionAt(event));
    else if (event.pointerType === "mouse" && !compact) hovered = monthAt(positionAt(event));
  }

  function handleKeydown(event: KeyboardEvent) {
    const next = stepFor(event.key);
    if (next === null) return;
    event.preventDefault();
    moveTo(next);
  }

  function stepFor(key: string): number | null {
    switch (key) {
      case "ArrowDown":
      case "ArrowRight":
        return Math.min(marks.length - 1, index + 1);
      case "ArrowUp":
      case "ArrowLeft":
        return index - 1;
      case "PageDown":
        return Math.min(marks.length - 1, index + 12);
      case "PageUp":
        return index - 12;
      case "Home":
        return 0;
      case "End":
        return marks.length;
      default:
        return null;
    }
  }
</script>

<div
  class="scrubber"
  class:is-compact={compact}
  class:is-dragging={dragging}
  class:is-hidden={!shown}
  style:--track-top={compact ? `${top}px` : undefined}
>
  {#if scrollable}
    <div bind:this={rail} bind:clientHeight={height} class="scrubber-rail">
      <div class="scrubber-heat" style:inset-block={`${inset}px`} style:background-image={heat}></div>
      {#if !compact || dragging}
        {#each years as { year, top: yearTop } (year)}
          <span class="scrubber-year" style:top={`${yearTop}px`}>{year}</span>
        {/each}
      {/if}
      <div
        class="scrubber-control"
        role="slider"
        tabindex="0"
        aria-label="Month"
        aria-orientation="vertical"
        aria-valuemin={0}
        aria-valuemax={marks.length - 1}
        aria-valuenow={index}
        aria-valuetext={monthName(index)}
        style:top={compact ? `${place - inset}px` : "0"}
        style:height={compact ? `${HANDLE_HEIGHT}px` : "100%"}
        onpointerdown={handlePointerDown}
        onpointermove={handlePointerMove}
        onpointerleave={() => (hovered = null)}
        onpointerup={() => (dragging = false)}
        onpointercancel={() => (dragging = false)}
        onkeydown={handleKeydown}
      >
        {#if compact}
          {#if moving || dragging}<span>{monthName(index)}</span>{/if}
          <ArrowUpDown class="size-3.5 text-text-muted" aria-hidden="true" />
        {:else}
          <span class="scrubber-line" style:top={`${place}px`}></span>
          {@render label(index, place, dragging)}
          {#if hovered !== null && hovered !== index}{@render label(hovered, placeOf(hovered + 0.5), true)}{/if}
        {/if}
      </div>
    </div>
  {/if}
</div>

{#snippet label(markIndex: number, labelPlace: number, counted: boolean)}
  <span
    class="scrubber-label"
    style:height={`${LABEL_HEIGHT}px`}
    style:top={`clamp(0px, ${labelPlace - LABEL_HEIGHT / 2}px, 100% - ${LABEL_HEIGHT}px)`}
  >
    {#if counted}<span class="scrubber-count">{marks[markIndex]?.count.toLocaleString()}</span>{/if}
    {monthName(markIndex)}
  </span>
{/snippet}

<style>
  /* Starts where the page's content does before anything is scrolled, and ends where it does at the very
     bottom, so it never moves with the page. */
  .scrubber {
    --page-padding: 1.25rem;
    --track-top: calc(var(--prismedia-canvas-header-height, 3.5rem) + var(--page-padding));
    --bottom-clearance: var(--prismedia-desktop-bottom-clearance, 0px);

    position: sticky;
    top: var(--track-top);
    flex: 0 0 60px;
    align-self: flex-start;
    z-index: 3;
    font-family: var(--font-mono);
  }

  .scrubber.is-compact {
    --bottom-clearance: var(--prismedia-mobile-bottom-clearance, 0px);

    flex-basis: 0;
    width: 0;
    margin-top: -0.75rem;
    /* Move the handle to the screen edge without widening the timeline or clipping the final column. */
    margin-left: var(--page-padding);
    margin-right: calc(-1 * var(--page-padding));
    transition: opacity var(--duration-fast, 120ms);
  }

  .scrubber.is-hidden {
    visibility: hidden;
    opacity: 0;
  }

  .scrubber-rail {
    position: relative;
    height: calc(100dvh - var(--track-top) - var(--page-padding) - var(--bottom-clearance));
  }

  .scrubber-heat {
    position: absolute;
    left: 0;
    width: 14px;
    border-radius: var(--radius-xs, 4px);
  }

  .scrubber-year {
    position: absolute;
    right: 0;
    color: var(--color-text-muted);
    font-size: 0.7rem;
    line-height: 1;
  }

  .scrubber-control {
    position: absolute;
    inset-inline: 0;
    cursor: pointer;
    touch-action: none;
    user-select: none;
  }

  .scrubber-control:focus-visible {
    border-radius: var(--radius-xs, 4px);
    outline: 2px solid var(--color-ring);
    outline-offset: 2px;
  }

  .scrubber-line {
    position: absolute;
    inset-inline: 0;
    height: 2px;
    margin-top: -1px;
    background: var(--color-text-primary);
  }

  .scrubber-label {
    position: absolute;
    right: 0;
    display: flex;
    align-items: center;
    gap: 0.5rem;
    padding: 0 6px;
    border: 1px solid var(--color-border-default);
    border-radius: var(--radius-xs, 4px);
    background: var(--color-surface-3);
    color: var(--color-text-primary);
    font-size: 0.72rem;
    white-space: nowrap;
    pointer-events: none;
  }

  .scrubber-count {
    color: var(--color-text-muted);
  }

  .is-compact .scrubber-heat {
    right: 3px;
    left: auto;
    width: 5px;
  }

  /* Darkens the photos behind the years. */
  .is-compact.is-dragging .scrubber-rail::before {
    position: absolute;
    inset: calc(-1 * var(--page-padding)) 0 calc(-1 * var(--page-padding)) auto;
    width: 6rem;
    background: linear-gradient(to left, rgb(0 0 0 / 80%), transparent);
    content: "";
    pointer-events: none;
  }

  .is-compact .scrubber-year {
    right: 14px;
    margin-top: -0.35rem;
    color: var(--color-text-primary);
  }

  .is-compact .scrubber-control {
    inset-inline: auto 0;
    display: flex;
    align-items: center;
    gap: 0.5rem;
    padding: 0 0.6rem;
    border: 1px solid var(--color-border-default);
    border-right: 0;
    border-radius: var(--radius-md, 10px) 0 0 var(--radius-md, 10px);
    background: var(--color-surface-3);
    color: var(--color-text-primary);
    font-size: 0.8rem;
    white-space: nowrap;
  }
</style>
