<script lang="ts">
  import { assetUrl } from "$lib/api/orval-fetch";
  import { buildHrefWithFrom } from "$lib/back-navigation";
  import EntityThumbnail from "$lib/components/thumbnails/EntityThumbnail.svelte";
  import { entityReferenceToThumbnailCard } from "$lib/entities/entity-thumbnail";
  import { entityCardToThumbnailCard } from "$lib/entities/entity-grid";
  import type { SearchResultItem } from "$lib/search/models";

  interface Props {
    item: SearchResultItem;
    currentPath?: string;
    highlighted?: boolean;
    selected?: boolean;
    row?: boolean;
    onSelectedChange?: (selected: boolean) => void;
  }

  let {
    item,
    currentPath,
    highlighted = false,
    selected = false,
    row = false,
    onSelectedChange,
  }: Props = $props();

  const href = $derived(buildHrefWithFrom(item.href, currentPath ?? ""));
  const imageUrl = $derived(assetUrl(item.imagePath));
  const thumbnailCard = $derived(
    item.thumbnail ? entityCardToThumbnailCard(item.thumbnail, href) : entityReferenceToThumbnailCard(
      { id: item.id, kind: item.kind, title: item.title },
      {
        cover: imageUrl ? { src: imageUrl, alt: item.title } : null,
        href,
      },
    ),
  );
  const resultCard = $derived(item.relatedTo
    ? { ...thumbnailCard, subtitle: [thumbnailCard.subtitle, `Related to ${item.relatedTo.title}`].filter(Boolean).join(" · ") }
    : thumbnailCard);
</script>

<EntityThumbnail
  card={row ? { ...resultCard, fit: "contain" } : resultCard}
  layout={row ? "list" : "grid"}
  hoverPreviewsEnabled={false}
  artworkReactive={false}
  selectable={!!onSelectedChange}
  selectMode={!!onSelectedChange}
  {selected}
  {onSelectedChange}
  {highlighted}
/>
