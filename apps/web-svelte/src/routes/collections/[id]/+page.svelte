<script lang="ts">
  import { Badge as UiBadge } from "@prismedia/ui-svelte";
  import { COLLECTION_COVER_MODE, COLLECTION_ITEM_SOURCE, COLLECTION_MODE, THUMBNAIL_HOVER_KIND } from "$lib/api/generated/codes";
  import { goto } from "$app/navigation";
  import { resolve } from "$app/paths";
  import { page } from "$app/state";
  import { Button, Tabs } from "@prismedia/ui-svelte";
  import {
    Layers,
    Music,
    RefreshCw,
    SlidersHorizontal,
    Trash2,
    X,
  } from "@lucide/svelte";
  import EntityDetailPageState from "$lib/components/entities/EntityDetailPageState.svelte";
  import { useEntityDetailPage } from "$lib/components/entities/entity-detail-page-controller.svelte";
  import ConfirmDialog from "$lib/components/entities/ConfirmDialog.svelte";
  import {
    updateEntityRating,
    updateEntityMetadata,
  } from "$lib/api/entity-mutations";
  import {
    deleteCollection,
    fetchCollectionItems,
    refreshCollection,
    reorderCollectionItems,
    removeCollectionItems,
  } from "$lib/api/collections";
  import {
    getCollectionConfigurationCapability,
    getCoverSelectionCapability,
  } from "$lib/api/capabilities";
  import { fetchEntity, type EntityCardFull } from "$lib/api/entities";
  import { ENTITY_KIND } from "$lib/entities/entity-codes";
  import {
    collectCollectionAudioTracks,
    isAudioCollectionMemberKind,
  } from "$lib/entities/audio-track-collections";
  import type { AudioTrackListItemDto } from "$lib/entities/media-view-models";
  import { entityCardToDetailCard, type EntityDetailCardFull } from "$lib/entities/entity-detail";
  import { entityCardToThumbnailCard } from "$lib/entities/entity-grid";
  import type { EntityThumbnailCard } from "$lib/entities/entity-thumbnail";
  import type { EntityGridBulkAction } from "$lib/entities/entity-grid";
  import type { CollectionItem } from "$lib/collections/models";
  import { getEntityHref } from "$lib/components/collections/collection-item-helpers";
  import EntityDetail, {
    type EntityDetailActionButton,
  } from "$lib/components/entities/EntityDetail.svelte";
  import MusicPlaybackActions from "$lib/components/MusicPlaybackActions.svelte";
  import { clearEntityIndexPageCache } from "$lib/components/entities/entity-index-page.svelte";
  import EntityGrid from "$lib/components/entities/EntityGrid.svelte";
  import AudioTrackList from "$lib/components/AudioTrackList.svelte";
  import { useAudioPlayback, type PlaybackContext } from "$lib/stores/audio-playback.svelte";

  type CollectionBodyTab = "items" | "audio";

  const playback = useAudioPlayback()!;

  let collectionItems = $state.raw<CollectionItem[]>([]);
  let itemCards = $state<EntityThumbnailCard[]>([]);
  let refreshBusy = $state(false);
  let deleteBusy = $state(false);
  let deleteDialogOpen = $state(false);
  let savingMembers = $state(false);
  let loadedId = "";
  let audioLoadFailed = $state(false);
  let itemMutationError = $state<string | null>(null);
  let activeBodyTab = $state<CollectionBodyTab>("items");
  let audioTrackItems = $state.raw<AudioTrackListItemDto[]>([]);
  let audioAlbumCoverUrls = $state<Record<string, string | null | undefined>>({});

  const detail = useEntityDetailPage<EntityCardFull>({
    loadKey: () => page.params.id ?? "",
    load: ({ signal, nsfwMode }) => loadCollection(signal, nsfwMode === "off"),
    breadcrumbs: (entity) => [
      { label: "Collections", href: "/collections" },
      { label: entity.title },
    ],
  });
  const collection = $derived(detail.entity);

  const card = $derived.by((): EntityDetailCardFull | null => {
    if (!collection) return null;
    const detailCard = entityCardToDetailCard(collection);
    return {
      ...detailCard,
      posterCard: collectionPosterCard(detailCard),
    };
  });
  const collectionConfiguration = $derived(
    collection ? getCollectionConfigurationCapability(collection.capabilities) : undefined,
  );
  const canEditCollection = $derived(collectionConfiguration?.canEdit === true);
  const canManuallyCurate = $derived(canEditCollection && collectionConfiguration?.mode !== COLLECTION_MODE.dynamic);
  const canRefreshRules = $derived(
    canEditCollection && (collectionConfiguration?.mode === COLLECTION_MODE.dynamic || collectionConfiguration?.mode === COLLECTION_MODE.hybrid),
  );
  const hasAudioMembers = $derived(collectionItems.some((item) => isAudioCollectionMemberKind(item.entityType)));
  const musicOnly = $derived(hasAudioMembers && collectionItems.every(item => isAudioCollectionMemberKind(item.entityType)));
  const directTracksOnly = $derived(musicOnly && collectionItems.every(item => item.entityType === ENTITY_KIND.audioTrack));
  const canEditPlaylist = $derived(canEditCollection && collectionConfiguration?.mode === COLLECTION_MODE.manual &&
    directTracksOnly && !savingMembers);
  const canArrange = $derived(canEditPlaylist && collectionItems.length === audioTrackItems.length);
  const manualMembers = $derived(new Set(collectionItems
    .filter(item => item.source === COLLECTION_ITEM_SOURCE.manual)
    .map(item => item.entityId)));
  const activeIndex = $derived(playback.matchesQueue(audioTrackItems)
    ? playback.order[playback.position]
    : audioTrackItems.findIndex(track => track.id === playback.currentTrack?.id));
  const totalMinutes = $derived(Math.floor(audioTrackItems.reduce((total, track) => total + (track.duration ?? 0), 0) / 60));

  // Route-level grid bulk action. Selected cards expose entity ids, so the
  // handler maps them back to the collection item ids the remove endpoint
  // expects. Only manual/hybrid collections can drop members.
  const itemBulkActions = $derived.by((): EntityGridBulkAction[] => {
    if (!canManuallyCurate || savingMembers) return [];
    return [
      {
        id: "remove-from-collection",
        label: "Remove from Collection",
        tone: "danger",
        isAvailable: ids => ids.every(id => manualMembers.has(id)),
        onRun: (selectedIds) => void removeSelectedItems(selectedIds),
      },
    ];
  });
  const heroActions = $derived.by((): EntityDetailActionButton[] => {
    if (!card) return [];
    return [
      {
        id: "edit-rules",
        label: "Edit Rules",
        icon: SlidersHorizontal,
        href: `/collections/${card.entity.id}/edit`,
        ariaLabel: "Edit collection rules",
        title: "Edit collection rules",
        hidden: !canEditCollection,
      },
      {
        id: "refresh-dynamic-items",
        label: "Refresh",
        icon: RefreshCw,
        iconClass: refreshBusy ? "h-3.5 w-3.5 animate-spin" : "h-3.5 w-3.5",
        disabled: refreshBusy,
        hidden: !canRefreshRules,
        ariaLabel: "Refresh dynamic items",
        title: "Refresh dynamic items",
        onClick: refreshDynamicItems,
      },
      {
        id: "delete-collection",
        label: "Delete",
        icon: Trash2,
        disabled: deleteBusy,
        variant: "danger",
        ariaLabel: "Delete collection",
        title: "Delete collection",
        onClick: handleDeleteCollection,
        hidden: !canEditCollection,
      },
    ];
  });

  async function loadCollection(signal: AbortSignal, hideNsfw: boolean): Promise<EntityCardFull> {
    const id = page.params.id ?? "";
    const [nextCollection, nextItems] = await Promise.all([
      fetchEntity(id, { signal, hideNsfw }),
      fetchCollectionItems(id, { signal, hideNsfw }),
    ]);
    const audio = await collectCollectionAudioTracks(nextItems, { signal, hideNsfw }).catch(() => null);
    signal.throwIfAborted();

    collectionItems = nextItems;
    itemCards = nextItems
      .map((item) => item.entity
        ? entityCardToThumbnailCard(item.entity, getEntityHref(item, `/collections/${id}`))
        : null)
      .filter((card): card is EntityThumbnailCard => Boolean(card));
    audioTrackItems = audio?.tracks ?? [];
    audioAlbumCoverUrls = audio?.albumCoverUrls ?? {};
    audioLoadFailed = !audio;
    if (loadedId !== id) {
      activeBodyTab = musicOnly && audioTrackItems.length ? "audio" : "items";
      loadedId = id;
      itemMutationError = null;
    } else if (!hasAudioMembers || audioLoadFailed) activeBodyTab = "items";
    return nextCollection;
  }

  async function handleTrackRatingChange(trackId: string, value: number | null) {
    const previousTrackItems = audioTrackItems;
    audioTrackItems = audioTrackItems.map((track) =>
      track.id === trackId ? { ...track, rating: value } : track,
    );

    try {
      await updateEntityRating(trackId, value);
    } catch (err) {
      audioTrackItems = previousTrackItems;
      console.warn("Unable to update collection audio track rating", err);
    }
  }

  async function handleTrackRename(track: AudioTrackListItemDto, title: string) {
    const previousTrackItems = audioTrackItems;
    audioTrackItems = audioTrackItems.map((item) =>
      item.id === track.id ? { ...item, title } : item,
    );

    try {
      await updateEntityMetadata(track.id, {
        fields: ["title"],
        patch: {
          title,
          description: null,
          externalIds: {},
          urls: [],
          tags: [],
          studio: null,
          credits: [],
          dates: {},
          stats: {},
          positions: {},
          classification: null,
        },
      }, { kind: ENTITY_KIND.audioTrack });
    } catch (err) {
      audioTrackItems = previousTrackItems;
      throw err;
    }
  }

  function collectionPlaybackContext(): PlaybackContext {
    return {
      albumTitle: null,
      artistName: null,
      coverUrl: card?.posterCard?.cover?.src ?? null,
      albumCoverUrls: audioAlbumCoverUrls,
    };
  }

  function playTrack(trackId: string, index: number) {
    if (index === activeIndex && playback.isCurrent(trackId)) playback.toggle();
    else playback.play(audioTrackItems, trackId, collectionPlaybackContext(), { shuffle: false, startIndex: index });
  }

  async function moveTrack(index: number, offset: number) {
    if (!collection || !canArrange) return;
    const ids = collectionItems.map(item => item.id);
    const destination = index + offset;
    if (!ids[index] || !ids[destination]) return;
    [ids[index], ids[destination]] = [ids[destination]!, ids[index]!];
    savingMembers = true;
    itemMutationError = null;
    const id = collection.id;
    try {
      const result = await reorderCollectionItems(id, ids);
      if (result.count < ids.length) throw new Error("Couldn’t reorder this playlist.");
      clearEntityIndexPageCache();
      if (page.params.id === id) await detail.reload({ showLoading: false });
    } catch {
      if (page.params.id === id) itemMutationError = "Couldn’t reorder this playlist. Try again.";
    } finally {
      savingMembers = false;
    }
  }

  function collectionPosterCard(detailCard: EntityDetailCardFull): EntityThumbnailCard | null {
    if (detailCard.posterCard?.cover) return detailCard.posterCard;

    const cardsWithCovers = itemCards.filter((item) => item.cover);
    if (cardsWithCovers.length === 0) return detailCard.posterCard;

    const coverSelection = collection ? getCoverSelectionCapability(collection.capabilities) : undefined;
    const selectedItem = coverSelection?.entityId
      ? cardsWithCovers.find((item) => item.entity.id === coverSelection.entityId)
      : null;
    const primaryItem = selectedItem ?? cardsWithCovers[0];

    if (collectionConfiguration?.coverMode === COLLECTION_COVER_MODE.item) {
      return {
        ...primaryItem,
        hover: { kind: THUMBNAIL_HOVER_KIND.none },
        href: undefined,
      };
    }

    const mosaicAssets = cardsWithCovers
      .map((item) => item.cover)
      .filter((cover): cover is NonNullable<EntityThumbnailCard["cover"]> => Boolean(cover))
      .slice(0, 5);

    return {
      ...(detailCard.posterCard ?? primaryItem),
      cover: primaryItem.cover,
      fit: "cover",
      hover: mosaicAssets.length > 1
        ? { kind: THUMBNAIL_HOVER_KIND.imageSequence, assets: mosaicAssets }
        : { kind: THUMBNAIL_HOVER_KIND.none },
      href: undefined,
    };
  }

  async function removeSelectedItems(entityIds: string[]) {
    if (!collection || !canManuallyCurate || savingMembers || !entityIds.length ||
      !entityIds.every(id => manualMembers.has(id))) return;
    const selected = new Set(entityIds);
    const itemIds = collectionItems
      .filter((item) => selected.has(item.entityId))
      .map((item) => item.id);
    if (itemIds.length === 0) return;
    savingMembers = true;
    itemMutationError = null;
    try {
      const removed = await removeCollectionItems(collection.id, itemIds);
      if (removed.count !== itemIds.length) throw new Error("Couldn’t remove every item. Refresh the collection.");
      clearEntityIndexPageCache();
      await detail.reload({ showLoading: false });
    } catch (err) {
      itemMutationError = err instanceof Error ? err.message : "Failed to remove items.";
    } finally {
      savingMembers = false;
    }
  }

  async function refreshDynamicItems() {
    if (!collection || refreshBusy) return;
    refreshBusy = true;
    itemMutationError = null;
    try {
      await refreshCollection(collection.id);
      await detail.reload({ showLoading: false });
    } catch (err) {
      itemMutationError = err instanceof Error ? err.message : "Failed to refresh collection.";
    } finally {
      refreshBusy = false;
    }
  }

  function handleDeleteCollection() {
    if (!collection || deleteBusy) return;
    deleteDialogOpen = true;
  }

  async function confirmDeleteCollection() {
    if (!collection || deleteBusy) return;
    deleteBusy = true;
    try {
      await deleteCollection(collection.id);
      clearEntityIndexPageCache();
      await goto(resolve("/collections"));
    } catch (err) {
      itemMutationError = err instanceof Error ? err.message : "Failed to delete collection.";
    } finally {
      deleteBusy = false;
    }
  }
