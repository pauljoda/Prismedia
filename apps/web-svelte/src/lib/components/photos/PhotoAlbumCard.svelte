<script lang="ts">
  import { Badge } from "@prismedia/ui-svelte";
  import { Images } from "@lucide/svelte";
  import type { PhotoAlbum } from "$lib/api/photos";
  import { elementSize } from "$lib/hooks/element-size.svelte";
  import PhotoCover from "./PhotoCover.svelte";

  /** An album's photos, name, and size, leading to the album. */
  interface Props {
    album: PhotoAlbum;
    /** What a smart album looks for, in a few words each. */
    rules?: string[];
  }

  let { album, rules = [] }: Props = $props();

  const MAX_RULES = 3;
  const GAP = 3;
  const ASPECT = 1.45;

  const size = elementSize();
  const height = $derived(size.width / ASPECT);
  // One large photo beside two small ones; with fewer photos they share the space evenly.
  const main = $derived(album.covers.length > 1 ? ((size.width - GAP) * (album.covers.length > 2 ? 2 : 1.5)) / 3 : size.width);
</script>

<a class="album" href={`/photos/albums/${album.id}`}>
  <span class="album-photos" use:size.attach aria-hidden="true">
    {#if album.covers.length === 0}
      <Images class="size-6" />
    {:else if size.width > 0}
      {#each album.covers as photo, index (photo.id)}
        {@const width = index === 0 ? main : size.width - GAP - main}
        {@const tall = index === 0 || album.covers.length === 2}
        <span class="album-photo" class:is-tall={tall} style:width={`${width}px`}>
          <PhotoCover label="" {photo} {width} height={tall ? height : (height - GAP) / 2} />
        </span>
      {/each}
    {/if}
  </span>
  <span class="album-name"><span>{album.title}</span><span class="album-count">{album.count.toLocaleString()}</span></span>
  {#if rules.length > 0}
    <span class="album-rules">
      {#each rules.slice(0, MAX_RULES) as rule, index (index)}
        <Badge variant="secondary" class="max-w-full truncate">{rule}</Badge>
      {/each}
      {#if rules.length > MAX_RULES}<Badge variant="secondary">+{rules.length - MAX_RULES}</Badge>{/if}
    </span>
  {/if}
</a>

<style>
  .album {
    display: grid;
    align-content: start;
    grid-template-columns: minmax(0, 1fr);
    gap: 0.5rem;
    min-width: 0;
  }

  .album-photos {
    display: flex;
    flex-flow: column wrap;
    align-items: start;
    justify-content: center;
    gap: 3px;
    overflow: hidden;
    aspect-ratio: 1.45;
    border-radius: var(--radius-md, 8px);
    background: var(--color-surface-1);
    color: var(--color-text-disabled);
    transition: filter var(--duration-fast, 120ms);
  }

  .album-photos > :global(svg) {
    align-self: center;
  }

  .album:hover .album-photos {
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

  .album-name {
    display: flex;
    align-items: baseline;
    gap: 0.5rem;
    min-width: 0;
    font-family: var(--font-heading, Geist, sans-serif);
    font-size: 0.95rem;
    font-weight: 500;
  }

  .album-name > :first-child {
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  .album-count {
    color: var(--color-text-muted);
    font-family: var(--font-mono, "JetBrains Mono", monospace);
    font-size: 0.75rem;
    font-weight: 400;
  }

  .album-rules {
    display: flex;
    flex-wrap: wrap;
    gap: 0.25rem;
    min-width: 0;
  }
</style>
