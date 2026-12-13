<script lang="ts">
  import { onMount } from "svelte";
  import { goto } from "$app/navigation";
  import { Images, Plus, Smartphone } from "@lucide/svelte";
  import { Alert, Button } from "@prismedia/ui-svelte";
  import { refreshCollection } from "$lib/api/collections";
  import { PHOTO_ALBUM_KIND, type PhotoAlbumKindCode } from "$lib/api/generated/codes";
  import { fetchPhotoAlbums, type PhotoAlbum } from "$lib/api/photos";
  import { fetchAccessibleLibraryRoots } from "$lib/api/settings";
  import StatePlaceholder from "$lib/components/StatePlaceholder.svelte";
  import { entityAccentForKind } from "$lib/entities/entity-accent";
  import { ENTITY_KIND } from "$lib/entities/entity-codes";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import { describeRules } from "$lib/photos/album-rules";
  import { usePageSnapshots } from "$lib/stores/page-snapshots.svelte";
  import { formatRelativeTime } from "$lib/utils/format";
  import NewAlbumDialog from "./NewAlbumDialog.svelte";
  import PhotoAlbumCard from "./PhotoAlbumCard.svelte";
  import PhotoPageHeader from "./PhotoPageHeader.svelte";

  const nsfw = useNsfw();
  const accent = entityAccentForKind(ENTITY_KIND.image);

  let albums = $state.raw<PhotoAlbum[] | null>(null);
  let libraries = $state.raw<{ id: string; label: string }[]>([]);
  let error = $state<string | null>(null);
  let attempt = $state(0);
  let creating = $state(false);

  const manual = $derived(ofKind(PHOTO_ALBUM_KIND.album));
  const smart = $derived(ofKind(PHOTO_ALBUM_KIND.smart));
  const devices = $derived(ofKind(PHOTO_ALBUM_KIND.device));

  $effect(() => {
    void attempt;
    const abort = new AbortController();
    load(nsfw.mode === "off", abort.signal).catch((cause: unknown) => {
      if (!abort.signal.aborted) error = cause instanceof Error ? cause.message : String(cause);
    });
    return () => abort.abort();
  });

  async function load(hideNsfw: boolean, signal: AbortSignal) {
    const loaded = await fetchPhotoAlbums(hideNsfw, { signal });
    albums = loaded;
    error = null;
    // Ratings, tags, and new photos change what rules match. One at a time, to leave the server room for photos.
    let changed = false;
    for (const album of loaded) {
      if (album.kind === PHOTO_ALBUM_KIND.smart && album.canEdit) {
        changed = (await refreshCollection(album.id, { signal })).changed || changed;
      }
    }
    if (changed) albums = await fetchPhotoAlbums(hideNsfw, { signal });
  }

  onMount(() => {
    void fetchAccessibleLibraryRoots()
      .then((roots) => (libraries = roots))
      .catch(() => {
        // Rules then name the library field instead of the library.
      });
  });

  // Going back shows the same albums at once, so that the page is tall enough to return to its position.
  const snapshots = usePageSnapshots();
  onMount(() => snapshots.registerSurface<PhotoAlbum[] | null>("photo-albums", {
    capture: () => albums,
    restore: (saved) => (albums = saved),
  }));

  function ofKind(kind: PhotoAlbumKindCode): PhotoAlbum[] {
    return (albums ?? []).filter((album) => album.kind === kind);
  }
</script>

<svelte:head>
  <title>Albums · Prismedia</title>
</svelte:head>

<section
  class="space-y-6"
  style:--entity-accent={accent.primary}
  style:--entity-accent-secondary={accent.secondary}
>
  <PhotoPageHeader />

  {#if error}
    <Alert.Root variant="destructive" class="flex flex-wrap items-center justify-between gap-4 p-4">
      <Alert.Description>{error}</Alert.Description>
      <Button variant="outline" size="sm" onclick={() => (attempt += 1)}>Retry</Button>
    </Alert.Root>
  {/if}

  {#if albums}
    <section>
      <header>
        <h2>Albums</h2>
        <Button variant="outline" size="sm" onclick={() => (creating = true)}><Plus class="size-3.5" />New album</Button>
      </header>
      {@render grid(manual, "No albums")}
    </section>

    <section>
      <header>
        <h2>Smart albums</h2>
        <Button variant="outline" size="sm" onclick={() => void goto("/photos/albums/new")}><Plus class="size-3.5" />New smart album</Button>
      </header>
      {@render grid(smart, "No smart albums")}
    </section>

    {#if devices.length > 0}
      <section>
        <header><h2>Phones</h2></header>
        <ul class="devices">
          {#each devices as device (device.id)}
            <li>
              <a class="device" href={`/photos/albums/${device.id}`}>
                <Smartphone class="size-5 shrink-0" />
                <span class="device-name"><span>{device.title}</span><span class="device-meta">{device.location}</span></span>
                <span class="device-state">
                  <span>{device.count.toLocaleString()}</span>
                  {#if device.lastBackupAt}<span class="device-meta">{formatRelativeTime(device.lastBackupAt)}</span>{/if}
                </span>
              </a>
            </li>
          {/each}
        </ul>
      </section>
    {/if}
  {:else if !error}
    <StatePlaceholder icon={Images} title="Loading albums" busy />
  {/if}
</section>

{#snippet grid(shown: PhotoAlbum[], none: string)}
  {#if shown.length === 0}
    <p class="none">{none}</p>
  {:else}
    <div class="albums">
      {#each shown as album (album.id)}
        <PhotoAlbumCard {album} rules={describeRules(album.ruleTreeJson, libraries)} />
      {/each}
    </div>
  {/if}
{/snippet}

<NewAlbumDialog open={creating} onClose={() => (creating = false)} />

<style>
  header {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 1rem;
    min-height: 2rem;
    margin-bottom: 0.75rem;
  }

  h2 {
    margin: 0;
    font-family: var(--font-heading, Geist, sans-serif);
    font-size: 1rem;
    font-weight: 600;
  }

  .albums {
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(min(9.5rem, 100%), 1fr));
    gap: 1.1rem 0.9rem;
  }

  .none {
    margin: 0;
    color: var(--color-text-muted);
    font-size: 0.9rem;
  }

  .devices {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(min(22rem, 100%), 1fr));
    gap: 0.9rem;
    margin: 0;
    padding: 0;
    list-style: none;
  }

  .device {
    display: flex;
    align-items: center;
    gap: 0.9rem;
    min-width: 0;
    padding: 0.8rem 0.9rem;
    border: 1px solid var(--color-border-subtle);
    border-radius: var(--radius-lg, 12px);
    background: var(--color-surface-1);
    color: var(--color-text-secondary);
    transition: border-color var(--duration-fast, 120ms);
  }

  .device:hover {
    border-color: var(--color-border-default, var(--color-border));
  }

  .device-name,
  .device-state {
    display: grid;
    gap: 0.3rem;
    min-width: 0;
  }

  .device-name {
    flex: 1 1 0;
    color: var(--color-text-primary);
    font-weight: 500;
  }

  .device-name > span {
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  .device-state {
    flex: none;
    justify-items: end;
    font-family: var(--font-mono, "JetBrains Mono", monospace);
    font-size: 0.8rem;
  }

  .device-meta {
    color: var(--color-text-muted);
    font-family: var(--font-mono, "JetBrains Mono", monospace);
    font-size: 0.75rem;
    font-weight: 400;
  }

  @media (min-width: 768px) {
    .albums {
      grid-template-columns: repeat(auto-fill, minmax(13rem, 1fr));
    }
  }
</style>
