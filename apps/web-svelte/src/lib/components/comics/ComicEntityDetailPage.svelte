<script lang="ts">
  import { Badge as UiBadge } from "@prismedia/ui-svelte";
  import { goto } from "$app/navigation";
  import { homePlaybackId, resumeComicFromHome } from "$lib/entities/home-resume";
  import {
    BookOpen,
    BookOpenText,
    CloudDownload,
    Images,
    Info,
    LibraryBig,
    SlidersHorizontal,
    Users,
  } from "@lucide/svelte";
  import EntityDetailPageState from "$lib/components/entities/EntityDetailPageState.svelte";
  import EntityDetailHeroDates from "$lib/components/entities/EntityDetailHeroDates.svelte";
  import { useEntityDetailPage } from "$lib/components/entities/entity-detail-page-controller.svelte";
  import EntityDetail, {
    type EntityDetailActionButton,
    type EntityDetailSection,
    type EntityDetailTab,
  } from "$lib/components/entities/EntityDetail.svelte";
  import EntityGrid from "$lib/components/entities/EntityGrid.svelte";
  import EntityGridSection from "$lib/components/entities/EntityGridSection.svelte";
  import MediaProgressPanel from "$lib/components/MediaProgressPanel.svelte";
  import ComicPageThumbnailGrid from "$lib/components/comics/ComicPageThumbnailGrid.svelte";
  import EntityAcquisitionCard from "$lib/components/acquisitions/EntityAcquisitionCard.svelte";
  import { useEntityAcquisition } from "$lib/components/acquisitions/use-entity-acquisition.svelte";
  import { useIdentifyDetailAction } from "$lib/components/identify/use-identify-detail-action.svelte";
  import { getCapability } from "$lib/api/capabilities";
  import { ENTITY_POSITION_CODE } from "$lib/api/generated/codes";
  import { updateEntityProgress } from "$lib/api/consumption";
  import { fetchEntityReaderManifest } from "$lib/api/entity-reader";
  import {
    fetchEntity,
    fetchEntityChildren,
    fetchEntityWithChildren,
    type EntityCardFull,
  } from "$lib/api/entities";
  import {
    entityCardToDetailCard,
    type EntityDetailCardFull,
    type EntityDetailCredit,
    type EntityDetailTag,
  } from "$lib/entities/entity-detail";
  import { refreshAfterManagedFileRevert } from "$lib/entities/entity-file-management";
  import {
    hydrateStandardRelationshipCards,
    thumbnailsToCards,
  } from "$lib/entities/entity-relationship-thumbnails";
  import type { EntityThumbnailCard } from "$lib/entities/entity-thumbnail";
  import { comicReadingAction, readableChapters } from "./comic-reading";
  import type { EntityReaderManifestResponse, EntityThumbnail } from "$lib/api/generated/model";
  import { requestableDirectChildCards } from "$lib/requests/requestable-entity-children";
  import {
    CAPABILITY_KIND,
    CREDIT_ROLE,
    ENTITY_KIND,
  } from "$lib/entities/entity-codes";
  import { PROGRESS_UNIT } from "$lib/api/generated/codes";
  import type { AppBreadcrumb } from "$lib/stores/app-chrome.svelte";
  import { numberValue } from "$lib/utils/format";

  interface Props {
    entityId: string;
    seriesId?: string | null;
  }

  let { entityId, seriesId = null }: Props = $props();

  let parentSeries = $state.raw<EntityCardFull | null>(null);
  let parentVolume = $state.raw<EntityCardFull | null>(null);
  let volumeCards = $state<EntityThumbnailCard[]>([]);
  let installmentCards = $state<EntityThumbnailCard[]>([]);
  let chapters = $state.raw<EntityThumbnail[]>([]);
  let pageManifest = $state.raw<EntityReaderManifestResponse | null>(null);
  let relationshipCredits = $state<EntityDetailCredit[]>([]);
  let relationshipStudio = $state<EntityDetailCredit | null>(null);
  let relationshipTags = $state<EntityDetailTag[]>([]);
  let progressBusy = $state(false);

  const detail = useEntityDetailPage<EntityCardFull>({
    loadKey: () => `${seriesId ?? "root"}:${entityId}`,
    load: ({ signal }) => loadComicEntity(signal),
    breadcrumbs: (nextEntity) => {
      const crumbs: AppBreadcrumb[] = [{ label: "Comics", href: "/comics" }];
      if (nextEntity.kind !== ENTITY_KIND.comicSeries && parentSeries) {
        crumbs.push({ label: parentSeries.title, href: `/comics/${parentSeries.id}` });
      }
      if (nextEntity.kind === ENTITY_KIND.comicInstallment && parentVolume) {
        crumbs.push({
          label: parentVolume.title,
          href: `/comics/${parentSeries?.id ?? seriesId}/volumes/${parentVolume.id}`,
        });
      }
      crumbs.push({ label: nextEntity.title });
      return crumbs;
    },
  });
  const entity = $derived(detail.entity);

  const card = $derived.by((): EntityDetailCardFull | null => {
    if (!entity) return null;
    return {
      ...entityCardToDetailCard(entity),
      tags: relationshipTags,
      credits: relationshipCredits,
      studio: relationshipStudio,
    };
  });
  const dates = $derived(card?.dates ?? []);
  const pageSequence = $derived(
    entity ? getCapability(entity.capabilities, CAPABILITY_KIND.pageSequence) : undefined,
  );
  const installmentMetadata = $derived(
    entity ? getCapability(entity.capabilities, CAPABILITY_KIND.comicInstallmentMetadata) : undefined,
  );
  const installmentLabel = $derived(entity
    ? getCapability(entity.capabilities, CAPABILITY_KIND.position)?.items
      .find((position) => position.code === ENTITY_POSITION_CODE.chapter)?.label?.trim()
    : undefined);
  const seriesMetadata = $derived(
    entity ? getCapability(entity.capabilities, CAPABILITY_KIND.seriesMetadata) : undefined,
  );
  const progress = $derived(
    entity ? getCapability(entity.capabilities, CAPABILITY_KIND.progress) : undefined,
  );
  const reading = $derived(comicReadingAction(
    entity && pageManifest?.pages.length ? entity.id : null, chapters, progress,
  ));
  const completed = $derived(Boolean(progress?.completedAt));
  const progressIndex = $derived(numberValue(progress?.index) ?? 0);
  const progressTotal = $derived(
    pageSequence ? numberValue(pageSequence.pageCount) ?? 0 : chapters.length,
  );
  const progressPositionLabel = $derived.by(() => {
    if (completed) return null;
    if (pageSequence) return progressTotal > 0 ? `Page ${Math.min(progressIndex + 1, progressTotal)} of ${progressTotal}` : null;
    const chapter = chapters.find(item => item.id === reading?.target);
    if (!chapter) return null;
    const volume = volumeCards.find(item => item.entity.id === chapter.parentEntityId);
    return volume ? `${volume.entity.title} · ${chapter.title}` : chapter.title;
  });
  const progressCountLabel = $derived(
    pageSequence
      ? installmentKindLabel(installmentMetadata?.installmentKind)
      : `${chapters.length} release${chapters.length === 1 ? "" : "s"}`,
  );

  // Volume and series entries use the same validated descendant as the
  // detail's Read button. Ignore stale progress pointing outside this scope.
  let homeResume = homePlaybackId();
  $effect(() => {
    if (!homeResume || entity?.id !== homeResume) return;
    homeResume = null;
    if (reading && !reading.reset) void resumeComicFromHome(reading.target, true);
  });

  function readComic() {
    if (reading) openReader(reading.target, reading.reset);
  }

  const identifyAction = useIdentifyDetailAction(() => entity);
  const heroActions = $derived.by((): EntityDetailActionButton[] => {
    const actions: EntityDetailActionButton[] = [];
    if (reading) {
      actions.push({
        id: "read",
        label: reading.label,
        icon: BookOpenText,
        variant: "primary",
        onClick: readComic,
      });
    }
    if (identifyAction.action) actions.push(identifyAction.action);
    return actions;
  });

  const acq = useEntityAcquisition({
    entityId: () => entity?.id,
    capabilities: () => entity?.capabilities,
    childCards: () => requestableDirectChildCards(
      entity?.id,
      [...volumeCards, ...installmentCards],
    ),
    onChanged: refreshEntity,
    onStatusChanged: refreshEntity,
    onPruned: () => goto(entity?.kind === ENTITY_KIND.comicSeries ? "/comics" : `/comics/${parentSeries?.id ?? seriesId}`),
  });
  const fileManagement = {
    onDeleted: () => goto(entity?.kind === ENTITY_KIND.comicSeries ? "/comics" : `/comics/${parentSeries?.id ?? seriesId}`),
    onReverted: () => refreshAfterManagedFileRevert(acq, refreshEntity),
  };

  const detailSections = $derived.by((): EntityDetailSection[] => [
    { id: "credits", label: "Creators", icon: Users },
    { id: "acquisition" },
  ]);
  const detailTabs = $derived.by((): EntityDetailTab[] => [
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
      sections: ["stats", "dates", "positions", "technical", "source", "links"],
      layout: "grid",
    },
    ...(acq.visible
      ? [{ id: "acquisition", label: "Acquisition", icon: CloudDownload, sections: ["acquisition"] }]
      : []),
  ]);

  async function loadComicEntity(signal: AbortSignal): Promise<EntityCardFull> {
    const nextEntity = await fetchEntityWithChildren(entityId, { signal });
    const nextPageSequence = getCapability(nextEntity.capabilities, CAPABILITY_KIND.pageSequence);
    const nextSeries = nextEntity.kind === ENTITY_KIND.comicSeries
      ? nextEntity
      : await fetchEntity(seriesId ?? nextEntity.parentEntityId ?? "", { signal });
    const nextVolume = nextEntity.kind === ENTITY_KIND.comicInstallment
      && nextEntity.parentEntityId
      && nextEntity.parentEntityId !== nextSeries.id
      ? await fetchEntity(nextEntity.parentEntityId, { signal })
      : nextEntity.kind === ENTITY_KIND.comicVolume ? nextEntity : null;

    const volumes = nextEntity.childrenByKind.find(group => group.kind === ENTITY_KIND.comicVolume)?.entities ?? [];
    const directInstallments = nextEntity.childrenByKind.find(group => group.kind === ENTITY_KIND.comicInstallment)?.entities ?? [];
    const [nestedGroups, relationships, nextPageManifest] = await Promise.all([
      fetchEntityChildren(volumes.map(volume => volume.id), { signal }),
      hydrateStandardRelationshipCards(nextEntity, { signal }),
      nextPageSequence
        ? fetchEntityReaderManifest(nextEntity.id, { signal })
        : Promise.resolve(null),
    ]);
    signal.throwIfAborted();
    chapters = readableChapters([...directInstallments, ...nestedGroups.flatMap(group => group.items)]);

    parentSeries = nextSeries;
    parentVolume = nextVolume;
    volumeCards = thumbnailsToCards(volumes, {
      hrefFor: (thumbnail) => `/comics/${nextSeries.id}/volumes/${thumbnail.id}`,
    });
    installmentCards = thumbnailsToCards(directInstallments, {
      hrefFor: (thumbnail) => `/comics/${nextSeries.id}/installments/${thumbnail.id}`,
    });
    pageManifest = nextPageManifest;
    relationshipCredits = relationships.credits;
    relationshipStudio = relationships.studio;
    relationshipTags = relationships.relationshipTags;
    return nextEntity;
  }

  function refreshEntity(): Promise<void> {
    return detail.reload({ showLoading: false });
  }

  function openReader(targetId: string, reset = false) {
    const returnTo = comicReturnHref();
    const params = new URLSearchParams({ returnTo });
    if (reset) params.set("reset", "1");
    void goto(`/entities/${targetId}/reader?${params}`);
  }

  function comicReturnHref(): string {
    return entity?.kind === ENTITY_KIND.comicInstallment
      ? `/comics/${parentSeries?.id ?? seriesId}/installments/${entity.id}`
      : entity?.kind === ENTITY_KIND.comicVolume
        ? `/comics/${parentSeries?.id ?? seriesId}/volumes/${entity.id}`
        : `/comics/${entity?.id ?? seriesId}`;
  }

  async function toggleCompleted(nextCompleted: boolean) {
    if (!entity || progressBusy) return;
    const currentId = pageSequence ? entity.id : nextCompleted ? chapters.at(-1)?.id : reading?.target;
    if (!currentId) return;
    progressBusy = true;
    try {
      await updateEntityProgress(entity.id, {
        currentEntityId: currentId,
        unit: pageSequence ? PROGRESS_UNIT.page : PROGRESS_UNIT.item,
        index: nextCompleted ? progressTotal : progressIndex,
        total: progressTotal,
        mode: pageSequence?.defaultMode ?? progress?.mode,
        completed: nextCompleted,
      });
      await refreshEntity();
    } finally {
      progressBusy = false;
    }
  }

  function startOver() {
    const target = reading?.first;
    if (target) openReader(target, true);
  }

  function installmentKindLabel(kind: string | null | undefined): string | null {
    if (!kind) return null;
    return kind.replaceAll("-", " ").replace(/\b\w/g, (letter) => letter.toUpperCase());
  }
