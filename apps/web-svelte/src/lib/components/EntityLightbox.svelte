<script lang="ts">
  import { onMount } from "svelte";
  import {
    getImagesCapability,
    getRatingValue,
    isNsfw as hasNsfwFlag,
    withRatingCapability,
  } from "$lib/api/capabilities";
  import { fetchEntity, type EntityCardFull } from "$lib/api/entities";
  import { updateEntityRating } from "$lib/api/entity-mutations";
  import { ENTITY_KIND } from "$lib/entities/entity-codes";
  import type { EntityThumbnailCard } from "$lib/entities/entity-thumbnail";
  import { lightboxEntityFromCard, type UniversalLightboxEntity } from "./universal-lightbox-media";

  type UniversalLightboxComponent = typeof import("./UniversalLightbox.svelte").default;
  type ImageLightboxDetailsComponent = typeof import("./ImageLightboxDetails.svelte").default;

  /**
   * Opens thumbnail cards in the full-screen viewer, loading each one's full media and details as it comes
   * into view. Mount it while the viewer should be open.
   */
  interface Props {
    /** Cards to step through. May grow or shrink while open; the viewer stays on the same item. */
    cards: EntityThumbnailCard[];
    initialIndex: number;
    onClose: () => void;
    onIndexChange?: (index: number) => void;
    /** Reports a saved rating so the host can update its own cards. */
    onRatingChange?: (entityId: string, rating: number | null) => void;
    /** Position of the first card in a longer list, for the counter. */
    counterStart?: number;
    /** Length of the longer list the cards are part of, for the counter. */
    counterTotal?: number;
    /** Whether stepping past the last card returns to the first. */
    loop?: boolean;
    sharedKey?: string;
  }

  let {
    cards,
    initialIndex,
    onClose,
    onIndexChange,
    onRatingChange,
    counterStart,
    counterTotal,
    loop,
    sharedKey,
  }: Props = $props();

  let Lightbox = $state<UniversalLightboxComponent | null>(null);
  let Details = $state<ImageLightboxDetailsComponent | null>(null);
  let currentId = $state<string | null>(null);
  let hydrated = $state.raw<Record<string, UniversalLightboxEntity>>({});
  let ratings = $state.raw<Record<string, number | null>>({});
  const hydrating = new Set<string>();

  const entities = $derived(cards.map((card) => {
    const entity = hydrated[card.entity.id] ?? lightboxEntityFromCard(card);
    const rating = ratings[card.entity.id];
    return rating === undefined
      ? entity
      : { ...entity, capabilities: withRatingCapability(entity.capabilities, rating), rating };
  }));

  onMount(() => {
    currentId = cards[initialIndex]?.entity.id ?? null;
    void Promise.all([import("./UniversalLightbox.svelte"), import("./ImageLightboxDetails.svelte")])
      .then(([lightbox, details]) => {
        Lightbox = lightbox.default;
        Details = details.default;
      });
  });

  $effect(() => {
    const card = cards.find((candidate) => candidate.entity.id === currentId);
    const kind = card?.entity.kind;
    if (!card || (kind !== ENTITY_KIND.image && kind !== ENTITY_KIND.video)) return;
    if (!hydrated[card.entity.id]) void hydrate(card.entity.id);
  });

  async function hydrate(entityId: string) {
    if (hydrating.has(entityId)) return;
    hydrating.add(entityId);
    try {
      const image = await fetchEntity(entityId);
      // Merge into the latest cache after the await. Fast jumps can resolve out of order.
      hydrated = { ...hydrated, [entityId]: lightboxEntityFromEntity(image) };
    } catch {
      // Keep the grid preview available. Returning to this item retries the original.
    } finally {
      hydrating.delete(entityId);
    }
  }

  function lightboxEntityFromEntity(entity: EntityCardFull): UniversalLightboxEntity {
    const rating = getRatingValue(entity.capabilities);
    return {
      id: entity.id,
      kind: entity.kind,
      title: entity.title,
      capabilities: entity.capabilities,
      coverUrl: getImagesCapability(entity.capabilities)?.coverUrl ?? null,
      isNsfw: hasNsfwFlag(entity.capabilities),
      rating: rating > 0 ? rating : null,
    };
  }

  function showRating(entityId: string, rating: number | null) {
    ratings = { ...ratings, [entityId]: rating };
    onRatingChange?.(entityId, rating);
  }

  async function saveRating(entityId: string, rating: number | null) {
    ratings = { ...ratings, [entityId]: rating };
    await updateEntityRating(entityId, rating);
    onRatingChange?.(entityId, rating);
  }

  function handleIndexChange(index: number) {
    currentId = cards[index]?.entity.id ?? null;
    onIndexChange?.(index);
  }
</script>

{#if entities.length > 0 && Lightbox && Details}
  <Lightbox
    {entities}
    {initialIndex}
    {onClose}
    onIndexChange={handleIndexChange}
    onRatingChange={(entityId, rating) => void saveRating(entityId, rating)}
    {counterStart}
    {counterTotal}
    {loop}
    {sharedKey}
  >
    {#snippet detailsContent(entity: UniversalLightboxEntity)}
      <Details {entity} onRatingChange={showRating} />
    {/snippet}
  </Lightbox>
{/if}
