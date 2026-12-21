<script lang="ts">
  import StatePlaceholder from "$lib/components/StatePlaceholder.svelte";
  import { goto } from "$app/navigation";
  import { page } from "$app/state";
  import { CloudDownload, Disc3, Info, ListMusic, SlidersHorizontal, Users } from "@lucide/svelte";
  import EntityDetailPageState from "$lib/components/entities/EntityDetailPageState.svelte";
  import MusicPlaybackActions from "$lib/components/MusicPlaybackActions.svelte";
  import AudioTrackList from "$lib/components/AudioTrackList.svelte";
  import { useEntityDetailPage } from "$lib/components/entities/entity-detail-page-controller.svelte";
  import { fetchEntityWithChildren, type EntityCardFull } from "$lib/api/entities";
  import { assetUrl } from "$lib/api/orval-fetch";
  import { getCapability } from "$lib/api/capabilities";
  import { refreshAfterManagedFileRevert } from "$lib/entities/entity-file-management";
  import { entityCardToDetailCard, type EntityDetailCardFull, type EntityDetailCredit, type EntityDetailTag } from "$lib/entities/entity-detail";
  import { CAPABILITY_KIND, CREDIT_ROLE, ENTITY_KIND } from "$lib/entities/entity-codes";
  import { resolveEntityHref } from "$lib/entities/entity-routes";
  import {
    hydrateStandardRelationshipCards,
    thumbnailsToCards,
  } from "$lib/entities/entity-relationship-thumbnails";
  import { collectAlbumTracks, tracksFromAudioLibraryDetail, type AudioTrackCollectionResult } from "$lib/entities/audio-track-collections";
  import type { EntityThumbnailCard } from "$lib/entities/entity-thumbnail";
  import { useAudioPlayback, type PlaybackContext } from "$lib/stores/audio-playback.svelte";
  import EntityDetail, {
    type EntityDetailSection,
    type EntityDetailTab,
  } from "$lib/components/entities/EntityDetail.svelte";
  import EntityGrid from "$lib/components/entities/EntityGrid.svelte";
  import EntityAcquisitionCard from "$lib/components/acquisitions/EntityAcquisitionCard.svelte";
  import { useEntityAcquisition } from "$lib/components/acquisitions/use-entity-acquisition.svelte";
  import { requestableDirectChildCards } from "$lib/requests/requestable-entity-children";
  import { useIdentifyDetailAction } from "$lib/components/identify/use-identify-detail-action.svelte";
  const playback = useAudioPlayback()!;

  let albumCards = $state<EntityThumbnailCard[]>([]);
  let relationshipCredits = $state<EntityDetailCredit[]>([]);
  let relationshipTags = $state<EntityDetailTag[]>([]);
  let queue = $state.raw<AudioTrackCollectionResult>({ tracks: [], albumCoverUrls: {} });

  const detail = useEntityDetailPage<EntityCardFull>({
    loadKey: () => page.params.id ?? "",
    load: async ({ signal }) => {
      const nextArtist = await fetchEntityWithChildren(page.params.id ?? "", { signal });
      const albums = nextArtist.childrenByKind.find((group) => group.kind === ENTITY_KIND.audioLibrary)?.entities ?? [];
      const [discography, relationships] = await Promise.all([
        collectAlbumTracks(albums, { signal, groupByAlbum: true }),
        hydrateStandardRelationshipCards(nextArtist, { signal }),
      ]);
      signal.throwIfAborted();

      queue = {
        tracks: [...tracksFromAudioLibraryDetail(nextArtist, false), ...discography.tracks],
        albumCoverUrls: discography.albumCoverUrls,
      };
      albumCards = thumbnailsToCards(albums, {
        hrefFor: (thumbnail) => resolveEntityHref(ENTITY_KIND.audioLibrary, thumbnail.id),
      });
      relationshipCredits = relationships.credits;
      relationshipTags = relationships.relationshipTags;
      return nextArtist;
    },
    breadcrumbs: (artist) => [
      { label: "Artists", href: "/artists" },
      { label: artist.title },
    ],
  });

  const artist = $derived(detail.entity);

  const artistCoverUrl = $derived.by(() => {
    if (!artist) return undefined;
    const images = getCapability(artist.capabilities, CAPABILITY_KIND.images);
    return assetUrl(images?.coverUrl ?? images?.thumbnailUrl) || undefined;
  });

  const card = $derived.by((): EntityDetailCardFull | null => {
    if (!artist) return null;
    return {
      ...entityCardToDetailCard(artist),
      tags: relationshipTags,
      credits: relationshipCredits,
    };
  });

  const identifyAction = useIdentifyDetailAction(() => artist);

  // Monitoring lives in the Acquisition detail tab ("Check for new works" runs the discovery sync
  // now; the page reloads to show any new phantoms). It works for scanned-in and requested artists
  // alike; it needs a provider identity a plugin can track. The same tab also owns the shared
  // per-child controls for albums, so parents do not need a medium-specific monitoring editor.
  const acq = useEntityAcquisition({
    entityId: () => artist?.id,
    capabilities: () => artist?.capabilities,
    childCards: () => requestableDirectChildCards(artist?.id, albumCards),
    onChanged: () => detail.reload({ showLoading: false }),
    onPruned: () => goto("/artists"),
  });
  const fileManagement = {
    onDeleted: () => goto("/artists"),
    onReverted: () => refreshAfterManagedFileRevert(acq, () => detail.reload({ showLoading: false })),
  };

  // Keep description + band members on the main "Details" tab; tuck the metadata cards into a
  // separate "Metadata" tab. Built-in sections come from EntityDetail's core catalog; only
  // the credits label override is declared here.
  const detailSections = $derived.by((): EntityDetailSection[] => [
    { id: "albums", hidden: albumCards.length === 0 },
    { id: "tracks", hidden: queue.tracks.length === 0 },
    { id: "credits", label: "Members", icon: Users },
    { id: "acquisition" },
  ]);
  const detailTabs = $derived.by((): EntityDetailTab[] => [
    { id: "albums", label: "Albums", icon: Disc3, count: albumCards.length, sections: ["albums"], readOnly: true },
    { id: "tracks", label: "Tracks", icon: ListMusic, count: queue.tracks.length, sections: ["tracks"], readOnly: true },
    { id: "details", label: "Details", icon: Info, sections: ["description", "tags", "credits"] },
    { id: "metadata", label: "Metadata", icon: SlidersHorizontal, sections: ["stats", "dates", "classification", "links"], layout: "grid" },
    ...(acq.visible
      ? [{ id: "acquisition", label: "Acquisition", icon: CloudDownload, sections: ["acquisition"] }]
      : []),
  ]);

  function artistContext(): PlaybackContext {
    return {
      artistId: artist?.id ?? null,
      artistName: artist?.title ?? null,
      albumTitle: null,
      coverUrl: artistCoverUrl ?? null,
      albumCoverUrls: queue.albumCoverUrls,
    };
  }

  function playTrack(trackId: string) {
    if (playback.isCurrent(trackId)) playback.toggle();
    else playback.play(queue.tracks, trackId, artistContext(), { shuffle: false });
  }
