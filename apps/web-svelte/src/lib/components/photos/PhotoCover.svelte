<script lang="ts">
  import type { EntityCard } from "$lib/api/entities";
  import EntityThumbnail from "$lib/components/thumbnails/EntityThumbnail.svelte";
  import { entityCardToThumbnailCard } from "$lib/entities/entity-grid";

  /** A photo that stands for a group of photos, such as a day or an album. */
  interface Props {
    /** Name of the group, read out in place of the photo's title. */
    label: string;
    photo: EntityCard | undefined;
    width: number;
    height: number;
    /** Opens the group. Left out where the photo is part of a larger link. */
    onOpen?: () => void;
    onArtworkLoad?: (image: HTMLImageElement) => void;
  }

  let { label, photo, width, height, onOpen, onArtworkLoad }: Props = $props();

  const card = $derived.by(() => {
    if (!photo) return null;
    const card = entityCardToThumbnailCard(photo);
    return {
      ...card,
      aspectRatio: { width, height },
      cover: card.cover ? { ...card.cover, alt: "" } : null,
      entity: { ...card.entity, title: label },
    };
  });
</script>

{#if card}
  <EntityThumbnail
    {card}
    artworkReactive={false}
    hoverPreviewsEnabled={false}
    imageSizes={`${Math.round(width)}px`}
    interactive={onOpen !== undefined}
    linkable={false}
    mediaOnly
    {onArtworkLoad}
    onActivate={onOpen}
    showBadges={false}
  />
{:else}
  <div class="cover-pending"></div>
{/if}

<style>
  .cover-pending {
    height: 100%;
    border-radius: var(--radius-sm, 6px);
    background: var(--color-surface-1);
  }
</style>
