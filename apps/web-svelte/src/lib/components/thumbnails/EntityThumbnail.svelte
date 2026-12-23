<script lang="ts">
  import { beginFetchingEntity } from "$lib/api/entities";
  import { entityPaper } from "$lib/entities/entity-paper";
  import { resolveEntityThumbnailHref, toAspectRatioValue } from "$lib/entities/entity-thumbnail";
  import EntityThumbnailArtwork from "./EntityThumbnailArtwork.svelte";
  import EntityThumbnailInfo from "./EntityThumbnailInfo.svelte";
  import type { EntityThumbnailProps } from "./entity-thumbnail-props";
  import { useEntityArtworkTransition } from "$lib/motion/entity-artwork-transition";

  const artworkTransition = useEntityArtworkTransition();

  let {
    card,
    deal,
    density = "default",
    highlighted = false,
    imageFetchPriority = "low",
    imageLoading = "lazy",
    imageSizes = "240px",
    layout = "grid",
    linkable = true,
    linkTarget,
    mediaOnly = false,
    hoverPreviewsEnabled = true,
    hoverPreviewSuppressed,
    interactive = true,
    onActivate,
    onArtworkLoad,
    onSelectedChange,
    selectable = false,
    selectMode = false,
    selected = false,
    showBadges = true,
    showWantedBadge = true,
    subtitleContent,
    titleAlign = "left",
    titleSize = "default",
  }: EntityThumbnailProps = $props();

  let focusActive = $state(false);
  let isHovering = $state(false);
  let suppressNextActivation = false;

  const paper = $derived(entityPaper(card.entity.kind));
  const imageOnly = $derived(mediaOnly);
  const aspectRatio = $derived(toAspectRatioValue(card.aspectRatio));
  const href = $derived(interactive && linkable ? resolveEntityThumbnailHref(card) : undefined);
  const inSelectMode = $derived(selectMode && selectable);
  const effectiveHref = $derived(inSelectMode ? undefined : href);
  const selectionRole = $derived(
    !interactive
      ? undefined
      : (onActivate && !effectiveHref)
        ? "button"
        : inSelectMode || (!href && selectable) ? "checkbox" : href ? undefined : "group",
  );
  const selectionTabIndex = $derived(interactive && !effectiveHref ? 0 : undefined);

  function toggleSurfaceSelection() {
    if (!selectable || (!inSelectMode && href)) return;
    onSelectedChange?.(!selected);
  }
  function handleSurfaceClick(event: MouseEvent) {
    if (!interactive) return;
    if (suppressNextActivation) {
      suppressNextActivation = false;
      event.preventDefault();
      event.stopPropagation();
      return;
    }
    if (onActivate && !effectiveHref) {
      onActivate(card);
      return;
    }
    toggleSurfaceSelection();
    if (effectiveHref && layout === "grid") artworkTransition?.arm(event, card.entity.id);
  }
  /** A mouse press nearly always becomes a click; a touch may be the start of a scroll, so it waits. */
  function handleSurfacePointerDown(event: PointerEvent) {
    if (effectiveHref && event.button === 0 && event.pointerType === "mouse") beginFetchingEntity(card.entity.id);
  }
  function handleSurfaceKeydown(event: KeyboardEvent) {
    if (!interactive || (event.key !== "Enter" && event.key !== " ")) return;
    if (onActivate && !effectiveHref) {
      event.preventDefault();
      onActivate(card);
      return;
    }
    if (!selectable || (!inSelectMode && href)) return;
    event.preventDefault();
    toggleSurfaceSelection();
  }
</script>

