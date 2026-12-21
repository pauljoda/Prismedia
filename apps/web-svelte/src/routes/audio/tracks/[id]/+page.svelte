<script lang="ts">
  import { goto } from "$app/navigation";
  import { page } from "$app/state";
  import { homePlaybackId } from "$lib/entities/home-resume";
  import { getConsumptionState } from "$lib/entities/video-capabilities";
  import { CloudDownload, Info, ListMusic, SlidersHorizontal } from "@lucide/svelte";
  import AudioTrackList from "$lib/components/AudioTrackList.svelte";
  import MusicPlaybackActions from "$lib/components/MusicPlaybackActions.svelte";
  import { trackPlaybackQueue } from "$lib/entities/audio-track-collections";
  import { formatDuration } from "$lib/utils/format";
  import EntityDetailPageState from "$lib/components/entities/EntityDetailPageState.svelte";
  import EntityDetailHeroDates from "$lib/components/entities/EntityDetailHeroDates.svelte";
  import { useEntityDetailPage } from "$lib/components/entities/entity-detail-page-controller.svelte";
  import { fetchEntity, fetchEntityWithChildren, type EntityCardFull } from "$lib/api/entities";
  import { refreshAfterManagedFileRevert } from "$lib/entities/entity-file-management";
  import EntityDetail, {
    type EntityDetailSection,
    type EntityDetailTab,
  } from "$lib/components/entities/EntityDetail.svelte";
  import EntityAcquisitionCard from "$lib/components/acquisitions/EntityAcquisitionCard.svelte";
  import { useEntityAcquisition } from "$lib/components/acquisitions/use-entity-acquisition.svelte";
  import { entityCardToDetailCard, type EntityDetailCardFull, type EntityDetailCredit, type EntityDetailTag } from "$lib/entities/entity-detail";
  import { CREDIT_ROLE, ENTITY_KIND } from "$lib/entities/entity-codes";
  import { resolveEntityHref } from "$lib/entities/entity-routes";
  import { hydrateStandardRelationshipCards } from "$lib/entities/entity-relationship-thumbnails";
  import { entityCardToAudioTrackListItem } from "$lib/entities/audio-track-items";
  import { useAudioPlayback } from "$lib/stores/audio-playback.svelte";

  const playback = useAudioPlayback()!;

  let album = $state.raw<EntityCardFull | null>(null);
  let relationshipCredits = $state<EntityDetailCredit[]>([]);
  let relationshipStudio = $state<EntityDetailCredit | null>(null);
  let relationshipTags = $state<EntityDetailTag[]>([]);

  const detail = useEntityDetailPage<EntityCardFull>({
    loadKey: () => page.params.id ?? "",
    load: async ({ signal }) => {
      const nextTrack = await fetchEntity(page.params.id ?? "", { signal });
      const [relationships, parent] = await Promise.all([
        hydrateStandardRelationshipCards(nextTrack, { signal }),
        nextTrack.parentEntityId
          ? fetchEntityWithChildren(nextTrack.parentEntityId, { signal }).catch(() => null)
          : null,
      ]);
      signal.throwIfAborted();

      // A parent may be unavailable to this account. A directly accessible track still plays.
      album = parent?.kind === ENTITY_KIND.audioLibrary ? parent : null;

      relationshipCredits = relationships.credits;
      relationshipStudio = relationships.studio;
      relationshipTags = relationships.relationshipTags;
      return nextTrack;
    },
    breadcrumbs: (nextTrack) => [
      { label: "Tracks", href: "/tracks" },
      ...(album ? [{ label: album.title, href: resolveEntityHref(ENTITY_KIND.audioLibrary, album.id) }] : []),
      { label: nextTrack.title },
    ],
  });

  const track = $derived(detail.entity);

  const card = $derived.by((): EntityDetailCardFull | null => {
    if (!track) return null;
    const trackCard = entityCardToDetailCard(track);
    const albumCard = album && !trackCard.posterCard?.cover ? entityCardToDetailCard(album) : null;
    return {
      ...trackCard,
      poster: trackCard.poster ?? albumCard?.poster ?? null,
      posterCard: trackCard.posterCard && albumCard?.posterCard?.cover
        ? { ...trackCard.posterCard, cover: albumCard.posterCard.cover }
        : trackCard.posterCard,
      tags: relationshipTags,
      credits: relationshipCredits,
      studio: relationshipStudio,
    };
  });

  const studio = $derived(relationshipStudio);

  const dates = $derived(card?.dates ?? []);

  const trackItem = $derived(track ? entityCardToAudioTrackListItem(track) : null);
  const albumTracks = $derived(trackItem ? trackPlaybackQueue(trackItem, album) : []);
  const context = $derived({
    albumId: album?.id,
    albumTitle: album?.title ?? trackItem?.embeddedAlbum,
    artistName: trackItem?.embeddedArtist,
    coverUrl: card?.posterCard?.cover?.src ?? card?.poster?.src ?? null,
  });
  const acq = useEntityAcquisition({
    entityId: () => track?.id,
    capabilities: () => track?.capabilities,
    onChanged: () => detail.reload({ showLoading: false }),
    onPruned: () => goto("/audio"),
  });
  const fileManagement = {
    onDeleted: () => goto("/audio"),
    onReverted: () => refreshAfterManagedFileRevert(acq, () => detail.reload({ showLoading: false })),
  };
  const detailSections = $derived.by((): EntityDetailSection[] => [
    { id: "tracks", hidden: albumTracks.length < 2 },
    { id: "acquisition" },
  ]);
  const detailTabs = $derived.by((): EntityDetailTab[] => [
    { id: "tracks", label: "Album tracks", count: albumTracks.length, icon: ListMusic, sections: ["tracks"], readOnly: true },
    {
      id: "details",
      label: "Details",
      icon: Info,
      sections: ["description", "tags", "studio", "credits"],
    },
    {
      id: "metadata",
      label: "Metadata",
      icon: SlidersHorizontal,
      sections: ["stats", "dates", "classification", "technical", "source", "links"],
      layout: "grid",
    },
    ...(acq.visible
      ? [{ id: "acquisition", label: "Acquisition", icon: CloudDownload, sections: ["acquisition"] }]
      : []),
  ]);

  let homeResume = homePlaybackId();
  $effect(() => {
    if (!homeResume || track?.id !== homeResume) return;
    homeResume = null;
    if (playback.isCurrent(track.id) && playback.playing) return;
    const saved = getConsumptionState(track.capabilities);
    playTrack(track.id, saved && !saved.completedAt ? saved.resumeSeconds : undefined);
  });

  function playTrack(trackId: string, startSeconds?: number) {
    if (!albumTracks.some((item) => item.id === trackId)) return;
    if (playback.isCurrent(trackId)) {
      if (startSeconds) playback.seek(startSeconds);
      playback.toggle();
      return;
    }
    playback.play(albumTracks, trackId, context, { startSeconds, shuffle: false });
  }