</script>

<svelte:head>
  <title>{artist?.title ?? "Artist"} · Prismedia</title>
</svelte:head>

<div class="detail-page">
  <EntityDetailPageState
    loadState={detail.loadState}
    errorMessage={detail.errorMessage}
    fallbackError="Failed to load artist."
    onRetry={detail.retry}
    posterAspect="1 / 1"
  >
    {#if card && artist}
    <EntityDetail
      acquisition={acq}
      {card}
      onRatingChange={detail.changeRating}
      onFavoriteToggle={detail.toggleFavorite}
      onOrganizedToggle={detail.toggleOrganized}
      onMetadataSave={detail.saveMetadata}
      ratingBusy={detail.ratingBusy}
      peopleLabel="Members"
      defaultCreditRole={CREDIT_ROLE.artist}
      posterSize="large"
      groupHeroControls
      actionButtons={identifyAction.action ? [identifyAction.action] : []}
      tabs={detailTabs}
      sections={detailSections}
    >
      {#snippet heroPrimary()}
        <MusicPlaybackActions tracks={queue.tracks} context={artistContext()} />
      {/snippet}
      {#snippet heroMeta()}
        {#if albumCards.length > 0}
          <span class="meta-item">{albumCards.length} {albumCards.length === 1 ? "album" : "albums"}</span>
        {/if}
        {#if queue.tracks.length > 0}
          {#if albumCards.length > 0}<span class="meta-sep"></span>{/if}
          <span class="meta-item">{queue.tracks.length} {queue.tracks.length === 1 ? "track" : "tracks"}</span>
        {/if}
      {/snippet}

      {#snippet sectionContent(section)}
        {#if section.id === "albums"}
          <EntityGrid
            dockControls={false}
            entityKind={ENTITY_KIND.audioLibrary}
            cards={albumCards}
            prefsKey={`artist-${artist.id}-albums`}
            emptyTitle="No albums"
            emptyMessage="No albums for this artist."
          />
        {:else if section.id === "tracks"}
          <AudioTrackList
            queueContext={artistContext()}
            tracks={queue.tracks}
            artworkUrls={queue.albumCoverUrls}
            activeTrackId={playback.currentTrack?.id ?? null}
            isPlaying={playback.playing}
            onPlay={playTrack}
            selectable={false}
            groupBySection={false}
          />
        {:else if section.id === "acquisition"}
          <EntityAcquisitionCard
            {acq}
            entity={artist}
            {fileManagement}
            onImported={() => detail.reload({ showLoading: false })}
          />
        {/if}
      {/snippet}
    </EntityDetail>

    {#if albumCards.length === 0 && queue.tracks.length === 0}
      <StatePlaceholder icon={Disc3} title="No albums yet" description="Albums linked to this artist will appear here." />
    {/if}
    {/if}
  </EntityDetailPageState>
</div>

<style>
  .detail-page { display: grid; gap: 1.25rem; padding: 0; max-width: none; margin: 0; }
</style>
