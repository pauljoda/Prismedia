<script lang="ts">
  import type { Attachment } from "svelte/attachments";
  import type { Component, Snippet } from "svelte";
  import { usePageSnapshots } from "$lib/stores/page-snapshots.svelte";
  import { ChevronLeft, ChevronRight } from "@lucide/svelte";
  import { Badge, Button, cn } from "@prismedia/ui-svelte";
  import EntityThumbnail from "$lib/components/thumbnails/EntityThumbnail.svelte";
  import { entityAccentForKind } from "$lib/entities/entity-accent";
  import { toAspectRatioNumeric, type EntityThumbnailCard } from "$lib/entities/entity-thumbnail";

  /**
   * Horizontal scrolling shelf of entity thumbnails with a standard header.
   *
   * Sizing modes:
   * - `width` (default): every card gets the same width and its height follows
   *   its own aspect ratio. Right for single-kind shelves where every card
   *   shares a shape.
   * - `height`: every card gets the same image height and its width follows its
   *   aspect ratio. Right for mixed-kind shelves (videos next to posters next
   *   to album squares) where uniform widths would make the row ragged.
   *
   * Customization is snippet-based: `headerAccessory` adds content beside the
   * "View all" link and `item` replaces the default thumbnail renderer per card.
   */
  interface Props {
    label: string;
    icon?: Component;
    cards: EntityThumbnailCard[];
    /** "View all" destination; omit to hide the link. */
    href?: string | null;
    sizing?: "width" | "height";
    /** Fixed card width for width-sized shelves whose artwork reads large at the default width. */
    itemWidth?: string;
    /** Stable per-page identity for restoring this shelf on browser Back. */
    restoreKey?: string;
    /** Smaller related-entity shelf for detail pages. */
    compact?: boolean;
    /** Artwork-led Home shelves use quiet captions and responsive poster spacing. */
    home?: boolean;
    headerAccessory?: Snippet;
    item?: Snippet<[EntityThumbnailCard]>;
    /** Observe individual cards without replacing the shared thumbnail renderer. */
    itemAttachment?: Attachment<HTMLDivElement>;
  }

  const { label, icon: Icon, cards, href = null, sizing = "width", itemWidth, restoreKey, compact = false, home = false, headerAccessory, item, itemAttachment }: Props = $props();
  const snapshots = usePageSnapshots();
  const shelfAccent = $derived(entityAccentForKind(cards[0]?.entity.kind));
  const singleKind = $derived(cards.every(card => card.entity.kind === cards[0]?.entity.kind));
  const shelfId = $props.id();
  let scroller: HTMLDivElement | undefined;
  let canScrollBack = $state(false);
  let canScrollForward = $state(false);

  // Shelves can finish loading after layout scroll restoration. Keep only the
  // offset and destination path, and restore focus only to a freshly loaded card.
  function rememberPosition(node: HTMLDivElement, key: string) {
    let activated: HTMLAnchorElement | null = null;
    function track(event: MouseEvent) {
      activated = event.target instanceof Element ? event.target.closest("a") : null;
    }
    node.addEventListener("click", track);
    const unregister = snapshots.registerSurface<{ left: number; path?: string }>(`shelf:${key}`, {
      capture: () => {
        const focused = document.activeElement;
        const card = focused instanceof HTMLAnchorElement ? focused : activated;
        return { left: node.scrollLeft, path: card && node.contains(card) ? card.pathname : undefined };
      },
      restore: ({ left, path }) => {
        node.scrollLeft = left;
        if (!path) return;
        const card = [...node.querySelectorAll("a")].find(link => link.pathname === path);
        card?.focus({ preventScroll: true });
        card?.scrollIntoView?.({ block: "nearest", inline: "nearest" });
      },
    });
    return () => {
      unregister();
      node.removeEventListener("click", track);
    };
  }

  function observeScroll(node: HTMLDivElement) {
    scroller = node;
    const forget = restoreKey ? rememberPosition(node, restoreKey) : undefined;
    function update() {
      canScrollBack = node.scrollLeft > 1;
      canScrollForward = node.scrollLeft + node.clientWidth < node.scrollWidth - 1;
    }
    const observer = new ResizeObserver(update);
    function observeItems() {
      observer.disconnect();
      observer.observe(node);
      for (const child of node.children) observer.observe(child);
      update();
    }
    const itemsObserver = new MutationObserver(observeItems);
    itemsObserver.observe(node, { childList: true });
    observeItems();
    node.addEventListener("scroll", update, { passive: true });
    update();
    return () => {
      forget?.();
      observer.disconnect();
      itemsObserver.disconnect();
      node.removeEventListener("scroll", update);
      scroller = undefined;
    };
  }

  function scrollPage(direction: number) {
    if (!scroller) return;
    scroller.scrollBy({
      left: direction * scroller.clientWidth * 0.85,
      behavior: window.matchMedia("(prefers-reduced-motion: reduce)").matches ? "instant" : "smooth",
    });
  }

  function itemWidthStyle(card: EntityThumbnailCard): string {
    if (home && !itemWidth && toAspectRatioNumeric(card.aspectRatio) <= 1) {
      return `calc(var(--home-height) * ${toAspectRatioNumeric(card.aspectRatio).toFixed(4)})`;
    }
    if (sizing === "width") return itemWidth ?? (compact ? "clamp(132px, 24vw, 156px)" : "clamp(140px, 18vw, 220px)");
    return `calc(var(--shelf-h) * ${toAspectRatioNumeric(card.aspectRatio).toFixed(4)})`;
  }
