<script lang="ts">
  import { Badge, Command } from "@prismedia/ui-svelte";
  import { assetUrl } from "$lib/api/orval-fetch";
  import EntityThumbnail from "./thumbnails/EntityThumbnail.svelte";
  import { entityReferenceToThumbnailCard } from "$lib/entities/entity-thumbnail";
  import type { SearchResultItem } from "$lib/search/models";
  import { labelForEntityKind } from "$lib/entities/entity-codes";
  import type { EntityCard } from "$lib/api/entities";

  let { item, onSelect }: { item: SearchResultItem | EntityCard; onSelect: () => void } = $props();
  const thumbnail = $derived("imagePath" in item ? item.thumbnail : item);
  const imageUrl = $derived(assetUrl("imagePath" in item ? item.imagePath : item.coverThumbUrl ?? item.coverUrl));
  const card = $derived(entityReferenceToThumbnailCard(
    { id: item.id, kind: item.kind, title: item.title },
    { cover: imageUrl ? { src: imageUrl, alt: item.title } : null },
  ));
  const subtitle = $derived.by(() => {
    const details = "relatedTo" in item && item.relatedTo
      ? [item.subtitle]
      : thumbnail?.meta.map(meta => meta.label) ?? [];
    const context = [thumbnail?.subtitle, ...details].filter(Boolean).slice(0, 2).join(" · ");
    return context || (item.subtitle !== labelForEntityKind(item.kind) ? item.subtitle : null);
  });
</script>

<Command.Item value={`${item.kind}:${item.id}`} showIndicator={false} {onSelect} class="gap-3">
  <div class="w-10 shrink-0" aria-hidden="true">
    <EntityThumbnail {card} mediaOnly interactive={false} artworkReactive={false} hoverPreviewsEnabled={false} showWantedBadge={false} />
  </div>
  <span class="flex min-w-0 flex-1 flex-col gap-1">
    <span class="truncate font-medium text-foreground">{item.title}</span>
    {#if subtitle}<span class="truncate text-xs text-muted-foreground">{subtitle}</span>{/if}
  </span>
  {#if "matchType" in item && item.matchType === "related"}<Badge>Related</Badge>{/if}
</Command.Item>