</script>

<svelte:head>
  <title>{track?.title ?? "Audio Track"} · Prismedia</title>
</svelte:head>

<div class="detail-page">
  <EntityDetailPageState
    loadState={detail.loadState}
    errorMessage={detail.errorMessage}
    fallbackError="Failed to load audio track."
    onRetry={detail.retry}
    posterAspect="1 / 1"
  >
  {#if card && track && trackItem}
    <EntityDetail
      acquisition={acq}
      {card}
      onRatingChange={detail.changeRating}
      onFavoriteToggle={detail.toggleFavorite}
      onOrganizedToggle={detail.toggleOrganized}
      onMetadataSave={detail.saveMetadata}
      ratingBusy={detail.ratingBusy}
      peopleLabel="Performers"
      defaultCreditRole={CREDIT_ROLE.artist}
      posterSize="large"
      groupHeroControls
      tabs={detailTabs}
      sections={detailSections}
    >
      {#snippet heroPrimary()}
        <MusicPlaybackActions tracks={albumTracks} {context} startTrackId={track.id} />
      {/snippet}
      {#snippet heroMeta()}
        {#if context.artistName}
          <span class="meta-item">{context.artistName}</span>
        {:else if studio}
          <a href={resolveEntityHref(ENTITY_KIND.studio, studio.id)} class="meta-item is-studio">{studio.title}</a>
        {/if}
        {#if context.albumTitle}
          {#if context.artistName || studio}<span class="meta-sep"></span>{/if}
          {#if album}
            <a href={resolveEntityHref(ENTITY_KIND.audioLibrary, album.id)} class="meta-item is-studio">{album.title}</a>
          {:else}
            <span class="meta-item">{context.albumTitle}</span>
          {/if}
        {/if}
        {#if trackItem.duration}
          {#if context.artistName || studio || context.albumTitle}<span class="meta-sep"></span>{/if}
          <span class="meta-item">{formatDuration(trackItem.duration)}</span>
        {/if}
        <EntityDetailHeroDates {dates} leadingSeparator={Boolean(context.artistName || studio || context.albumTitle || trackItem.duration)} />
      {/snippet}

      {#snippet sectionContent(section)}
        {#if section.id === "tracks"}
          <AudioTrackList
            queueContext={context}
            tracks={albumTracks}
            activeTrackId={playback.currentTrack?.id ?? null}
            isPlaying={playback.playing}
            onPlay={playTrack}
            selectable={false}
            showTrackContext={false}
          />
        {:else if section.id === "acquisition"}
          <EntityAcquisitionCard {acq} entity={track} {fileManagement} />
        {/if}
      {/snippet}
    </EntityDetail>
  {/if}
  </EntityDetailPageState>
</div>

<style>
  .detail-page { display: grid; gap: 1.25rem; padding: 0; max-width: none; margin: 0; }
</style>
