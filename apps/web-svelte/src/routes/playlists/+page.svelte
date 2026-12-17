<script lang="ts">
  import { onMount } from "svelte";
  import { Alert, Button } from "@prismedia/ui-svelte";
  import { ListMusic } from "@lucide/svelte";
  import { THUMBNAIL_META_ICON } from "$lib/api/generated/codes";
  import { PLAYLIST_SAVED_EVENT, loadPlaylists, playlistSummary, type MusicCollection } from "$lib/collections/playlists";
  import PageHeader from "$lib/components/PageHeader.svelte";
  import MusicPlaybackActions from "$lib/components/MusicPlaybackActions.svelte";
  import EntityGrid from "$lib/components/entities/EntityGrid.svelte";
  import { collectCollectionAudioTracks } from "$lib/entities/audio-track-collections";
  import { entityAccentForKind } from "$lib/entities/entity-accent";
  import { ENTITY_KIND } from "$lib/entities/entity-codes";
  import { entityCardToThumbnailCard } from "$lib/entities/entity-grid";
  import { resolveEntityHref } from "$lib/entities/entity-routes";
  import { useNsfw } from "$lib/nsfw/store.svelte";

  const nsfw = useNsfw();
  const hideNsfw = $derived(nsfw.mode === "off");
  const accent = entityAccentForKind(ENTITY_KIND.audioTrack);
  let grid = $state<ReturnType<typeof EntityGrid>>();
  let reload = $state(0);
  let loading = $state(true);
  let error = $state("");
  let playlists = $state.raw<MusicCollection[]>([]);
  const cards = $derived(playlists.map(({ collection, music, mixed }) => {
    const card = entityCardToThumbnailCard(collection, resolveEntityHref(collection.kind, collection.id));
    const first = music.find(({ entity }) => entity?.coverUrl)?.entity;
    card.aspectRatio = "square";
    if (!card.cover && first) card.cover = entityCardToThumbnailCard(first).cover;
    card.meta = card.meta?.filter(item => item.icon !== THUMBNAIL_META_ICON.collection);
    card.subtitle = playlistSummary(music, mixed);
    return card;
  }));
  const pageIds = $derived(grid?.getPageCards().map(card => card.entity.id) ?? []);
  const byId = $derived(new Map(playlists.map(playlist => [playlist.collection.id, playlist.music])));

  onMount(() => {
    const refresh = () => reload++;
    window.addEventListener(PLAYLIST_SAVED_EVENT, refresh);
    return () => window.removeEventListener(PLAYLIST_SAVED_EVENT, refresh);
  });

  $effect(() => {
    void reload;
    const controller = new AbortController();
    const { signal } = controller;
    loading = true;
    playlists = [];
    error = "";
    loadPlaylists(hideNsfw, signal).then(result => {
      if (signal.aborted) return;
      playlists = result.playlists;
      if (result.failures) error = "Some collections couldn’t be checked for music.";
    }).catch(() => {
      if (!signal.aborted) error = "Couldn’t load playlists.";
    }).finally(() => {
      if (!signal.aborted) loading = false;
    });
    return () => controller.abort();
  });
</script>

<svelte:head><title>Playlists · Prismedia</title></svelte:head>

<section class="library-index space-y-3" style:--entity-accent={accent.primary} style:--entity-accent-secondary={accent.secondary}>
  <PageHeader icon={ListMusic} title="Playlists" count={loading ? undefined : cards.length}>
    {#if !loading && pageIds.length}
      {#key [reload, hideNsfw, ...pageIds].join(",")}
        <MusicPlaybackActions loadQueue={signal =>
          collectCollectionAudioTracks(pageIds.flatMap(id => byId.get(id) ?? []), { signal, hideNsfw })} />
      {/key}
    {/if}
  </PageHeader>
  {#if error}
    <Alert.Root class="flex flex-wrap items-center justify-between gap-2 p-3">
      <Alert.Description>{error}</Alert.Description>
      <Button size="sm" variant="outline" onclick={() => reload++}>Retry</Button>
    </Alert.Root>
  {/if}
  {#if !error || cards.length}
    <EntityGrid
      bind:this={grid}
      {cards}
      {loading}
      entityKind={ENTITY_KIND.collection}
      prefsKey="playlists"
      emptyTitle="No playlists"
      emptyMessage="Save a playlist from Now Playing or add tracks, albums or artists to a collection."
    />
  {/if}
</section>
