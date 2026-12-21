<script lang="ts">
  import { Film } from "@lucide/svelte";
  import EntityThumbnail from "$lib/components/thumbnails/EntityThumbnail.svelte";
  import type { EntityThumbnailCard } from "$lib/entities/entity-thumbnail";

  let { card, poster = false }: { card?: EntityThumbnailCard; poster?: boolean } = $props();
</script>

<div aria-hidden="true" class={poster ? "w-10 shrink-0" : "w-20 shrink-0 sm:w-24"}>
  {#if card}
    <EntityThumbnail card={{ ...card, aspectRatio: poster ? "poster" : "video" }} mediaOnly interactive={false}
      showBadges={false} showWantedBadge={false} artworkReactive={false} hoverPreviewsEnabled={false}
      imageSizes={poster ? "40px" : "96px"} />
  {:else}
    <div class="grid place-items-center rounded-sm bg-surface-2 text-text-muted" class:aspect-video={!poster} style:aspect-ratio={poster ? "2 / 3" : undefined}>
      <Film class="size-4" />
    </div>
  {/if}
</div>