</script>

<svelte:head>
  <title>{collection?.title ?? "Collection"} · Prismedia</title>
</svelte:head>

<div class="grid gap-5">
  <EntityDetailPageState
    loadState={detail.loadState}
    errorMessage={detail.errorMessage}
    fallbackError="Failed to load collection."
    onRetry={detail.retry}
  >
    {#if card && collection}
      <EntityDetail
      {card}
      onRatingChange={detail.changeRating}
      onFavoriteToggle={detail.toggleFavorite}
      onOrganizedToggle={canEditCollection ? detail.toggleOrganized : undefined}
      onMetadataSave={canEditCollection ? detail.saveMetadata : undefined}
      ratingBusy={detail.ratingBusy}
      posterSize="large"
      standaloneMetadataSectionIds={[]}
      actionButtons={heroActions}
      managementMenuLabel="Manage collection"
    >
      {#snippet heroPrimary()}
        <MusicPlaybackActions tracks={audioTrackItems} context={collectionPlaybackContext()} />
      {/snippet}
      {#snippet heroMeta()}
        {#if audioTrackItems.length}
          <span class="meta-item">{audioTrackItems.length} {audioTrackItems.length === 1 ? "track" : "tracks"}</span>
          {#if totalMinutes}
            <span class="meta-sep"></span>
            <span class="meta-item">{totalMinutes} min</span>
          {/if}
        {:else if itemCards.length}
          <span class="meta-item">{itemCards.length} {itemCards.length === 1 ? "item" : "items"}</span>
        {/if}
      {/snippet}

      {#snippet heroBadges()}
        {#if collectionConfiguration?.mode === COLLECTION_MODE.dynamic}
          <UiBadge variant="outline">Dynamic</UiBadge>
        {:else if collectionConfiguration?.mode === COLLECTION_MODE.hybrid}
          <UiBadge variant="outline">Hybrid</UiBadge>
        {/if}
        {#if collectionConfiguration?.isShared}
          <UiBadge variant="outline">Shared</UiBadge>
        {/if}
      {/snippet}

      </EntityDetail>

    {#if audioLoadFailed}
      <div class="flex flex-wrap items-center gap-3 text-sm text-text-secondary" role="alert">
        Couldn’t load tracks for this collection.
        <Button variant="outline" size="sm" onclick={detail.retry}>Retry</Button>
      </div>
    {/if}
    {#if itemMutationError}
      <div class="flex items-center justify-between gap-3 rounded-sm border border-error/50 bg-surface-2 px-4 py-3 text-[0.75rem] text-error-text">
        <span>{itemMutationError}</span>
        <Button
          type="button"
          variant="ghost"
          size="icon"
          onclick={() => (itemMutationError = null)}
          class="h-7 w-7 shrink-0 border border-border-subtle bg-surface-3 text-text-muted hover:text-text-primary"
          aria-label="Dismiss collection item error"
        >
          <X class="h-3 w-3" />
        </Button>
      </div>
    {/if}

    <Tabs.Root value={activeBodyTab} onValueChange={value => { if (value === "items" || value === "audio") activeBodyTab = value; }} class="gap-4">
    {#if hasAudioMembers && !audioLoadFailed}
      <Tabs.List aria-label="Collection views">
        <Tabs.Trigger value="items">
          <Layers class="h-3.5 w-3.5" />
          {musicOnly ? "Items" : `Items · ${itemCards.length}`}
        </Tabs.Trigger>
        <Tabs.Trigger value="audio">
          <Music class="h-3.5 w-3.5" />
          {musicOnly ? "Tracks" : `Tracks · ${audioTrackItems.length}`}
        </Tabs.Trigger>
      </Tabs.List>
    {/if}

    <Tabs.Content value="items">
    {#if activeBodyTab === "items"}
      {#if itemCards.length > 0}
        <section class="grid gap-3">
          {#if !hasAudioMembers}
            <h2 class="m-0 font-heading text-[1rem] font-semibold text-text-primary flex items-center gap-2">
              <Layers class="h-4 w-4 text-text-muted" />
              Items
            </h2>
          {/if}
          <EntityGrid
            cards={itemCards}
            prefsKey={`collection-${collection?.id}-items`}
            bulkActions={itemBulkActions}
            emptyTitle="Empty collection"
            emptyMessage="This collection has no items."
          />
        </section>
      {:else}
        <div class="surface-well p-8 text-center text-[0.8125rem] text-text-muted">
          <p class="m-0">This collection is empty.</p>
        </div>
      {/if}
    {/if}
    </Tabs.Content>
    <Tabs.Content value="audio">
    {#if activeBodyTab === "audio" && hasAudioMembers}
      <section class="grid gap-3">
        {#if directTracksOnly && collectionItems.length > audioTrackItems.length}
          <p class="text-sm text-text-muted">{collectionItems.length - audioTrackItems.length} unavailable · See Items for the full playlist.</p>
        {/if}
        {#if audioTrackItems.length > 0}
          <AudioTrackList
            queueContext={collectionPlaybackContext()}
            artworkUrls={audioAlbumCoverUrls}
            groupBySection={false}
            {activeIndex}
            bulkActions={directTracksOnly ? itemBulkActions : []}
            onMove={canArrange ? moveTrack : undefined}
            onRemove={canEditPlaylist ? id => removeSelectedItems([id]) : undefined}
            tracks={audioTrackItems}
            activeTrackId={playback.currentTrack?.id ?? null}
            isPlaying={playback.playing}
            onPlay={playTrack}
            onRatingChange={handleTrackRatingChange}
            onRename={handleTrackRename}
          />
        {:else}
          <div class="surface-well p-8 text-center text-[0.8125rem] text-text-muted">
            <p class="m-0">No playable tracks in this collection.</p>
          </div>
        {/if}
      </section>
    {/if}
    </Tabs.Content>
    </Tabs.Root>
    {/if}
  </EntityDetailPageState>
</div>

<ConfirmDialog
  open={deleteDialogOpen}
  title={`Delete ${collection?.title ?? "collection"}?`}
  message="This permanently removes the collection. Its media remains in your libraries."
  confirmLabel="Delete collection"
  danger
  onConfirm={confirmDeleteCollection}
  onClose={() => (deleteDialogOpen = false)}
/>
