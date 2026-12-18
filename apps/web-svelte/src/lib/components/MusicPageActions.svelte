<script lang="ts">
  import { collectMusicPageTracks } from "$lib/entities/audio-track-collections";
  import type { EntityThumbnailCard } from "$lib/entities/entity-thumbnail";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import MusicPlaybackActions from "./MusicPlaybackActions.svelte";

  let { cards, quickPlayTitle }: { cards: EntityThumbnailCard[]; quickPlayTitle?: string } = $props();
  const nsfw = useNsfw();
  const hideNsfw = $derived(nsfw.mode === "off");
  const roots = $derived(cards.map(({ entity, cover }) => ({
    id: entity.id,
    kind: entity.kind,
    title: entity.title,
    parentEntityId: entity.parentEntityId,
    coverUrl: cover?.src ?? null,
    coverThumbUrl: cover?.thumbSrc ?? null,
  })));
</script>

{#if roots.length}
  {#key [hideNsfw, ...roots.map((root) => root.id)].join(",")}
    <MusicPlaybackActions {quickPlayTitle} loadQueue={(signal) => collectMusicPageTracks(roots, { signal, hideNsfw })} />
  {/key}
{/if}