</script>

<section
  aria-label={label}
  class={cn("min-w-0", compact && "compact-shelf", home && "home-shelf")}
  class:single-kind={home && singleKind}
  style:--entity-accent={shelfAccent.primary}
  style:--entity-accent-secondary={shelfAccent.secondary}
>
  <div class="shelf-header">
    <h2 class="shelf-title">
      {#if !compact && !home}<span class="shelf-marker" aria-hidden="true"></span>{/if}
      {#if Icon}
        <span class="shelf-icon"><Icon class="w-4.5 h-4.5" /></span>
      {/if}
      <span class="min-w-0 [overflow-wrap:anywhere]">{label}</span>
      {#if compact}<Badge variant="secondary">{cards.length}</Badge>{/if}
    </h2>
    {#if home}{@render headerAccessory?.()}{/if}
    <div class="ml-auto flex shrink-0 items-center gap-2">
      {#if !home}{@render headerAccessory?.()}{/if}
      {#if href}
        <a
          {href}
          class:with-arrows={canScrollBack || canScrollForward}
          class="shelf-link inline-flex items-center gap-1 text-xs text-text-muted transition-colors"
        >
          View all
          <ChevronRight class="h-3.5 w-3.5" />
        </a>
      {/if}
      {#if canScrollBack || canScrollForward}
        <div class="shelf-arrows flex gap-1">
          <Button variant="ghost" size="icon-sm" aria-label={`Previous ${label}`} aria-controls={shelfId} disabled={!canScrollBack} onclick={() => scrollPage(-1)}><ChevronLeft /></Button>
          <Button variant="ghost" size="icon-sm" aria-label={`Next ${label}`} aria-controls={shelfId} disabled={!canScrollForward} onclick={() => scrollPage(1)}><ChevronRight /></Button>
        </div>
      {/if}
    </div>
  </div>

  <div
    id={shelfId}
    {@attach observeScroll}
    class="shelf-items flex gap-3 overflow-x-auto pt-1 pb-3 snap-x snap-proximity"
    style:--shelf-h={sizing === "height" ? "clamp(216px, 16vw, 228px)" : undefined}
  >
    {#each cards as card (`${card.entity.kind}:${card.entity.id}:${card.subtitle ?? ""}`)}
      <div {@attach itemAttachment} class="flex-none snap-start" style:width={itemWidthStyle(card)}>
        {#if item}
          {@render item(card)}
        {:else}
          <EntityThumbnail card={home ? { ...card, meta: [] } : card} />
        {/if}
      </div>
    {/each}
  </div>
</section>

<style>
  .shelf-header { display: flex; align-items: center; justify-content: space-between; gap: 0.75rem; min-height: 2rem; margin-bottom: 0.75rem; padding-inline: 0.75rem; }
  .shelf-title { display: flex; min-width: 0; align-items: center; gap: 0.5rem; margin: 0; font-family: var(--font-heading); font-size: 1.125rem; font-weight: 600; }
  .shelf-items { padding-inline: 0.75rem; scrollbar-width: thin; scroll-padding-inline: 0.75rem; }
  .compact-shelf .shelf-header, .compact-shelf .shelf-items { padding-inline: 0; }
  .compact-shelf .shelf-title { font-size: 0.875rem; }
  .shelf-marker {
    width: 0.8rem;
    height: 2px;
    flex: 0 0 auto;
    background: color-mix(in srgb, var(--entity-accent) 74%, #c7c9cc);
  }

  .shelf-icon {
    flex-shrink: 0;
    color: var(--color-text-muted);
  }

  .shelf-link:hover {
    color: var(--color-text-primary);
  }
  .home-shelf { container-type: inline-size; }
  .home-shelf .shelf-header { justify-content: flex-start; gap: var(--spacing-control-gap); margin-bottom: .5rem; }
  .home-shelf .shelf-title { font-size: clamp(1.4rem,2.3cqi,2rem); line-height: 1.2; letter-spacing: -.025em; }
  .home-shelf .shelf-icon { color: var(--color-text-secondary); }
  .home-shelf.single-kind .shelf-icon { color: var(--entity-accent); }
  @container (width > 24rem) {
    .home-shelf .shelf-link.with-arrows :global(svg) { display: none; }
  }
  .home-shelf .shelf-link { font-size: var(--text-control); color: var(--color-text-secondary); min-height: var(--spacing-control); }
  .home-shelf .shelf-items { --home-height: clamp(13.5rem, calc(25cqi - 1.5rem), 22rem); scrollbar-width: none; }
  .home-shelf :global(.thumbnail-caption h3) {
    font-size: 1rem; line-height: 1.3; white-space: normal; overflow-wrap: anywhere; text-wrap: pretty;
  }
  .home-shelf :global(.thumbnail-caption .subtitle) { font-size: var(--text-control); color: var(--color-text-secondary); }
  @container (max-width: 24rem) {
    .home-shelf .shelf-arrows { display: none; }
  }
  @container (max-width: 35rem) {
    .home-shelf .shelf-items { --home-height: clamp(12.5rem, 57cqi, 16rem); }
    .home-shelf .shelf-link { min-height: var(--spacing-detail-action); }
  }
</style>