</script>

<svelte:head>
  <title>{entity?.title ?? "Comic"} · Prismedia</title>
</svelte:head>

<div class="comic-detail-page">
  <EntityDetailPageState
    loadState={detail.loadState}
    errorMessage={detail.errorMessage}
    fallbackError="Failed to load comic details."
    onRetry={detail.retry}
  >
    {#if card && entity}
      <EntityDetail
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
        peopleLabel="Creators"
        defaultCreditRole={CREDIT_ROLE.writer}
      >
        {#snippet heroMeta()}
          {#if entity.kind !== ENTITY_KIND.comicSeries && parentSeries}
            <span class="meta-item is-parent">{parentSeries.title}</span>
          {/if}
          {#if entity.kind === ENTITY_KIND.comicInstallment && parentVolume}
            <span class="meta-sep"></span>
            <span class="meta-item">{parentVolume.title}</span>
          {/if}
          <EntityDetailHeroDates
            {dates}
            leadingSeparator={entity.kind !== ENTITY_KIND.comicSeries && Boolean(parentSeries)}
          />
        {/snippet}

        {#snippet heroBadges()}
          {#if installmentMetadata}
            <UiBadge variant="outline">{[installmentKindLabel(installmentMetadata.installmentKind), installmentLabel].filter(Boolean).join(" ")}</UiBadge>
          {/if}
          {#if seriesMetadata?.status}
            <UiBadge variant="outline">{seriesMetadata.status}</UiBadge>
          {/if}
          {#if pageSequence}
            <UiBadge variant="outline">{numberValue(pageSequence.pageCount) ?? 0} pages</UiBadge>
          {/if}
        {/snippet}

        {#snippet sectionContent(section)}
          {#if section.id === "acquisition"}
            <EntityAcquisitionCard
              {acq}
              {entity}
              {fileManagement}
              onCancelled={refreshEntity}
              onImported={refreshEntity}
            />
          {/if}
        {/snippet}
      </EntityDetail>

      {#if reading}
        <section class="progress-section">
          <MediaProgressPanel
            kind="read"
            {completed}
            percent={reading.coverage}
            positionLabel={progressPositionLabel}
            countLabel={progressCountLabel}
            canResume
            started={reading.resuming}
            canStartOver={reading.resuming}
            busy={progressBusy}
            resumeLabel={reading.label}
            onToggleCompleted={toggleCompleted}
            onResume={readComic}
            onStartOver={startOver}
          />
        </section>
      {/if}

      {#if pageManifest && pageManifest.pages.length > 0}
        <EntityGridSection
          title="Pages"
          count={pageManifest.pages.length}
          icon={Images}
          prefsKey={`comic-${entity.id}-pages-section`}
        >
          <ComicPageThumbnailGrid
            entityId={entity.id}
            entityTitle={entity.title}
            pages={pageManifest.pages}
            returnHref={comicReturnHref()}
          />
        </EntityGridSection>
      {/if}

      {#if volumeCards.length > 0}
        <EntityGridSection
          title="Volumes"
          count={volumeCards.length}
          icon={LibraryBig}
          prefsKey={`comic-${entity.id}-volumes-section`}
        >
          <EntityGrid
            cards={volumeCards}
            prefsKey={`comic-${entity.id}-volumes`}
            initialSortBy="position"
            emptyTitle="No volumes"
            emptyMessage="This comic has no collected volumes."
          />
        </EntityGridSection>
      {/if}

      {#if installmentCards.length > 0}
        <EntityGridSection
          title={volumeCards.length > 0 ? "Uncollected releases" : "Releases"}
          count={installmentCards.length}
          icon={BookOpen}
          prefsKey={`comic-${entity.id}-installments-section`}
        >
          <EntityGrid
            cards={installmentCards}
            prefsKey={`comic-${entity.id}-installments`}
            initialSortBy="position"
            emptyTitle="No releases"
            emptyMessage="No released installments are available yet."
          />
        </EntityGridSection>
      {/if}

      {#if entity.kind !== ENTITY_KIND.comicInstallment && volumeCards.length === 0 && installmentCards.length === 0}
        <div class="empty-children">
          <p>No released installments are linked yet.</p>
        </div>
      {/if}
    {/if}
  </EntityDetailPageState>
</div>

<style>
  .comic-detail-page {
    display: grid;
    gap: 1.25rem;
    padding: 0;
  }

  :global(.meta-item) {
    white-space: nowrap;
    font-size: 0.82rem;
  }

  :global(.meta-item.is-parent) {
    color: var(--color-text-accent, #c7c9cc);
  }

  :global(.meta-sep) {
    display: inline-block;
    width: 3px;
    height: 3px;
    margin: 0 0.5rem;
    border-radius: 50%;
    background: var(--color-text-muted, #8a93a6);
    opacity: 0.5;
  }

  .progress-section {
    max-width: 40rem;
  }

  .empty-children {
    display: grid;
    min-height: 8rem;
    place-items: center;
    border: 1px dashed var(--color-border-default);
    border-radius: var(--radius-md);
    color: var(--color-text-muted);
  }

  .empty-children p {
    margin: 0;
  }
</style>
