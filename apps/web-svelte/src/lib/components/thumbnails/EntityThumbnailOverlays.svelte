<script lang="ts">
  import { Checkbox } from "@prismedia/ui-svelte";
  import type { EntityThumbnailCard } from "$lib/entities/entity-thumbnail";
  import EntityThumbnailBadges from "./EntityThumbnailBadges.svelte";

  let { card, onSelectedChange, selectable, selected, showWantedBadge, showBadges = true }: {
    card: EntityThumbnailCard;
    onSelectedChange?: (selected: boolean) => void;
    selectable: boolean;
    selected: boolean;
    showWantedBadge: boolean;
    showBadges?: boolean;
  } = $props();

  function meterPercent(fraction: number | null | undefined): number | null {
    return fraction != null && fraction > 0 ? Math.min(100, Math.max(0, fraction * 100)) : null;
  }

  const progressPercent = $derived(meterPercent(card.progress));
  // A Book that keeps reading and listening separate draws both, never one merged number.
  const listeningPercent = $derived(card.separateProgress ? meterPercent(card.listeningProgress) : null);
  const showsSeparateMeters = $derived(Boolean(card.separateProgress) && (progressPercent != null || listeningPercent != null));
  function stopSelectionActivation(event: Event) { event.stopPropagation(); }
</script>

{#if selectable}
  <span class="selection">
    <Checkbox class="size-full" checked={selected} title={`Select ${card.entity.title}`} aria-label={`Select ${card.entity.title}`} onclick={stopSelectionActivation} onpointerdown={stopSelectionActivation} onchange={onSelectedChange} />
  </span>
{/if}
{#if showBadges}<EntityThumbnailBadges {card} {selectable} {showWantedBadge} />{/if}
{#if showsSeparateMeters}
  <div class="progress-meter is-separate" data-testid="separate-progress-meters" title={`Read ${Math.round(progressPercent ?? 0)}% · Listened ${Math.round(listeningPercent ?? 0)}%`}>
    <span class="progress-meter-track reading" aria-hidden="true"><span class="progress-meter-fill" style:width={`${progressPercent ?? 0}%`}></span></span>
    <span class="progress-meter-track listening" aria-hidden="true"><span class="progress-meter-fill" style:width={`${listeningPercent ?? 0}%`}></span></span>
    <span class="sr-only">Read {Math.round(progressPercent ?? 0)} percent, listened {Math.round(listeningPercent ?? 0)} percent</span>
  </div>
{:else if progressPercent != null}
  <div class="progress-meter" aria-hidden="true"><span class="progress-meter-fill" style:width={`${progressPercent}%`}></span></div>
{/if}

<style>
  .progress-meter { position: absolute; inset: auto 0 0; z-index: 4; height: 4px; background: rgb(20 20 22 / 0.62); }
  .progress-meter-fill { display: block; height: 100%; background: var(--entity-accent); transform-origin: 0 50%; animation: fill-meter 600ms var(--ease-enter) 200ms backwards; transition: width var(--duration-slow) var(--ease-enter); }
  .progress-meter.is-separate { display: grid; gap: 1px; height: auto; background: transparent; }
  .progress-meter-track { display: block; height: 3px; background: rgb(20 20 22 / 0.62); }
  .progress-meter-track.listening .progress-meter-fill { background: var(--color-text-primary); }
  @keyframes fill-meter { from { transform: scaleX(0); } }

  .selection {
    position: absolute;
    z-index: 6;
    top: 0.5rem;
    left: 0.5rem;
    width: var(--spacing-control-xs);
    height: var(--spacing-control-xs);
    border-radius: var(--radius-sm);
    background: var(--color-surface-1);
    opacity: 0;
    scale: 0.7;
    pointer-events: none;
    transition: opacity var(--duration-fast) var(--ease-default), scale var(--duration-normal) var(--ease-settle);
  }
  :global(.entity-thumbnail:is(:hover, :focus-within)) .selection, :global(.entity-thumbnail.is-select-mode) .selection, :global(.entity-thumbnail.is-selected) .selection, .selection:focus-within, :global(.entity-thumbnail.is-list) .selection { opacity: 1; scale: 1; pointer-events: auto; }
</style>
