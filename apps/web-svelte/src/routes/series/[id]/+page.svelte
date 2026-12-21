<script lang="ts">
  import { buttonVariants } from "@prismedia/ui-svelte";
  import { useSession } from "$lib/stores/session.svelte";
  import EpisodeOptimization from "$lib/components/assistant/EpisodeOptimization.svelte";
  import StatePlaceholder from "$lib/components/StatePlaceholder.svelte";
  import { goto } from "$app/navigation";
  import { resolve } from "$app/paths";
  import { page } from "$app/state";
  import { Users, Building2, Calendar, CloudDownload, Info, Radar, SlidersHorizontal } from "@lucide/svelte";
  import EntityDetailPageState from "$lib/components/entities/EntityDetailPageState.svelte";
  import { useEntityDetailPage } from "$lib/components/entities/entity-detail-page-controller.svelte";
  import { episodeAvailable } from "$lib/entities/episode-playback";
  import SeriesPlayback from "$lib/components/entities/SeriesPlayback.svelte";
  import EpisodeList from "$lib/components/entities/EpisodeList.svelte";
  import { homePlaybackId } from "$lib/entities/home-resume";
  import type { EntityThumbnail } from "$lib/api/entities";
  import { numberValue } from "$lib/utils/format";
  import { fetchEntityChildReferences, fetchEntityChildren, fetchEntityWithChildren, type EntityCardFull } from "$lib/api/entities";
  import { getCapability } from "$lib/api/capabilities";
  import { refreshAfterManagedFileRevert } from "$lib/entities/entity-file-management";
  import EntityAcquisitionCard from "$lib/components/acquisitions/EntityAcquisitionCard.svelte";
  import { useEntityAcquisition } from "$lib/components/acquisitions/use-entity-acquisition.svelte";
  import { requestableDirectChildCards } from "$lib/requests/requestable-entity-children";
  import { useIdentifyDetailAction } from "$lib/components/identify/use-identify-detail-action.svelte";
  import type { EntityDetailCredit, EntityDetailTag } from "$lib/entities/entity-detail";
  import { entityCardToDetailCard, type EntityDetailCardFull } from "$lib/entities/entity-detail";
  import { getChildIds } from "$lib/entities/entity-children";
  import {
    fetchOrderedEntityThumbnails,
    hydrateStandardRelationshipCards,
    thumbnailsToCards,
  } from "$lib/entities/entity-relationship-thumbnails";
  import type { EntityThumbnailCard } from "$lib/entities/entity-thumbnail";
  import { CAPABILITY_KIND, CREDIT_ROLE, ENTITY_KIND } from "$lib/entities/entity-codes";
  import EntityDetail, {
    type EntityDetailActionButton,
    type EntityDetailSection,
    type EntityDetailTab,
  } from "$lib/components/entities/EntityDetail.svelte";
  import EntityGrid from "$lib/components/entities/EntityGrid.svelte";
  import EntityGridSection from "$lib/components/entities/EntityGridSection.svelte";
  let seasonEpisodeCounts = $state<Record<string, number>>({});
  let seasonCards = $state<EntityThumbnailCard[]>([]);
  let childSeriesCards = $state<EntityThumbnailCard[]>([]);
  let episodeCards = $state<EntityThumbnailCard[]>([]);
  let directEpisodes = $state.raw<EntityThumbnail[]>([]);
  let seasons = $state.raw<EntityThumbnail[]>([]);
  let relationshipCredits = $state<EntityDetailCredit[]>([]);
  let relationshipStudio = $state<EntityDetailCredit | null>(null);
  let relationshipTags = $state<EntityDetailTag[]>([]);
  const homeId = homePlaybackId();
  let episodes = $state.raw<EntityThumbnail[]>([]);

  const session = useSession();
  import { upgradeTabId as optimize } from "$lib/assistant/upgrade-tab";
  const detail = useEntityDetailPage<EntityCardFull>({
    loadKey: () => page.params.id ?? "",
    load: ({ signal }) => loadSeries(signal),
    breadcrumbs: (entity) => [
      { label: "Series", href: resolve("/series") },
      { label: entity.title },
    ],
  });
  const series = $derived(detail.entity);

  const card = $derived.by((): EntityDetailCardFull | null => {
    if (!series) return null;
    return {
      ...entityCardToDetailCard(series),
      tags: relationshipTags,
      credits: relationshipCredits,
      studio: relationshipStudio,
    };
  });

  const identifyAction = useIdentifyDetailAction(() => series);
  const heroActions = $derived.by((): EntityDetailActionButton[] =>
    identifyAction.action ? [identifyAction.action] : []);

  // Following the series and managing its child Entities live in the shared Acquisition detail tab;
  // no season-specific pass or route-local monitoring state is needed.
  const acq = useEntityAcquisition({
    entityId: () => series?.id,
    capabilities: () => series?.capabilities,
    childCards: () => requestableDirectChildCards(
      series?.id,
      [...seasonCards, ...childSeriesCards, ...episodeCards],
    ),
    onChanged: refreshSeries,
    onPruned: () => goto("/series"),
  });
  const fileManagement = {
    onDeleted: () => goto("/series"),
    onReverted: () => refreshAfterManagedFileRevert(acq, refreshSeries),
  };

  const dates = $derived(card?.dates ?? []);
  const airedDate = $derived(
    dates.find((item) => item.code.toLowerCase().replaceAll("-", "") === "firstair") ?? dates[0] ?? null,
  );

  const hasSeasons = $derived(seasonCards.length > 0);
  const hasChildSeries = $derived(childSeriesCards.length > 0);
  const hasEpisodes = $derived(episodeCards.length > 0);
  const seasonCount = $derived(seasonCards.length);
  const totalEpisodeCount = $derived(
    episodeCards.length + Object.values(seasonEpisodeCounts).reduce((total, count) => total + count, 0),
  );
  const seriesProgress = $derived(
    series ? getCapability(series.capabilities, CAPABILITY_KIND.progress) : undefined,
  );
  const contents = $derived.by(() => {
    const tabs: EntityDetailTab[] = [];
    if (hasSeasons) tabs.push({ id: "seasons", label: "Seasons", icon: Calendar, count: seasonCount, sections: ["seasons"], readOnly: true });
    if (hasEpisodes) tabs.push({ id: "episodes", label: hasSeasons ? "Specials" : "Episodes", count: episodeCards.length, sections: ["episodes"], readOnly: true });
    return tabs;
  });
  // Built-in sections come from EntityDetail's core catalog; only label overrides
  // are declared here.
  const detailSections = $derived.by((): EntityDetailSection[] => [
    {
      id: "credits",
      label: "Cast",
      icon: Users,
    },
    ...contents.map(({ id }) => ({ id })),
    { id: "acquisition" },
    { id: optimize },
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
        sections: ["stats", "dates", "classification", "source", "links"],
        layout: "grid",
      },
      ...(session.isAdmin && session.ai?.upgradeReady ? [{ id: optimize, label: "AI Upgrade", readOnly: true, icon: Radar, sections: [optimize] }] : []),
      ...(acq.visible
        ? [{ id: "acquisition", label: "Acquisition", icon: CloudDownload, sections: ["acquisition"] }]
        : []),
    ];
  });

  async function loadSeries(signal: AbortSignal): Promise<EntityCardFull> {
    const nextSeries = await fetchEntityWithChildren(page.params.id ?? "", { signal });
    const seasonIds = getChildIds(nextSeries, ENTITY_KIND.videoSeason);
    const [hydration, groups] = await Promise.all([
      hydrateSeriesThumbnails(nextSeries, signal),
      fetchEntityChildReferences(seasonIds, { signal }),
    ]);
    const grouped = new Map(groups.map(group => [
      group.parentId, group.items.filter(item => item.kind === ENTITY_KIND.videoEpisode),
    ]));
    const ids = seasonIds.flatMap(id => grouped.get(id)?.map(item => item.id) ?? []);
    const progress = getCapability(nextSeries.capabilities, CAPABILITY_KIND.progress);
    const targets = await loadSeasonTargets(ids, seasonIds, progress?.currentEntityId, signal);
    signal.throwIfAborted();
    seasons = hydration.seasons;
    directEpisodes = hydration.episodes;
    seasonEpisodeCounts = Object.fromEntries([...grouped].map(([id, items]) => [id, items.length]));
    episodes = [...targets, ...directEpisodes];
    seasonCards = hydration.seasonCards;
    childSeriesCards = hydration.childSeriesCards;
    episodeCards = hydration.episodeCards;
    relationshipCredits = hydration.relationshipCredits;
    relationshipStudio = hydration.relationshipStudio;
    relationshipTags = hydration.relationshipTags;
    return nextSeries;
  }

  // Most series only need two thumbnails, even when they span hundreds of episodes.
  // Fall back to the ordered hierarchy when the server cursor is stale or unavailable.
  async function loadSeasonTargets(ids: string[], seasonIds: string[], cursor: string | null | undefined, signal: AbortSignal) {
    if (!ids.length) return [];
    const candidates = cursor && ids.includes(cursor) ? [...new Set([ids[0], cursor])] : [ids[0]];
    const targets = await fetchOrderedEntityThumbnails(candidates, { signal });
    const current = targets.at(-1);
    if (targets.length === candidates.length && targets.every(episodeAvailable)
        && current && Number(current.progress ?? 0) < 1 && (!cursor || cursor === current.id)) {
      return targets;
    }
    const groups = await fetchEntityChildren(seasonIds, { signal });
    const byId = new Map(groups.flatMap(group => group.items.map(item => [item.id, item] as const)));
    return ids.map(id => byId.get(id)).filter((item): item is EntityThumbnail => !!item);
  }

  function refreshSeries(): Promise<void> {
    return detail.reload({ showLoading: false });
  }

  async function hydrateSeriesThumbnails(nextSeries: EntityCardFull, signal: AbortSignal) {
    const seasonIds = getChildIds(nextSeries, ENTITY_KIND.videoSeason);
    const childSeriesIds = getChildIds(nextSeries, ENTITY_KIND.videoSeries);
    const episodeIds = getChildIds(nextSeries, ENTITY_KIND.videoEpisode);

    const [
      seasons,
      childSeries,
      episodes,
      relationshipCards,
    ] = await Promise.all([
      fetchOrderedEntityThumbnails(seasonIds, { signal }),
      fetchOrderedEntityThumbnails(childSeriesIds, { signal }),
      fetchOrderedEntityThumbnails(episodeIds, { signal }),
      hydrateStandardRelationshipCards(nextSeries, { signal }),
    ]);

    return {
      seasons, episodes,
      seasonCards: thumbnailsToCards(seasons, {
        hrefFor: (thumbnail) => `/series/${nextSeries.id}/seasons/${thumbnail.id}`,
      }),
      childSeriesCards: thumbnailsToCards(childSeries),
      episodeCards: thumbnailsToCards(episodes, { groupSharedSourceEpisodes: true }),
      relationshipCredits: relationshipCards.credits,
      relationshipStudio: relationshipCards.studio,
      relationshipTags: relationshipCards.relationshipTags,
    };
  }

