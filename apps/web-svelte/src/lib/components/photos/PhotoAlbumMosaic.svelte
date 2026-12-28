<script lang="ts">
  import { Images } from "@lucide/svelte";
  import type { PhotoAlbum } from "$lib/api/photos";
  import { elementSize } from "$lib/hooks/element-size.svelte";
  import PhotoCover from "./PhotoCover.svelte";

  /** Albums and detail headers share the same one, two or three-photo cover. */
  let { album, onArtworkLoad }: {
    album: PhotoAlbum;
    onArtworkLoad?: (image: HTMLImageElement) => void;
  } = $props();

  const covers = $derived(album.covers.slice(0, 3));
  const GAP = 3;
  const ASPECT = 1.45;

  const size = elementSize();
  const height = $derived(size.width / ASPECT);
  // One large photo beside two small ones; with fewer photos they share the space evenly.
  const main = $derived(covers.length > 1 ? ((size.width - GAP) * (covers.length > 2 ? 2 : 1.5)) / 3 : size.width);
</script>

<span class="album-photos" use:size.attach aria-hidden="true">
  {#if covers.length === 0}
    <Images class="size-6" />
  {:else if size.width > 0}
    {#each covers as photo, index (photo.id)}
      {@const width = index === 0 ? main : size.width - GAP - main}
      {@const tall = index === 0 || covers.length === 2}
      <span class="album-photo" class:is-tall={tall} style:width={`${width}px`}>
        <PhotoCover label="" {photo} onArtworkLoad={index === 0 ? onArtworkLoad : undefined} {width} height={tall ? height : (height - GAP) / 2} />
      </span>
    {/each}
  {/if}
</span>

<style>
  .album-photos {
    display: flex;
    width: 100%;
    flex-flow: column wrap;
    align-items: start;
    justify-content: center;
    gap: 3px;
    overflow: hidden;
    aspect-ratio: 1.45;
    border-radius: var(--radius-md);
    background: var(--color-surface-1);
    color: var(--color-text-disabled);
    --color-border-subtle: transparent;
    transition: filter var(--duration-fast);
  }

  /* The frame is rounded; the photos inside it meet edge to edge. */
  .album-photos > :global(*) {
    --radius-md: 0px;
  }

  .album-photos > :global(svg) {
    align-self: center;
  }

  :global(a:hover) .album-photos {
    filter: brightness(1.12);
  }

  .album-photo {
    overflow: hidden;
    height: calc(50% - 1.5px);
  }

  .album-photo.is-tall {
    height: 100%;
  }

  .album-photo :global(.entity-thumbnail) {
    height: 100%;
  }
</style>