<svelte:element
  this={effectiveHref ? "a" : "article"}
  href={effectiveHref || undefined}
  target={effectiveHref ? linkTarget : undefined}
  rel={effectiveHref && linkTarget === "_blank" ? "noopener noreferrer" : undefined}
  role={selectionRole}
  tabindex={selectionTabIndex}
  class="entity-thumbnail"
  class:deal={deal !== undefined}
  class:is-hovering={isHovering}
  class:is-highlighted={highlighted}
  class:is-compact={density === "compact"}
  class:is-image-only={imageOnly}
  class:is-list={layout === "list"}
  class:is-selected={selected}
  class:is-select-mode={inSelectMode}
  class:is-static={!interactive}
  style:aspect-ratio={layout === "list" || !imageOnly ? undefined : aspectRatio}
  style={deal === undefined ? paper.style : `${paper.style}--deal:${deal % 15};`}
  aria-label={card.entity.title}
  aria-checked={interactive && !onActivate && (inSelectMode || (!href && selectable)) ? selected : undefined}
  onblur={() => (focusActive = false)}
  onclick={handleSurfaceClick}
  onfocus={() => (focusActive = true)}
  onkeydown={handleSurfaceKeydown}
  onpointerdown={handleSurfacePointerDown}
>
  <EntityThumbnailArtwork
    {card}
    {density}
    {focusActive}
    {hoverPreviewsEnabled}
    {hoverPreviewSuppressed}
    {imageFetchPriority}
    {imageLoading}
    {imageSizes}
    {layout}
    {mediaOnly}
    onActivationSuppressed={() => (suppressNextActivation = true)}
    {onArtworkLoad}
    onHoverChange={(hovering) => (isHovering = hovering)}
    {onSelectedChange}
    {selectable}
    {selected}
    {showBadges}
    {showWantedBadge}
  />
  <EntityThumbnailInfo {card} {mediaOnly} {layout} {showBadges} {showWantedBadge} {subtitleContent} {titleAlign} {titleSize} />
</svelte:element>

<style>
  .entity-thumbnail {
    position: relative;
    display: flex;
    flex-direction: column;
    gap: 0.65rem;
    container-type: inline-size;
    min-width: 0;
    color: var(--color-text-primary);
    text-decoration: none;
  }

  .entity-thumbnail:focus-visible { outline: none; }
  .entity-thumbnail:focus-visible :global(.media) { outline: 2px solid var(--color-text-primary); outline-offset: 3px; }

  /* Picking a card up lifts its picture off the page; pressing sets it back down. */
  .entity-thumbnail:not(.is-list):is(:hover, :focus-visible) :global(.media) {
    transform: translateY(-4px) scale(1.03);
    box-shadow: var(--shadow-elevated);
  }
  .entity-thumbnail:not(.is-list):active :global(.media) {
    transform: translateY(1px) scale(0.985);
    box-shadow: var(--shadow-card);
    transition-duration: var(--duration-press);
  }

  .entity-thumbnail.is-selected :global(.media)::after { box-shadow: inset 0 0 0 3px var(--color-text-primary); }
  .entity-thumbnail:not(.is-list).is-selected :global(.media) { transform: scale(0.965); }
  .entity-thumbnail:not(.is-list).is-highlighted :global(.media)::after { box-shadow: inset 0 0 0 3px var(--entity-accent); }

  .entity-thumbnail.is-static { pointer-events: none; }
  .entity-thumbnail.is-image-only { gap: 0; }

  .entity-thumbnail.is-list {
    flex-direction: row;
    gap: 0;
    inline-size: 100%;
    min-block-size: 5.25rem;
    overflow: hidden;
    border-radius: var(--radius-lg);
    background: var(--paper-grain) 0 0 / 256px var(--color-surface-1);
    box-shadow: var(--shadow-card);
    transition:
      transform var(--duration-fast) var(--ease-default),
      background-color var(--duration-fast) var(--ease-default),
      box-shadow var(--duration-fast) var(--ease-default);
  }
  .entity-thumbnail.is-list:is(:hover, :focus-visible) { background-color: var(--color-surface-2); box-shadow: var(--shadow-panel); transform: translateY(-2px); }
  .entity-thumbnail.is-list:active { transform: translateY(1px) scale(0.995); transition-duration: var(--duration-press); }
  .entity-thumbnail.is-list.is-selected { background-color: var(--color-surface-3); }
  .entity-thumbnail.is-list.is-highlighted { background-color: var(--color-surface-3); box-shadow: inset 3px 0 0 var(--entity-accent), var(--shadow-card); }
  .entity-thumbnail.is-list.is-compact { min-block-size: 3.25rem; border-radius: var(--radius-md); }
</style>
