<script lang="ts">
  import { ENTITY_POSITION_CODE } from "$lib/api/generated/codes";
  import StatePlaceholder from "$lib/components/StatePlaceholder.svelte";
  import { goto } from "$app/navigation";
  import { page } from "$app/state";
  import { CloudDownload, Film, Info, SlidersHorizontal, Users } from "@lucide/svelte";
  import EntityDetailPageState from "$lib/components/entities/EntityDetailPageState.svelte";
  import EntityDetailHeroDates from "$lib/components/entities/EntityDetailHeroDates.svelte";
  import { useEntityDetailPage } from "$lib/components/entities/entity-detail-page-controller.svelte";
  import SeriesPlayback from "$lib/components/entities/SeriesPlayback.svelte";
  import EpisodeList from "$lib/components/entities/EpisodeList.svelte";
  import { homePlaybackId } from "$lib/entities/home-resume";
  import type { EntityThumbnail } from "$lib/api/entities";
  import { numberValue } from "$lib/utils/format";
  import { fetchEntity, fetchEntityWithChildren, type EntityCardFull } from "$lib/api/entities";
  import { getCapability } from "$lib/api/capabilities";
  import { refreshAfterManagedFileRevert } from "$lib/entities/entity-file-management";
  import { getChildIds } from "$lib/entities/entity-children";
  import type { EntityDetailCredit, EntityDetailTag } from "$lib/entities/entity-detail";
  import { entityCardToDetailCard, type EntityDetailCardFull } from "$lib/entities/entity-detail";
  import {
    fetchOrderedEntityThumbnails,
    hydrateStandardRelationshipCards,
    thumbnailsToCards,
  } from "$lib/entities/entity-relationship-thumbnails";
  import type { EntityThumbnailCard } from "$lib/entities/entity-thumbnail";
  import { CAPABILITY_KIND, ENTITY_KIND } from "$lib/entities/entity-codes";
  import EntityAcquisitionCard from "$lib/components/acquisitions/EntityAcquisitionCard.svelte";
  import { useEntityAcquisition } from "$lib/components/acquisitions/use-entity-acquisition.svelte";
  import { requestableDirectChildCards } from "$lib/requests/requestable-entity-children";
  import { useIdentifyDetailAction } from "$lib/components/identify/use-identify-detail-action.svelte";
  import EntityDetail, {
    type EntityDetailActionButton,
    type EntityDetailSection,
    type EntityDetailTab,
  } from "$lib/components/entities/EntityDetail.svelte";

  let parentSeries = $state<EntityCardFull | null>(null);
  let episodeCards = $state<EntityThumbnailCard[]>([]);
  let relationshipCredits = $state<EntityDetailCredit[]>([]);
  let relationshipStudio = $state<EntityDetailCredit | null>(null);
  let relationshipTags = $state<EntityDetailTag[]>([]);
  const homeId = homePlaybackId();
  let episodes = $state.raw<EntityThumbnail[]>([]);

  const seriesId = $derived(page.params.id ?? "");
  const seasonId = $derived(page.params.seasonId ?? "");

  const detail = useEntityDetailPage<EntityCardFull>({
    loadKey: () => `${seriesId}:${seasonId}`,
    load: async ({ signal }) => {
      const [seriesDetail, seasonDetail] = await Promise.all([
        fetchEntity(seriesId, { signal }),
        fetchEntityWithChildren(seasonId, { signal }),
      ]);
      const [items, relationships] = await Promise.all([
        loadEpisodeCards(seasonDetail, signal),
        loadSeasonRelationships(seasonDetail, seriesDetail, signal),
      ]);
      signal.throwIfAborted();

      parentSeries = seriesDetail;
      episodes = items;
      episodeCards = thumbnailsToCards(items, { groupSharedSourceEpisodes: true });
      relationshipCredits = relationships.credits;
      relationshipStudio = relationships.studio;
      relationshipTags = relationships.relationshipTags;
      return seasonDetail;
    },
    breadcrumbs: (nextSeason) => [
      { label: "Series", href: "/series" },
      { label: parentSeries?.title ?? "Series", href: `/series/${seriesId}` },
      { label: nextSeason.title },
    ],
  });

  const season = $derived(detail.entity);

  const card = $derived.by((): EntityDetailCardFull | null => {
    if (!season) return null;
    return {
      ...entityCardToDetailCard(season),
      tags: relationshipTags,
      credits: relationshipCredits,
      studio: relationshipStudio,
    };
  });

  const seasonNumber = $derived.by(() => {
    if (!season) return null;
    const pos = getCapability(season.capabilities, CAPABILITY_KIND.position);
    const item = pos?.items.find((p) => p.code === ENTITY_POSITION_CODE.season);
    return item ? Number(item.value) : null;
  });
  const seasonProgress = $derived(
    season ? getCapability(season.capabilities, CAPABILITY_KIND.progress) : undefined,
  );
  const contents = $derived<EntityDetailTab[]>(episodeCards.length ? [{
    id: "episodes", label: "Episodes", icon: Film, count: episodeCards.length, sections: ["episodes"], readOnly: true,
  }] : []);

  const dates = $derived(card?.dates ?? []);
  const identifyAction = useIdentifyDetailAction(() => season);
  const heroActions = $derived.by((): EntityDetailActionButton[] =>
    identifyAction.action ? [identifyAction.action] : []);

  // A phantom season's "Search for release" (a season-pack acquisition) and its acquisition
  // management live in the Acquisition detail tab, exactly like a wanted movie. Episodes ride
  // along so a half-imported season surfaces its missing episodes as a roll-up with a
  // "Search N missing" action, the same way the series page rolls up its seasons.
  const acq = useEntityAcquisition({
    entityId: () => season?.id,
    capabilities: () => season?.capabilities,
    childCards: () => requestableDirectChildCards(season?.id, episodeCards),
    onChanged: () => detail.reload({ showLoading: false }),
    onStatusChanged: () => detail.reload({ showLoading: false }),
    onPruned: () => goto(`/series/${seriesId}`),
  });
  const fileManagement = {
    onDeleted: () => goto(`/series/${seriesId}`),
    onReverted: () => refreshAfterManagedFileRevert(acq, () => detail.reload({ showLoading: false })),
  };

  // Seasons are not relationship owners: tags, studio, and cast belong to the series and
  // are shown here as inherited context only. Editing them on a season would write through
  // to the series via the backend's owner resolution, so the sections are read-only.
  const detailSections = $derived.by((): EntityDetailSection[] => [
    { id: "tags", label: "Tags", editable: false },
    { id: "studio", label: "Studio", editable: false },
    { id: "credits", label: "Cast", icon: Users, editable: false },
    ...contents.map(({ id }) => ({ id })),
    { id: "acquisition" },
  ]);

  const detailTabs = $derived.by((): EntityDetailTab[] => {
    if (!card) return [];
    return [
      ...contents,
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
        sections: ["stats", "dates", "links"],
        layout: "grid",
      },
      ...(acq.visible
        ? [{ id: "acquisition", label: "Acquisition", icon: CloudDownload, sections: ["acquisition"] }]
        : []),
    ];
  });


  async function loadEpisodeCards(
    seasonDetail: EntityCardFull,
    signal: AbortSignal,
  ): Promise<EntityThumbnail[]> {
    return fetchOrderedEntityThumbnails(getChildIds(seasonDetail, ENTITY_KIND.videoEpisode), { signal });
  }

  async function loadSeasonRelationships(
    seasonDetail: EntityCardFull,
    seriesDetail: EntityCardFull,
    signal: AbortSignal,
  ): Promise<Awaited<ReturnType<typeof hydrateStandardRelationshipCards>>> {
    let relationshipCards = await hydrateStandardRelationshipCards(seasonDetail, { signal });
    if (
      !relationshipCards.studio &&
      relationshipCards.credits.length === 0 &&
      relationshipCards.relationshipTags.length === 0
    ) {
      relationshipCards = await hydrateStandardRelationshipCards(seriesDetail, { signal });
    }

    return relationshipCards;
  }
