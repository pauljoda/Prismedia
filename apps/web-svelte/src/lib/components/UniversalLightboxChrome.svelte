<script lang="ts">
  import { Download, Ellipsis, Info, Maximize, Minus, Plus, Volume2, VolumeX, X, ZoomIn } from "@lucide/svelte";
  import { Button, Popover, buttonVariants } from "@prismedia/ui-svelte";
  import PictureFilterMenu from "./PictureFilterMenu.svelte";
  import type { PictureFilters } from "./picture-filters.svelte";
  import StarRatingPicker from "./StarRatingPicker.svelte";

  interface Props {
    filters: PictureFilters;
    title?: string;
    counterText: string;
    showRatingControls: boolean;
    currentRating: number | null;
    canOpenDetails: boolean;
    infoOpen: boolean;
    hasVideoPlayback: boolean;
    videoMuted: boolean;
    downloadHref?: string;
    zoomPercent: number;
    onClose: () => void;
    onRate: (rating: number | null) => void;
    onToggleInfo: () => void;
    onToggleVideoMute: () => void;
    onZoomOut: () => void;
    onZoomIn: () => void;
    onResetZoom: () => void;
    onHide: () => void;
  }

  let {
    filters,
    title,
    counterText,
    showRatingControls,
    currentRating,
    canOpenDetails,
    infoOpen,
    hasVideoPlayback,
    videoMuted,
    downloadHref,
    zoomPercent,
    onClose,
    onRate,
    onToggleInfo,
    onToggleVideoMute,
    onZoomOut,
    onZoomIn,
    onResetZoom,
    onHide,
  }: Props = $props();
</script>

{#snippet zoomControls()}
  <div class="zoom-controls" role="group" aria-label="Zoom">
    <Button variant="ghost" size="detail-icon" onclick={onZoomOut} aria-label="Zoom out" title="Zoom out (-)">
      <Minus />
    </Button>
    <Button variant="ghost" size="detail" class="px-1 min-w-16 tabular-nums text-label" onclick={onResetZoom}
      aria-label="Reset zoom" title="Fit to screen (0)">
      {zoomPercent}%
    </Button>
    <Button variant="ghost" size="detail-icon" onclick={onZoomIn} aria-label="Zoom in" title="Zoom in (+)">
      <Plus />
    </Button>
  </div>
{/snippet}

{#snippet actions()}
  {#if canOpenDetails && !filters.open}
    <Button variant={infoOpen ? "secondary" : "ghost"} size="detail-icon"
      onclick={onToggleInfo} aria-label="Details" aria-pressed={infoOpen} title="Details (I)">
      <Info />
    </Button>
  {/if}
  {#if downloadHref}
    <a href={downloadHref} download={title || "media"} class={buttonVariants({ variant: "ghost", size: "detail-icon" })}
      aria-label="Download" title="Download">
      <Download />
    </a>
  {/if}
  {#if !infoOpen && !hasVideoPlayback && !filters.open}
    <Button variant="ghost" size="detail-icon" onclick={onHide} aria-label="Hide controls" title="Hide controls (F)">
      <Maximize />
    </Button>
  {/if}
{/snippet}

<div class="top-bar">
  <Button variant="ghost" size="detail-icon" onclick={onClose} aria-label="Close" title="Close (Esc)">
    <X />
  </Button>
  <div class="title-block" aria-live="polite" aria-atomic="true">
    {#if title}
      <h2 {title}>{title}</h2>
    {/if}
    {#if counterText}<span class="counter">{counterText}</span>{/if}
  </div>
  {#if showRatingControls && !infoOpen}
    <div class="hidden md:block">
      <StarRatingPicker size="detail-icon" value={currentRating} compactLabels ariaLabelPrefix="Rate" onChange={onRate} />
    </div>
  {/if}
  {#if !infoOpen}
    <PictureFilterMenu {filters} compact />
    {#if hasVideoPlayback}
      <Button variant="ghost" size="detail-icon" onclick={onToggleVideoMute}
        aria-label={videoMuted ? "Unmute" : "Mute"} title={videoMuted ? "Unmute" : "Mute"}>
        {#if videoMuted}<VolumeX />{:else}<Volume2 />{/if}
      </Button>
    {:else}
      <div class="hidden md:block">{@render zoomControls()}</div>
      <div class="md:hidden">
        <Popover.Root>
          <Popover.Trigger aria-label="Zoom" title="Zoom" class={buttonVariants({ variant: "ghost", size: "detail-icon" })}>
            <ZoomIn />
          </Popover.Trigger>
          <Popover.Content align="end" class="w-auto p-1">{@render zoomControls()}</Popover.Content>
        </Popover.Root>
      </div>
    {/if}
  {/if}
  {#if (canOpenDetails && !filters.open) || downloadHref || (!infoOpen && !hasVideoPlayback && !filters.open)}
    <div class="hidden min-[32rem]:contents">{@render actions()}</div>
    <div class="min-[32rem]:hidden">
      <Popover.Root>
        <Popover.Trigger aria-label="More actions" title="More actions"
          class={buttonVariants({ variant: "ghost", size: "detail-icon" })}>
          <Ellipsis />
        </Popover.Trigger>
        <Popover.Content align="end" class="w-auto flex-row items-center gap-1 p-1">
          {@render actions()}
        </Popover.Content>
      </Popover.Root>
    </div>
  {/if}
</div>

<style>
  .top-bar {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: var(--spacing-control-gap-sm);
    border-bottom: 1px solid var(--color-border-subtle);
    background: var(--color-surface-1);
    padding: calc(var(--spacing-control-gap) + env(safe-area-inset-top, 0px)) var(--spacing-control-gap) var(--spacing-control-gap);
    color: var(--color-text-secondary);
  }

  .title-block {
    min-width: 4rem;
    flex: 1;
    padding-inline: var(--spacing-control-gap-sm);
  }

  h2 {
    margin: 0;
    overflow-wrap: anywhere;
    max-block-size: 25dvh;
    overflow-y: auto;
    font-size: var(--text-control);
    line-height: 1.25;
    font-weight: 600;
    color: var(--color-text-primary);
  }

  .counter {
    display: block;
    color: var(--color-text-secondary);
    font-variant-numeric: tabular-nums;
    font-size: var(--text-caption);
    font-variant-numeric: tabular-nums;
  }

  .zoom-controls {
    display: flex;
    align-items: center;
    color: var(--color-text-primary);
  }

  @media (min-width: 48rem) {
    .top-bar {
      gap: var(--spacing-control-gap);
      padding-inline: var(--spacing-control-pad-lg);
    }
    .zoom-controls {
      padding-inline: var(--spacing-control-gap);
      border-inline: 1px solid var(--color-border);
    }
  }
</style>
