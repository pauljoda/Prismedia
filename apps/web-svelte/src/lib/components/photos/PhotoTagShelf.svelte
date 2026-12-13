<script lang="ts">
  import { ChevronRight } from "@lucide/svelte";
  import { Button } from "@prismedia/ui-svelte";
  import type { EntityCard } from "$lib/api/entities";
  import { fetchPhotos, type PhotoFilters, type PhotoTag } from "$lib/api/photos";
  import { elementInView } from "$lib/hooks/element-in-view.svelte";
  import PhotoCover from "./PhotoCover.svelte";

  /** The newest photos with one tag. They load once the row comes near the screen. */
  interface Props {
    filters: PhotoFilters;
    onChoose: () => void;
    onOpenPhoto: (photos: EntityCard[], index: number) => void;
    tag: PhotoTag;
  }

  let { filters, onChoose, onOpenPhoto, tag }: Props = $props();

  const LIMIT = 16;
  const SIZE = 116;

  let photos = $state.raw<EntityCard[] | null>(null);
  let failed = $state(false);
  let attempt = $state(0);
  const visibility = elementInView({ rootMargin: "400px" });

  $effect(() => {
    void attempt;
    if (!visibility.inView) return;
    const abort = new AbortController();
    failed = false;
    fetchPhotos({ ...filters, tagIds: tag.id }, 0, LIMIT, { signal: abort.signal })
      .then(({ items }) => (photos = items))
      .catch(() => {
        if (!abort.signal.aborted) failed = true;
      });
    return () => abort.abort();
  });
</script>

<section class="shelf" use:visibility.attach>
  <h2>
    <Button variant="ghost" size="sm" class="shelf-title" onclick={onChoose}>
      {tag.name}
      <span class="shelf-count">{tag.count.toLocaleString()}</span>
      <ChevronRight class="size-3.5" />
    </Button>
  </h2>
  {#if failed}
    <div class="shelf-failed" style:height={`${SIZE}px`}>
      <Button variant="outline" size="sm" onclick={() => (attempt += 1)}>Retry</Button>
    </div>
  {:else}
    <div class="shelf-strip" style:height={`${SIZE}px`}>
      {#if photos}
        {#each photos as photo, index (photo.id)}
          <div style:width={`${SIZE}px`}>
            <PhotoCover label={photo.title} {photo} width={SIZE} height={SIZE} onOpen={() => onOpenPhoto(photos ?? [], index)} />
          </div>
        {/each}
      {:else}
        {#each { length: Math.min(LIMIT, tag.count) }, index (index)}
          <div style:width={`${SIZE}px`}>
            <PhotoCover label="" photo={undefined} width={SIZE} height={SIZE} onOpen={() => {}} />
          </div>
        {/each}
      {/if}
    </div>
  {/if}
</section>

<style>
  .shelf h2 {
    margin: 0 0 0.3rem -0.65rem;
  }

  .shelf :global(.shelf-title) {
    font-family: var(--font-heading, Geist, sans-serif);
    font-size: 1rem;
    font-weight: 600;
  }

  .shelf-count {
    color: var(--color-text-muted);
    font-family: var(--font-mono, "JetBrains Mono", monospace);
    font-size: 0.75rem;
    font-weight: 400;
  }

  .shelf-strip {
    display: flex;
    gap: 0.3rem;
    overflow-x: auto;
    scrollbar-width: none;
  }

  .shelf-strip > div {
    flex: none;
  }

  .shelf-failed {
    display: flex;
    align-items: center;
  }

  /* Narrow pages run the strip to the edges, so that it reads as scrollable. */
  @container (max-width: 720px) {
    .shelf-strip {
      margin-inline: -1.25rem;
      padding-inline: 1.25rem;
    }
  }
</style>
