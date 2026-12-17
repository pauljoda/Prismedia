<script lang="ts">
  import { goto } from "$app/navigation";
  import { Images, Pencil, Trash2 } from "@lucide/svelte";
  import { Alert, Badge, Button, buttonVariants, cn } from "@prismedia/ui-svelte";
  import { deleteCollection, refreshCollection, removeCollectionEntities } from "$lib/api/collections";
  import { PHOTO_ALBUM_KIND } from "$lib/api/generated/codes";
  import { fetchPhotoAlbum, type PhotoAlbum } from "$lib/api/photos";
  import StatePlaceholder from "$lib/components/StatePlaceholder.svelte";
  import ConfirmDialog from "$lib/components/entities/ConfirmDialog.svelte";
  import { clearEntityIndexPageCache } from "$lib/components/entities/entity-index-page.svelte";
  import { paletteFromImage, type ArtworkPalette } from "$lib/entities/artwork-palette";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import { describeRules } from "$lib/photos/album-rules";
  import { PhotoControls } from "$lib/photos/photo-controls.svelte";
  import { useAppChrome } from "$lib/stores/app-chrome.svelte";
  import { formatRelativeTime } from "$lib/utils/format";
  import PhotoAlbumMosaic from "./PhotoAlbumMosaic.svelte";
  import PhotoBrowser from "./PhotoBrowser.svelte";

  /** One album: its photos by day or month, and what can be done with the album itself. */
  interface Props {
    id: string;
  }

  let { id }: Props = $props();

  const ALBUMS = "/photos/albums";
  const controls = new PhotoControls();
  const nsfw = useNsfw();
  const appChrome = useAppChrome();

  let album = $state.raw<PhotoAlbum | null>(null);
  let artwork = $state<{ id: string; palette: ArtworkPalette } | null>(null);
  const coverId = $derived(album?.covers[0]?.id);
  const palette = $derived(artwork && artwork.id === coverId ? artwork.palette : null);

  function sampleCover(image: HTMLImageElement) {
    const colors = paletteFromImage(image);
    if (coverId && colors) artwork = { id: coverId, palette: colors };
  }

  let error = $state<string | null>(null);
  let deleteOpen = $state(false);
  /** Raised when the album turned out to hold other photos than it did. */
  let revision = $state(0);
  /** Raised to read the album again. */
  let version = $state(0);

  const smart = $derived(album?.kind === PHOTO_ALBUM_KIND.smart);
  const rules = $derived(describeRules(album?.ruleTreeJson ?? null, controls.visibleLibraries));
  const selectionActions = $derived(album?.canEdit && album.kind === PHOTO_ALBUM_KIND.album
    ? [{
      id: "remove-from-album",
      label: "Remove from album",
      run: async (photoIds: string[]) => {
        await removeCollectionEntities(id, photoIds);
      },
    }]
    : []);

  $effect(() => appChrome.setBreadcrumbs([
    { label: "Photos", href: "/photos" },
    { label: "Albums", href: ALBUMS },
    { label: album?.title ?? "…" },
  ]));

  $effect(() => {
    void version;
    const abort = new AbortController();
    load(nsfw.mode === "off", abort.signal).catch((cause: unknown) => {
      if (!abort.signal.aborted) error = cause instanceof Error ? cause.message : String(cause);
    });
    return () => abort.abort();
  });

  async function load(hideNsfw: boolean, signal: AbortSignal) {
    album = await fetchPhotoAlbum(id, hideNsfw, { signal });
    error = null;
    if (!album.canEdit || album.kind !== PHOTO_ALBUM_KIND.smart) return;
    // Ratings, tags, and new photos change what the rules match. The server catches up on its own every hour.
    const { changed } = await refreshCollection(id, { signal });
    if (!changed) return;
    clearEntityIndexPageCache();
    album = await fetchPhotoAlbum(id, hideNsfw, { signal });
    revision += 1;
  }

  async function deleteAlbum() {
    await deleteCollection(id);
    clearEntityIndexPageCache();
    await goto(ALBUMS, { replaceState: true });
  }
</script>

