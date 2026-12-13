<script lang="ts">
  import { ArrowUpDown } from "@lucide/svelte";
  import { formatPhotoMonth } from "$lib/photos/photo-dates";
  import { markPositionAt, offsetAtMark, type PhotoMark } from "$lib/photos/photo-layout";
  import type { PhotoScroll } from "$lib/photos/photo-scroll.svelte";

  /**
   * Moves through the whole timeline by month. Every month with photos has the same share of the track, and
   * its bar shows how many photos it has. On phones the track is hidden and only the handle is shown. The
   * column keeps its width when there is nothing to scroll, so photos are laid out once.
   */
  interface Props {
    compact: boolean;
    /** Height of the part of the page that scrolls behind the track. */
    contentHeight: number;
    /** Height of anything between the top of the track's column and the content. */
    leadHeight: number;
    marks: readonly PhotoMark[];
    scroll: PhotoScroll;
    /** Height of the bars that cover the top of the scrolling area. */
    top: number;
  }

  let { compact, contentHeight, leadHeight, marks, scroll, top }: Props = $props();

  const HANDLE_HEIGHT = 44;
  const BOTTOM_SPACING = 12;
  const LABEL_SPACING = 18;
  /** Months with less of the track than this are jumped to as a whole. */
  const SNAP_HEIGHT = 12;
  const MOVING_MS = 1200;

  let rail = $state<HTMLElement>();
  let dragging = $state(false);
  let moving = $state(false);
  let grabOffset = 0;
  // The month picked here. It can differ from the first month on screen: calendars share rows, and the end
  // of the page cannot scroll up to the top. It holds until the page is scrolled some other way.
  let picked = $state.raw<{ position: number; top: number } | null>(null);

  const scrollable = $derived(marks.length > 1 && contentHeight > scroll.height);
  const height = $derived(Math.max(0, scroll.height - BOTTOM_SPACING + Math.min(0, scroll.top + leadHeight)));
  const usable = $derived(Math.max(1, compact ? height - HANDLE_HEIGHT : height));
  const position = $derived.by(() => {
    if (picked && Math.abs(picked.top - scroll.top) < 2) return picked.position;
    if (scroll.top > 0 && scroll.top + scroll.height >= contentHeight - 1) return marks.length - 0.001;
    return markPositionAt(marks, scroll.top);
  });
  const index = $derived(Math.min(marks.length - 1, Math.floor(position)));
  const currentLabel = $derived(formatPhotoMonth(marks[index]?.month ?? null, "short"));
  const currentTop = $derived((position / marks.length) * usable);
  // Bars are full width from the 90th percentile up, so one busy month does not flatten all the others.
  const fullCount = $derived.by(() => {
    const counts = marks.map((mark) => mark.count).sort((left, right) => left - right);
    return counts[Math.floor((counts.length - 1) * 0.9)] ?? 1;
  });

  const years = $derived.by(() => {
    const labels: { year: string; top: number }[] = [];
    let lastYear: string | null = null;
    for (const [markIndex, mark] of marks.entries()) {
      const year = mark.month?.slice(0, 4) ?? null;
      if (!year || year === lastYear) continue;
      lastYear = year;
      const labelTop = (markIndex / marks.length) * height;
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

  function moveTo(next: number) {
    const target = Math.min(marks.length - 0.001, Math.max(0, next));
    if (target === 0) scroll.scrollToStart();
    else scroll.scrollTo(offsetAtMark(marks, target));
    picked = { position: target, top: scroll.top };
  }

  function moveToPointer(event: PointerEvent) {
    if (!rail) return;
    const offset = event.clientY - rail.getBoundingClientRect().top - grabOffset;
    const next = (offset / usable) * marks.length;
    moveTo(usable / marks.length < SNAP_HEIGHT ? Math.min(marks.length - 1, Math.floor(next)) : next);
  }

  function handlePointerDown(event: PointerEvent) {
    if (event.button !== 0 || !rail) return;
    (event.currentTarget as HTMLElement).setPointerCapture(event.pointerId);
    dragging = true;
    grabOffset = compact ? event.clientY - rail.getBoundingClientRect().top - currentTop : 0;
    if (!compact) moveToPointer(event);
  }

  function handlePointerMove(event: PointerEvent) {
    if (dragging) moveToPointer(event);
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

<div class="scrubber" class:is-compact={compact} style:top={`${top}px`}>
  {#if scrollable}
    <div bind:this={rail} class="scrubber-rail" style:height={`${height}px`}>
      {#if !compact}
        {#each marks as mark, markIndex (markIndex)}
          <span
            class="scrubber-bar"
            class:is-current={markIndex === index}
            style:top={`${(markIndex / marks.length) * height}px`}
            style:width={`${3 + 21 * Math.min(1, mark.count / fullCount)}px`}
          ></span>
        {/each}
        {#each years as { year, top: yearTop } (year)}
          <span class="scrubber-year" style:top={`${yearTop}px`}>{year}</span>
        {/each}
      {/if}
      <div
        class="scrubber-control"
        class:is-dragging={dragging}
        role="slider"
        tabindex="0"
        aria-label="Month"
        aria-orientation="vertical"
        aria-valuemin={0}
        aria-valuemax={marks.length - 1}
        aria-valuenow={index}
        aria-valuetext={currentLabel}
        style:top={compact ? `${currentTop}px` : "0"}
        style:height={compact ? `${HANDLE_HEIGHT}px` : "100%"}
        onpointerdown={handlePointerDown}
        onpointermove={handlePointerMove}
        onpointerup={() => (dragging = false)}
        onpointercancel={() => (dragging = false)}
        onkeydown={handleKeydown}
      >
        {#if compact}
          {#if moving || dragging}<span>{currentLabel}</span>{/if}
          <ArrowUpDown class="size-3.5 text-text-muted" aria-hidden="true" />
        {:else}
          <span class="scrubber-line" style:top={`${currentTop}px`}></span>
          <span class="scrubber-label" style:top={`clamp(0px, ${currentTop - 11}px, 100% - 22px)`}>{currentLabel}</span>
        {/if}
      </div>
    </div>
  {/if}
</div>

<style>
  .scrubber {
    position: sticky;
    flex: 0 0 58px;
    align-self: flex-start;
    z-index: 3;
    font-family: var(--font-mono);
  }

  .scrubber.is-compact {
    flex-basis: 0;
    width: 0;
  }

  .scrubber-rail {
    position: relative;
  }

  .scrubber-bar {
    position: absolute;
    left: 0;
    height: 2px;
    border-radius: 1px;
    background: var(--color-surface-4);
  }

  .scrubber-bar.is-current {
    background: var(--color-accent-500);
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
    background: var(--entity-accent);
  }

  .scrubber-label {
    position: absolute;
    right: 0;
    display: flex;
    align-items: center;
    height: 22px;
    padding: 0 6px;
    border: 1px solid var(--color-border-default);
    border-radius: var(--radius-xs, 4px);
    background: var(--color-surface-3);
    color: var(--color-text-primary);
    font-size: 0.72rem;
    white-space: nowrap;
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
    background: color-mix(in srgb, var(--color-surface-3) 94%, transparent);
    color: var(--color-text-primary);
    font-size: 0.8rem;
    white-space: nowrap;
  }
</style>
