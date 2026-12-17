<script lang="ts">
  import EntityActionButton from "$lib/components/entities/EntityActionButton.svelte";
  import StatePlaceholder from "$lib/components/StatePlaceholder.svelte";
  import { goto } from "$app/navigation";
  import { page } from "$app/state";
  import { onMount } from "svelte";
  import { CloudDownload, Images, Info, Layers, SlidersHorizontal } from "@lucide/svelte";
  import EntityDetailPageState from "$lib/components/entities/EntityDetailPageState.svelte";
  import EntityDetailHeroDates from "$lib/components/entities/EntityDetailHeroDates.svelte";
  import { useEntityDetailPage } from "$lib/components/entities/entity-detail-page-controller.svelte";
  import { fetchEntityWithChildren, type EntityCardFull } from "$lib/api/entities";
  import { getGalleryMetadataCapability, withRatingCapability } from "$lib/api/capabilities";
  import { ENTITY_GRID_SORT } from "$lib/entities/entity-grid";
  import { refreshAfterManagedFileRevert } from "$lib/entities/entity-file-management";
  import { getAllChildIds } from "$lib/entities/entity-children";
  import type { EntityDetailCredit, EntityDetailTag } from "$lib/entities/entity-detail";
  import { ENTITY_KIND, type EntityKindCode } from "$lib/entities/entity-codes";
  import { entityCardToDetailCard, type EntityDetailCardFull } from "$lib/entities/entity-detail";
  import { resolveEntityHref } from "$lib/entities/entity-routes";
  import {
    fetchOrderedEntityThumbnails,
    hydrateStandardRelationshipCards,
    thumbnailsToCards,
  } from "$lib/entities/entity-relationship-thumbnails";
  import type { EntityThumbnailCard } from "$lib/entities/entity-thumbnail";
  import EntityDetail, {
    type EntityDetailSection,
    type EntityDetailTab,
  } from "$lib/components/entities/EntityDetail.svelte";
  import EntityAcquisitionCard from "$lib/components/acquisitions/EntityAcquisitionCard.svelte";
  import { useEntityAcquisition } from "$lib/components/acquisitions/use-entity-acquisition.svelte";
  import EntityGrid from "$lib/components/entities/EntityGrid.svelte";
  import EntityLightbox from "$lib/components/EntityLightbox.svelte";
  import { EntityViewingSession } from "$lib/entities/entity-viewing-session";

  let childCards = $state<EntityThumbnailCard[]>([]);
  let relationshipCredits = $state<EntityDetailCredit[]>([]);
  let relationshipStudio = $state<EntityDetailCredit | null>(null);
  let relationshipTags = $state<EntityDetailTag[]>([]);
  let imageGrid = $state<ReturnType<typeof EntityGrid>>();
  let lightboxCards = $state.raw<EntityThumbnailCard[]>([]);
  let lightboxIndex = $state(0);
  const lightboxOpen = $derived(lightboxCards.length > 0);
  const galleryViewingSession = new EntityViewingSession();
  const imageViewingSession = new EntityViewingSession();
  const currentGalleryId = $derived(page.params.id ?? "");

  const detail = useEntityDetailPage<EntityCardFull>({
    loadKey: () => currentGalleryId,
    load: async ({ signal }) => {
      const nextGallery = await fetchEntityWithChildren(currentGalleryId, { signal });
      const [children, relationships] = await Promise.all([
        fetchOrderedEntityThumbnails(getAllChildIds(nextGallery), { signal }),
        hydrateStandardRelationshipCards(nextGallery, { signal }),
      ]);
      signal.throwIfAborted();

      childCards = thumbnailsToCards(children, {
        hrefFor: (thumbnail) => resolveEntityHref(thumbnail.kind, thumbnail.id),
      });
      relationshipCredits = relationships.credits;
      relationshipStudio = relationships.studio;
      relationshipTags = relationships.relationshipTags;
      return nextGallery;
    },
    breadcrumbs: (nextGallery) => [
      { label: "Galleries", href: "/galleries" },
      { label: nextGallery.title },
    ],
  });

  const gallery = $derived(detail.entity);

  $effect(() => {
    if (gallery?.id) {
      galleryViewingSession.open(gallery.id, document.visibilityState === "visible");
    }
  });

  const card = $derived.by((): EntityDetailCardFull | null => {
    if (!gallery) return null;
    return {
      ...entityCardToDetailCard(gallery),
      tags: relationshipTags,
      credits: relationshipCredits,
      studio: relationshipStudio,
    };
  });

  const primaryStudio = $derived(relationshipStudio);
  const galleryMetadata = $derived(
    gallery ? getGalleryMetadataCapability(gallery.capabilities) : undefined,
  );

  const dates = $derived(card?.dates ?? []);
  const acq = useEntityAcquisition({
    entityId: () => gallery?.id,
    capabilities: () => gallery?.capabilities,
    onChanged: () => detail.reload({ showLoading: false }),
    onPruned: () => goto("/galleries"),
  });
  const fileManagement = {
    onDeleted: () => goto("/galleries"),
    onReverted: () => refreshAfterManagedFileRevert(acq, () => detail.reload({ showLoading: false })),
  };
  const imageChildren = $derived(childCards.filter((c) => c.entity.kind === ENTITY_KIND.image));
  const galleryChildren = $derived(childCards.filter((c) => c.entity.kind === ENTITY_KIND.gallery));
  const detailSections = $derived.by((): EntityDetailSection[] => [
    { id: "images", hidden: imageChildren.length === 0 },
    { id: "subgalleries", hidden: galleryChildren.length === 0 },
    { id: "acquisition" },
  ]);
  const detailTabs = $derived.by((): EntityDetailTab[] => [
    { id: "images", label: "Images", icon: Images, count: imageChildren.length, sections: ["images"], readOnly: true },
    { id: "subgalleries", label: "Subgalleries", icon: Layers, count: galleryChildren.length, sections: ["subgalleries"], readOnly: true },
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

  // A gallery is loaded in full. Follow its sort and filters across every grid page.
  const sequence = $derived(imageGrid?.getMatchingCards() ?? imageChildren);

  $effect(() => {
    const currentImage = lightboxOpen ? lightboxCards[lightboxIndex] : undefined;
    if (currentImage?.entity.kind === ENTITY_KIND.image) {
      galleryViewingSession.pause();
      imageViewingSession.open(
        currentImage.entity.id,
        document.visibilityState === "visible",
      );
    } else {
      imageViewingSession.close();
      if (document.visibilityState === "visible") galleryViewingSession.resume();
    }
  });

  onMount(() => {
    const heartbeat = window.setInterval(() => {
      if (lightboxOpen) imageViewingSession.heartbeat();
      else galleryViewingSession.heartbeat();
    }, 15_000);
    const handleVisibilityChange = () => {
      const activeSession = lightboxOpen ? imageViewingSession : galleryViewingSession;
      if (document.visibilityState === "visible") activeSession.resume();
      else activeSession.pause();
    };
    document.addEventListener("visibilitychange", handleVisibilityChange);
    return () => {
      window.clearInterval(heartbeat);
      document.removeEventListener("visibilitychange", handleVisibilityChange);
      galleryViewingSession.close();
      imageViewingSession.close();
    };
  });

  function openImageLightbox(card: EntityThumbnailCard) {
    const index = sequence.findIndex((item) => item.entity.id === card.entity.id);
    if (index < 0) return;
    lightboxCards = sequence;
    lightboxIndex = index;
  }

  function closeLightbox() {
    lightboxCards = [];
    lightboxIndex = 0;
  }

  function updateLightboxCardRating(entityId: string, value: number | null) {
    childCards = childCards.map((childCard) =>
      childCard.entity.id === entityId
        ? {
            ...childCard,
            entity: {
              ...childCard.entity,
              capabilities: withRatingCapability(childCard.entity.capabilities, value),
            },
          }
        : childCard,
    );
  }
</script>

<svelte:head>
  <title>{gallery?.title ?? "Gallery"} · Prismedia</title>
</svelte:head>

<div class="detail-page">
  <EntityDetailPageState
    loadState={detail.loadState}
    errorMessage={detail.errorMessage}
    fallbackError="Failed to load gallery."
    onRetry={detail.retry}
  >
  {#if card && gallery}
    <EntityDetail
      {card}
      onRatingChange={detail.changeRating}
      onFavoriteToggle={detail.toggleFavorite}
      onOrganizedToggle={detail.toggleOrganized}
      onMetadataSave={detail.saveMetadata}
      ratingBusy={detail.ratingBusy}
      peopleLabel="People"
      posterSize="large"
      groupHeroControls
      managementMenuLabel="Manage gallery"
      tabs={detailTabs}
      sections={detailSections}
    >
      {#snippet heroPrimary()}
        {#if sequence.length > 0}
          <EntityActionButton
            icon={Images}
            label={sequence.length === 1 ? "View image" : "View images"}
            variant="primary"
            class="w-full md:w-auto"
            onClick={() => openImageLightbox(sequence[0])}
          />
        {/if}
      {/snippet}

      {#snippet heroMeta()}
        {#if imageChildren.length}
          <span class="meta-item">{imageChildren.length.toLocaleString()} {imageChildren.length === 1 ? "image" : "images"}</span>
        {/if}
        {#if galleryChildren.length}
          {#if imageChildren.length}<span class="meta-sep"></span>{/if}
          <span class="meta-item">{galleryChildren.length.toLocaleString()} {galleryChildren.length === 1 ? "subgallery" : "subgalleries"}</span>
        {/if}
        {#if primaryStudio}
          {#if childCards.length}<span class="meta-sep"></span>{/if}
          <a href={resolveEntityHref(primaryStudio.kind as EntityKindCode, primaryStudio.id)} class="meta-item is-studio">{primaryStudio.title}</a>
        {/if}
        {#if galleryMetadata?.galleryType}
          {#if primaryStudio || childCards.length}<span class="meta-sep"></span>{/if}
          <span class="meta-item capitalize">{galleryMetadata.galleryType}</span>
        {/if}
        <EntityDetailHeroDates {dates} leadingSeparator={Boolean(childCards.length || primaryStudio || galleryMetadata?.galleryType)} />
      {/snippet}

      {#snippet sectionContent(section)}
        {#if section.id === "images"}
          <EntityGrid
            bind:this={imageGrid}
            cards={imageChildren}
            entityKind={ENTITY_KIND.image}
            initialSortBy={ENTITY_GRID_SORT.position}
            prefsKey={`gallery-${gallery.id}-images`}
            initialMediaWall
            dockControls={false}
            enableFeedView
            onCardActivate={openImageLightbox}
          />
        {:else if section.id === "subgalleries"}
          <EntityGrid
            cards={galleryChildren}
            entityKind={ENTITY_KIND.gallery}
            prefsKey={`gallery-${gallery.id}-children`}
            dockControls={false}
          />
        {:else if section.id === "acquisition"}
          <EntityAcquisitionCard {acq} entity={gallery} {fileManagement} />
        {/if}
      {/snippet}
    </EntityDetail>

    {#if childCards.length === 0}
      <StatePlaceholder icon={Layers} title="This gallery is empty" description="Images and nested galleries will appear here." />
    {/if}
  {/if}
  </EntityDetailPageState>
</div>

{#if lightboxOpen}
  <EntityLightbox
    cards={lightboxCards}
    initialIndex={lightboxIndex}
    onClose={closeLightbox}
    onIndexChange={(index) => (lightboxIndex = index)}
    onRatingChange={updateLightboxCardRating}
    sharedKey={`gallery-${gallery?.id ?? "detail"}`}
  />
{/if}

<style>
  .detail-page {
    display: grid;
    gap: 1.25rem;
    padding: 0;
    max-width: none;
    margin: 0;
  }

  :global(.meta-item) { white-space: nowrap; font-size: 0.82rem; }
  :global(.meta-item.is-studio) { color: var(--color-text-accent, #c7c9cc); text-decoration: none; transition: opacity 0.15s; }
  :global(.meta-item.is-studio:hover) { opacity: 0.8; }
  :global(.meta-sep) { display: inline-block; width: 3px; height: 3px; margin: 0 0.5rem; background: var(--color-text-muted, #8a93a6); opacity: 0.5; }



</style>