<PhotoBrowser
  {controls}
  {empty}
  {heading}
  onPhotosChanged={() => (version += 1)}
  overview={error && !album ? failure : undefined}
  {revision}
  scope={{ albumId: id }}
  {selectionActions}
  surfaceId="photo-album"
  title={album?.title}
/>

{#snippet heading()}
  {#if album}
    <div class="album-wrap">
      <div class="album-head" style:--album-light={palette?.primary} style:--album-base={palette?.background}>
        {#if album.covers.length}
          <div class="album-art"><PhotoAlbumMosaic {album} onArtworkLoad={sampleCover} /></div>
        {/if}
        <div class="album-title">
          <h2>{album.title}</h2>
          <div class="album-meta">
            <span>{album.count.toLocaleString()} {album.count === 1 ? "photo" : "photos"}</span>
            {#if smart}<span>Smart album</span>{/if}
            {#if album.location}<span>{album.location}</span>{/if}
            {#if album.lastBackupAt}<span>Last backup {formatRelativeTime(album.lastBackupAt)}</span>{/if}
          </div>
          {#if rules.length}
            <div class="album-meta">
              {#each rules as rule, index (index)}
                <Badge variant="secondary" class="max-w-full whitespace-normal [overflow-wrap:anywhere]">{rule}</Badge>
              {/each}
            </div>
          {/if}
        </div>
        {#if album.canEdit}
          <div class="album-actions">
            <a href={`${ALBUMS}/${id}/edit`} class={buttonVariants({ variant: "ghost", size: "sm" })}><Pencil class="size-3.5" />Edit</a>
            <Button variant="ghost" size="sm" onclick={() => (deleteOpen = true)}><Trash2 class="size-3.5" />Delete</Button>
          </div>
        {/if}
      </div>
    </div>
  {/if}
{/snippet}

{#snippet empty()}
  <StatePlaceholder icon={Images} title={smart ? "No matching photos" : "No photos in this album"}>
    {#if album && !smart}
      <a href="/photos" class={cn(buttonVariants({ variant: "outline", size: "sm" }))}>Choose photos in Timeline</a>
    {/if}
  </StatePlaceholder>
{/snippet}

{#snippet failure()}
  <Alert.Root variant="destructive" class="flex flex-wrap items-center justify-between gap-4 p-4">
    <Alert.Description>{error}</Alert.Description>
    <Button variant="outline" size="sm" onclick={() => (version += 1)}>Retry</Button>
  </Alert.Root>
{/snippet}

<ConfirmDialog
  open={deleteOpen}
  title={`Delete ${album?.title ?? "album"}?`}
  message="The photos in it stay in your library."
  confirmLabel="Delete album"
  danger
  onConfirm={deleteAlbum}
  onClose={() => (deleteOpen = false)}
/>

<style>
  .album-wrap { container-type: inline-size; }

  .album-head {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: 1rem 1.4rem;
    padding: 1.25rem;
    border-radius: var(--radius-lg);
    background: linear-gradient(105deg,
      color-mix(in oklab, var(--album-light, transparent) 22%, var(--color-surface-1)),
      color-mix(in oklab, var(--album-base, transparent) 34%, var(--color-surface-1)));
  }

  .album-art {
    flex: 0 0 min(24%, 12rem);
  }

  .album-title {
    display: grid;
    gap: 0.5rem;
    min-width: 0;
    flex: 1 1 15rem;
    overflow-wrap: anywhere;
  }

  h2 {
    margin: 0;
    font-family: var(--font-heading, Geist, sans-serif);
    font-size: 1.75rem;
    line-height: 1.15;
    letter-spacing: -0.025em;
    font-weight: 600;
  }

  .album-meta {
    display: flex;
    flex-wrap: wrap;
    gap: 0.35rem 0.7rem;
    color: var(--color-text-secondary);
    font-size: 0.86rem;
    font-variant-numeric: tabular-nums;
  }

  .album-actions {
    display: flex;
    gap: 0.25rem;
  }

  @container (max-width: 36rem) {
    .album-head { gap: 0.65rem 0.85rem; padding: 0.85rem; }
    .album-art { flex-basis: 31%; }
    .album-title { flex-basis: 52%; }
    h2 { font-size: 1.25rem; }
    .album-actions { flex-basis: 100%; }
  }
</style>
