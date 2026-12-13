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
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import { describeRules } from "$lib/photos/album-rules";
  import { PhotoControls } from "$lib/photos/photo-controls.svelte";
  import { useAppChrome } from "$lib/stores/app-chrome.svelte";
  import { formatRelativeTime } from "$lib/utils/format";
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
  {lead}
  onPhotosChanged={() => (version += 1)}
  overview={error && !album ? failure : undefined}
  {revision}
  scope={{ albumId: id }}
  {selectionActions}
  surfaceId="photo-album"
  title={album?.title}
/>

{#snippet lead()}
  {#if album}
    <div class="album-head">
      <div class="album-title">
        <h2>{album.title}</h2>
        <span class="album-meta">{album.count.toLocaleString()}</span>
        {#if album.location}<span class="album-meta">{album.location}</span>{/if}
        {#if album.lastBackupAt}<span class="album-meta">{formatRelativeTime(album.lastBackupAt)}</span>{/if}
        {#each rules as rule, index (index)}
          <Badge variant="secondary" class="max-w-full truncate">{rule}</Badge>
        {/each}
      </div>
      {#if album.canEdit}
        <div class="album-actions">
          <a href={`${ALBUMS}/${id}/edit`} class={buttonVariants({ variant: "ghost", size: "sm" })}><Pencil class="size-3.5" />Edit</a>
          <Button variant="ghost" size="sm" onclick={() => (deleteOpen = true)}><Trash2 class="size-3.5" />Delete</Button>
        </div>
      {/if}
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
  .album-head {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 0.5rem 1rem;
    min-width: 0;
  }

  .album-title {
    display: flex;
    flex-wrap: wrap;
    align-items: baseline;
    gap: 0.35rem 0.7rem;
    min-width: 0;
  }

  h2 {
    margin: 0;
    overflow-wrap: anywhere;
    font-family: var(--font-heading, Geist, sans-serif);
    font-size: 1.15rem;
    font-weight: 600;
  }

  .album-meta {
    color: var(--color-text-muted);
    font-family: var(--font-mono, "JetBrains Mono", monospace);
    font-size: 0.8rem;
  }

  .album-actions {
    display: flex;
    gap: 0.25rem;
  }
</style>