</script>

<svelte:head>
  <title>{season?.title ?? "Season"} · Prismedia</title>
</svelte:head>

<div class="season-page">
  <EntityDetailPageState
    loadState={detail.loadState}
    errorMessage={detail.errorMessage}
    fallbackError="Failed to load season."
    onRetry={detail.retry}
  >
  {#if card && season}
    <EntityDetail
      acquisition={acq}
      {card}
      wantedStatus={acq.acquisition?.summary.status ?? null}
      onRatingChange={detail.changeRating}
      onFavoriteToggle={detail.toggleFavorite}
      onOrganizedToggle={detail.toggleOrganized}
      onMetadataSave={detail.saveMetadata}
      ratingBusy={detail.ratingBusy}
      posterSize="large"
      tabs={detailTabs}
      sections={detailSections}
      actionButtons={heroActions}
    >
      {#snippet heroMeta()}
        {#if parentSeries}
          <span class="meta-item is-studio">{parentSeries.title}</span>
        {/if}
        <EntityDetailHeroDates {dates} leadingSeparator={Boolean(parentSeries)} />
      {/snippet}

      {#snippet heroPrimary()}
        <SeriesPlayback owner={season} {episodes} {homeId} seasonNumber={() => seasonNumber}
          refresh={() => detail.reload({ showLoading: false })} />
      {/snippet}

      {#snippet sectionContent(section)}
        {#if section.id === "episodes"}
          <EpisodeList items={episodes} season={seasonNumber} currentId={seasonProgress?.currentEntityId} prefsKey={`season-${seasonId}-episodes`} />
        {:else if section.id === "acquisition"}
          <EntityAcquisitionCard
            {acq}
            entity={season}
            {fileManagement}
            onCancelled={() => void detail.reload({ showLoading: false })}
            onImported={() => detail.reload({ showLoading: false })}
          />
        {/if}
      {/snippet}
    </EntityDetail>

    {#if !episodeCards.length}
      <StatePlaceholder icon={Film} title="No episodes yet" description="Episodes linked to this season will appear here." />
    {/if}
  {/if}
  </EntityDetailPageState>
</div>

<style>
  .season-page {
    display: grid;
    gap: 1.25rem;
    padding: 0;
    max-width: none;
    margin: 0;
  }

  :global(.meta-item) {
    white-space: nowrap;
    font-size: 0.82rem;
  }

  :global(.meta-item.is-studio) {
    color: var(--color-text-accent, #c7c9cc);
  }

  :global(.meta-sep) {
    display: inline-block;
    width: 3px;
    height: 3px;
    margin: 0 0.5rem;
    background: var(--color-text-muted, #8a93a6);
    opacity: 0.5;
  }



</style>
