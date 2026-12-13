<script lang="ts">
  import { untrack } from "svelte";
  import EntityLightbox from "$lib/components/EntityLightbox.svelte";
  import { clearEntityIndexPageCache } from "$lib/components/entities/entity-index-page.svelte";
  import { entityCardToThumbnailCard } from "$lib/entities/entity-grid";
  import { PHOTO_PAGE_SIZE, type PhotoTimelineStore } from "$lib/photos/photo-timeline.svelte";

  /** The full-screen viewer over a timeline. It loads further photos while moving through them. */
  interface Props {
    store: PhotoTimelineStore;
    /** Called with the position of the last photo, before the timeline catches up with changes. */
    onClosed?: (index: number) => void;
  }

  let { store, onClosed }: Props = $props();

  let index = $state<number | null>(null);
  const viewed = new Set<number>();

  const loaded = $derived(index === null ? null : store.loadedAround(index));
  const cards = $derived(loaded?.photos.map((photo) => entityCardToThumbnailCard(photo)) ?? []);

  $effect(() => {
    if (index === null) return;
    const around = index;
    untrack(() => void store.ensurePhotos(around - PHOTO_PAGE_SIZE, around + PHOTO_PAGE_SIZE + 1));
  });

  /** Opens the photo at a position in the timeline. */
  export function open(position: number) {
    viewed.clear();
    store.hold();
    index = position;
  }

  function track(offset: number) {
    if (!loaded) return;
    index = loaded.start + offset;
    viewed.add(index);
  }

  function close() {
    const last = index;
    index = null;
    if (last !== null) onClosed?.(last);
    if (store.release()) void store.load();
    else void store.refreshPhotos(viewed);
  }
</script>

{#if loaded && index !== null}
  <EntityLightbox
    {cards}
    initialIndex={index - loaded.start}
    counterStart={loaded.start}
    counterTotal={store.total}
    loop={false}
    onClose={close}
    onIndexChange={track}
    onRatingChange={(id, rating) => {
      store.updatePhoto(id, { rating });
      clearEntityIndexPageCache();
    }}
    sharedKey="photos"
  />
{/if}
