<script lang="ts">
  import OverflowTicker from "$lib/components/OverflowTicker.svelte";
  import type { EntityThumbnailCard } from "$lib/entities/entity-thumbnail";
  import { metaIconColor } from "$lib/entities/entity-paper";
  import type { Snippet } from "svelte";
  import EntityThumbnailIcon from "./EntityThumbnailIcon.svelte";
  import EntityThumbnailBadges from "./EntityThumbnailBadges.svelte";

  interface Props {
    card: EntityThumbnailCard;
    mediaOnly: boolean;
    layout: "grid" | "list";
    showWantedBadge: boolean;
    showBadges?: boolean;
    subtitleContent?: Snippet<[EntityThumbnailCard]>;
    titleAlign: "left" | "center" | "right";
    titleSize: "default" | "compact";
  }

  let { card, mediaOnly, layout, showBadges = true, showWantedBadge, subtitleContent, titleAlign, titleSize }: Props = $props();
  // Captions are a compact summary: two facts share one row, truncating long labels.
  const maxMetadataChips = 2;
</script>

{#if !mediaOnly}
  <div class="thumbnail-caption" class:has-subtitle={Boolean(card.subtitle || subtitleContent)}>
    <div class="copy">
      <h3 class={`title-align-${titleAlign} title-size-${titleSize}`} title={card.entity.title} aria-label={card.entity.title}>
        {card.entity.title}
      </h3>
      {#if subtitleContent}
        <div class={`custom-subtitle title-align-${titleAlign}`}>
          {@render subtitleContent(card)}
        </div>
      {/if}
      {#if card.subtitle && !subtitleContent}
        <div class={`subtitle title-align-${titleAlign}`} title={card.subtitle}>
          <OverflowTicker text={card.subtitle} align={titleAlign} />
        </div>
      {/if}
    </div>

    {#if showBadges && layout === "list"}<EntityThumbnailBadges {card} {showWantedBadge} inline />{/if}

    {#if card.meta?.length}
      <div class="chips flex-nowrap">
        {#each card.meta.slice(0, maxMetadataChips) as item (item.icon + item.label)}
          <span class="chip" style:--chip-color={metaIconColor(item.icon)} aria-label={`${item.icon} ${item.label}`} title={item.label}>
            <EntityThumbnailIcon icon={item.icon} />
            <span class="chip-label truncate">{item.label}</span>
          </span>
        {/each}
      </div>
    {/if}
  </div>
{/if}

<style>
  .thumbnail-caption { position: relative; z-index: 1; display: flex; flex-direction: column; gap: 0.15rem; min-width: 0; overflow: hidden; pointer-events: none; }
  .copy { display: flex; flex-direction: column; gap: 0.1rem; min-width: 0; max-width: 100%; }

  h3 {
    min-width: 0;
    overflow: hidden;
    color: var(--color-text-primary);
    font-family: var(--font-body);
    font-size: var(--thumbnail-title-size, 1rem);
    font-weight: 600;
    line-height: 1.3;
    letter-spacing: 0;
    text-overflow: ellipsis;
    text-wrap: nowrap;
    white-space: nowrap;
  }

  .title-size-compact { font-size: var(--text-label); }
  .title-align-left { text-align: left; }
  .title-align-center { text-align: center; }
  .title-align-right { text-align: right; }

  .subtitle { overflow: hidden; color: var(--color-text-muted); font-size: var(--thumbnail-subtitle-size, var(--text-label)); font-weight: 500; line-height: 1.35; text-overflow: ellipsis; white-space: nowrap; }

  .custom-subtitle { display: flex; min-width: 0; margin-top: 0.125rem; }
  .custom-subtitle.title-align-left { justify-content: flex-start; }
  .custom-subtitle.title-align-center { justify-content: center; }
  .custom-subtitle.title-align-right { justify-content: flex-end; }

  .chips { display: flex; gap: 0.75rem; min-width: 0; }
  .chip { display: inline-flex; align-items: center; gap: 0.35rem; min-width: 0; color: var(--color-text-muted); font-size: var(--text-label); font-weight: 500; line-height: 1.35; }
  .chip :global(svg) { flex-shrink: 0; color: var(--chip-color); }

  :global(.entity-thumbnail.is-list) .thumbnail-caption { flex: 1 1 0; min-block-size: var(--thumbnail-row-height, 5.25rem); justify-content: center; padding: 0.72rem 1rem; }
  :global(.entity-thumbnail.is-list.is-compact) .thumbnail-caption { min-block-size: 3.25rem; padding: 0.4rem 0.75rem; }

  @container (max-width: 160px) {
    h3 { font-size: var(--text-control); }
    .chips { gap: 0.5rem; }
    .chip, .subtitle { font-size: var(--text-caption); }
  }

  @container (max-width: 110px) {
    h3 { font-size: var(--text-caption); }
    .subtitle { display: none; }
    .chip { font-size: var(--text-caption-compact); }
  }

  /* Library titles can use a second line. Other shelves keep their compact captions. */
  :global(.library-index .cards:not(.is-list)) h3 { display: -webkit-box; -webkit-box-orient: vertical; -webkit-line-clamp: 2; line-clamp: 2; text-wrap: wrap; white-space: normal; overflow-wrap: anywhere; }
</style>
