<script lang="ts">
  import { Badge } from "@prismedia/ui-svelte";
  import type { PhotoAlbum } from "$lib/api/photos";
  import PhotoAlbumMosaic from "./PhotoAlbumMosaic.svelte";

  /** An album's photos, name, and size, leading to the album. */
  interface Props {
    album: PhotoAlbum;
    /** What a smart album looks for, in a few words each. */
    rules?: string[];
  }

  let { album, rules = [] }: Props = $props();

  const MAX_RULES = 3;
</script>

<a class="album" href={`/photos/albums/${album.id}`}>
  <PhotoAlbumMosaic {album} />
  <span class="album-name"><span>{album.title}</span><span class="album-count">{album.count.toLocaleString()}</span></span>
  {#if rules.length > 0}
    <span class="album-rules">
      {#each rules.slice(0, MAX_RULES) as rule, index (index)}
        <Badge variant="secondary" class="max-w-full whitespace-normal [overflow-wrap:anywhere]">{rule}</Badge>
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

  .album-name {
    display: flex;
    align-items: baseline;
    justify-content: space-between;
    gap: 0.5rem;
    min-width: 0;
    font-family: var(--font-heading, Geist, sans-serif);
    font-size: 0.95rem;
    font-weight: 600;
  }

  .album-name > :first-child {
    overflow-wrap: anywhere;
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