</script>

<svelte:head>
  <title>{series?.title ?? "Series"} · Prismedia</title>
</svelte:head>

<div class="series-page">
  <EntityDetailPageState
    loadState={detail.loadState}
    errorMessage={detail.errorMessage}
    fallbackError="Failed to load series."
    onRetry={detail.retry}
  >
    {#if card && series}
      <EntityDetail
      acquisition={acq}
      {card}
      onRatingChange={detail.changeRating}
      onFavoriteToggle={detail.toggleFavorite}
      onOrganizedToggle={detail.toggleOrganized}
      onMetadataSave={detail.saveMetadata}
      ratingBusy={detail.ratingBusy}
      posterSize="large"
      tabs={detailTabs}
      initialTabId={page.url.searchParams.get("tab") === optimize ? optimize : undefined}
      sections={detailSections}
      actionButtons={heroActions}
      defaultCreditRole={CREDIT_ROLE.actor}
    >
      {#snippet heroMeta()}
        {#if airedDate}
          <span class="meta-item">
            <span class="meta-item-label">{airedDate.label}</span>
            {airedDate.display}
          </span>
        {/if}
        {#if airedDate && (seasonCount > 0 || totalEpisodeCount > 0)}
          <span class="meta-sep"></span>
        {/if}
        {#if seasonCount > 0}
          <span class="meta-item">{seasonCount} {seasonCount === 1 ? "season" : "seasons"}</span>
        {/if}
        {#if seasonCount > 0 && totalEpisodeCount > 0}
          <span class="meta-sep"></span>
        {/if}
        {#if totalEpisodeCount > 0}
          <span class="meta-item">{totalEpisodeCount} {totalEpisodeCount === 1 ? "episode" : "episodes"}</span>
        {/if}
      {/snippet}

      {#snippet heroPrimary()}
        <SeriesPlayback owner={series} {episodes} {homeId} refresh={refreshSeries}
          seasonNumber={item => numberValue(seasons.find(s => s.id === item.parentEntityId)?.sortOrder)} />
      {/snippet}

      {#snippet sectionContent(section)}
        {#if section.id === "seasons"}
          <EntityGrid cards={seasonCards} prefsKey={`series-${series.id}-seasons`} initialSortBy="position"
            dockControls={false} showPagination={false} emptyTitle="No seasons" emptyMessage="This series has no seasons." />
        {:else if section.id === "episodes"}
          <EpisodeList items={directEpisodes} season={null} currentId={seriesProgress?.currentEntityId} prefsKey={`series-${series.id}-videos`} />
        {:else if section.id === optimize && session.isAdmin && session.ai?.upgradeReady}
          {#key series.id}<EpisodeOptimization seriesId={series.id} />{/key}
        {:else if section.id === "acquisition"}
          {#if session.isAdmin && session.ai?.enabled && session.ai.hasChatModel && !session.ai.upgradeReady}
            <div class="mb-4 flex flex-wrap items-center justify-between gap-3 border-b border-border-subtle pb-4 text-sm">
              <span class="text-text-secondary">Choose a background model to assess this series for AI Upgrade.</span>
              <a class={buttonVariants({ variant: "secondary", size: "sm" })} href={"/settings/assistant?series=" + series.id}>Set up AI Upgrade</a>
            </div>
          {/if}
          <EntityAcquisitionCard
            {acq}
            entity={series}
            {fileManagement}
            onImported={refreshSeries}
          />
        {/if}
      {/snippet}
      </EntityDetail>

    {#if hasChildSeries}
      <EntityGridSection
        title="Sub Series"
        count={childSeriesCards.length}
        icon={Building2}
        prefsKey={`series-${series?.id}-children-section`}
      >
        <EntityGrid
          cards={childSeriesCards}
          prefsKey={`series-${series?.id}-children`}
          emptyTitle="No sub-series"
          emptyMessage="This series has no sub-series."
        />
      </EntityGridSection>
    {/if}

    {#if !hasSeasons && !hasChildSeries && !hasEpisodes}
      <StatePlaceholder icon={Calendar} title="No episodes yet" description="Seasons, episodes, and linked series will appear here." />
    {/if}
    {/if}
  </EntityDetailPageState>
</div>

<style>
  .series-page {
    display: grid;
    gap: 1.25rem;
    padding: 0;
    max-width: none;
    margin: 0;
  }

  /* ── Hero meta items (used inside EntityDetail snippets) ── */

  :global(.meta-item) {
    white-space: nowrap;
    font-size: 0.82rem;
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
