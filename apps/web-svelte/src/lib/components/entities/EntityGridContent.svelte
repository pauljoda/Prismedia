<script lang="ts">
  import type { Snippet } from "svelte";
  import { SearchX } from "@lucide/svelte";
  import { Button } from "@prismedia/ui-svelte";
  import PrismediaLoadingMark from "$lib/components/PrismediaLoadingMark.svelte";
  import StatePlaceholder from "$lib/components/StatePlaceholder.svelte";
  import EntityThumbnail from "$lib/components/thumbnails/EntityThumbnail.svelte";
  import type { EntityGridViewMode } from "$lib/entities/entity-grid";
  import type { EntityThumbnailCard } from "$lib/entities/entity-thumbnail";

  interface Props {
    cardLinks: boolean;
    cards: EntityThumbnailCard[];
    emptyMessage: string;
    emptyTitle: string;
    hasVisibleCards: boolean;
    hoverPreviewSuppressed: () => boolean;
    /** Optional thumbnail renderer for grids with domain-specific card controls. */
    item?: Snippet<[EntityThumbnailCard]>;
    loading: boolean;
    mediaWall: boolean;
    onCardActivate?: (card: EntityThumbnailCard, visibleCards: EntityThumbnailCard[]) => void;
    onCardSelectedChange: (id: string, selected: boolean) => void;
    /** Present only when the current search or filters can be cleared. */
    onResetFilters?: () => void;
    selectable: boolean;
    selectedIds: string[];
    selectionActive: boolean;
    viewMode: EntityGridViewMode;
  }

  let {
    cardLinks,
    cards,
    emptyMessage,
    emptyTitle,
    hasVisibleCards,
    hoverPreviewSuppressed,
    item,
    loading,
    mediaWall,
    onCardActivate,
    onCardSelectedChange,
    onResetFilters,
    selectable,
    selectedIds,
    selectionActive,
    viewMode,
  }: Props = $props();

  let FeedComponent = $state<typeof import("./EntityFeed.svelte").default | null>(null);

  $effect(() => {
    if (viewMode === "feed" && !FeedComponent) {
      void import("./EntityFeed.svelte").then((module) => (FeedComponent = module.default));
    }
  });
</script>

{#if loading && !hasVisibleCards}
  <div class="grid-loading">
    <PrismediaLoadingMark label="Loading entities" showLabel />
  </div>
{:else if hasVisibleCards && viewMode === "feed" && FeedComponent}
  <FeedComponent {cards} onActivate={onCardActivate} {mediaWall} />
{:else if hasVisibleCards}
  <div
    class="cards"
    class:is-list={viewMode === "list"}
    class:is-media-wall={mediaWall}
    aria-label="Entities"
  >
    {#each cards as card, index (card.entity.id)}
      {#if item}
        {@render item(card)}
      {:else}
        <EntityThumbnail
          {card}
          deal={index}
          imageFetchPriority="auto"
          imageLoading="lazy"
          layout={viewMode === "feed" ? "grid" : viewMode}
          linkable={cardLinks && !onCardActivate}
          mediaOnly={mediaWall}
          onActivate={onCardActivate ? (activatedCard) => onCardActivate(activatedCard, cards) : undefined}
          {hoverPreviewSuppressed}
          selectable={selectable && selectionActive}
          selectMode={selectionActive}
          selected={selectedIds.includes(card.entity.id)}
          onSelectedChange={(selected) => onCardSelectedChange(card.entity.id, selected)}
        />
      {/if}
    {/each}
  </div>
{:else}
  <StatePlaceholder
    icon={SearchX}
    title={onResetFilters ? "No matching items" : emptyTitle}
    description={onResetFilters ? "Try another search or clear your filters." : emptyMessage}
  >
    {#if onResetFilters}
      <Button variant="outline" size="sm" onclick={onResetFilters}>Reset search and filters</Button>
    {/if}
  </StatePlaceholder>
{/if}

<style>
  .cards {
    --preferred-columns: max(1, min(calc(var(--col-count, 5) - 1), 4));
    display: grid;
    /* Keep the requested density where it fits, but leave room for readable captions. */
    grid-template-columns: repeat(
      auto-fill,
      minmax(min(100%, max(var(--spacing-thumbnail-min), calc(
        (100% + var(--spacing-thumbnail-gap)) / var(--preferred-columns) - var(--spacing-thumbnail-gap)
      ))), 1fr)
    );
    gap: var(--spacing-thumbnail-gap);
    align-items: start;
    overflow-anchor: none;
    contain: layout;
    transition: grid-template-columns var(--duration-moderate) var(--ease-default);
  }

  /*
   * Browser-native rendering virtualization keeps semantic cards available to find-in-page and
   * accessibility while skipping style, layout, and paint work well outside the viewport.
   */
  .cards :global(.entity-thumbnail) {
    content-visibility: auto;
    contain-intrinsic-block-size: auto 22rem;
  }

  /* Skipped rendering also clips; the bleed leaves room for a lifted card's shadow. */
  .cards:not(.is-list) :global(.entity-thumbnail) {
    margin: calc(-1 * var(--spacing-thumbnail-gap));
    padding: var(--spacing-thumbnail-gap);
  }

  :global(.library-index) .cards:not(.is-media-wall) {
    row-gap: 1.6rem;
  }
  :global(.library-index) .cards.is-list {
    row-gap: .6rem;
    --thumbnail-row-height: 6.5rem;
    --thumbnail-image-fit: contain;
  }
  :global(.library-index) .cards.is-list :global(.media.is-list) {
    --thumbnail-row-width: min(40%, calc(var(--thumbnail-row-height) * var(--thumbnail-art-ratio)));
  }

  .cards.is-list {
    display: flex;
    flex-direction: column;
    gap: 0.5rem;
  }

  .cards.is-list :global(.entity-thumbnail) {
    contain-intrinsic-block-size: auto 5.25rem;
  }

  .cards.is-media-wall {
    grid-template-columns: repeat(var(--col-count, 5), minmax(0, 1fr));
    gap: clamp(0.25rem, 0.8vw, 0.5rem);
    --spacing-thumbnail-gap: clamp(0.25rem, 0.8vw, 0.5rem);
  }

  .grid-loading {
    display: grid;
    min-height: clamp(16rem, 42vh, 28rem);
    place-items: center;
    overflow: hidden;
  }

  @media (min-width: 640px) {
    .cards {
      --preferred-columns: max(1, min(var(--col-count, 5), 4));
    }
  }

  @media (min-width: 1024px) {
    .cards {
      --preferred-columns: var(--col-count, 5);
    }
  }

  @media (prefers-reduced-motion: reduce) {
    .cards {
      transition: none;
    }
  }
</style>
