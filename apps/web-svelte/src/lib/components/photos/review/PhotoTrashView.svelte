<script lang="ts">
  import { Trash2, Undo2 } from "@lucide/svelte";
  import { Alert, Button } from "@prismedia/ui-svelte";
  import { fetchEntityThumbnails, type EntityCard } from "$lib/api/entities";
  import { bulkDeleteMediaEntities } from "$lib/api/entity-deletion";
  import EntityLightbox from "$lib/components/EntityLightbox.svelte";
  import StatePlaceholder from "$lib/components/StatePlaceholder.svelte";
  import ConfirmDialog from "$lib/components/entities/ConfirmDialog.svelte";
  import { clearEntityIndexPageCache } from "$lib/components/entities/entity-index-page.svelte";
  import { entityCardToThumbnailCard } from "$lib/entities/entity-grid";
  import type { PhotoTrash } from "$lib/photos/photo-trash.svelte";
  import PhotoCover from "../PhotoCover.svelte";

  /** The photos marked for deletion. Their files stay until someone deletes them here. */
  interface Props {
    hideNsfw: boolean;
    /** Reports that photos went back to the lists or were deleted. */
    onChanged: () => void;
    trash: PhotoTrash;
  }

  let { hideNsfw, onChanged, trash }: Props = $props();

  const TILE = { width: 220, height: 160 };
  /** Photos the server looks up at once. */
  const PAGE_SIZE = 200;

  let photos = $state.raw<EntityCard[] | null>(null);
  let error = $state<string | null>(null);
  let confirming = $state(false);
  let viewing = $state<number | null>(null);

  const shown = $derived((photos ?? []).filter((photo) => trash.has(photo.id)));
  /** Marked photos that are hidden by the current view, which nothing here may touch. */
  const hidden = $derived(photos ? trash.ids.length - shown.length : 0);

  $effect(() => {
    const abort = new AbortController();
    load(abort.signal).catch((cause: unknown) => {
      if (!abort.signal.aborted) error = messageOf(cause);
    });
    return () => abort.abort();
  });

  async function load(signal: AbortSignal) {
    const { ids } = trash;
    const loaded: EntityCard[] = [];
    for (let start = 0; start < ids.length; start += PAGE_SIZE) {
      loaded.push(...await fetchEntityThumbnails(ids.slice(start, start + PAGE_SIZE), { hideNsfw, signal }));
    }
    const found = new Set(loaded.map((photo) => photo.id));
    // With nothing hidden, a photo the server does not know was deleted elsewhere.
    if (!hideNsfw && found.size < ids.length) trash.remove(ids.filter((id) => !found.has(id)));
    photos = loaded;
    error = null;
  }

  function restore(ids: string[]) {
    trash.remove(ids);
    onChanged();
  }

  async function deleteFiles() {
    const ids = shown.map((photo) => photo.id);
    const { failures } = await bulkDeleteMediaEntities(ids, true);
    const failed = new Set(failures.map((failure) => failure.id));
    trash.remove(ids.filter((id) => !failed.has(id)));
    clearEntityIndexPageCache();
    onChanged();
    if (failures.length > 0) {
      error = `${failures.length.toLocaleString()} ${failures.length === 1 ? "photo" : "photos"} could not be deleted: ${failures[0].message}`;
    }
  }

  function messageOf(cause: unknown): string {
    return cause instanceof Error ? cause.message : String(cause);
  }
</script>

<div class="trash">
  {#if error}
    <Alert.Root variant="destructive" class="p-3"><Alert.Description>{error}</Alert.Description></Alert.Root>
  {/if}
  {#if shown.length > 0}
    <div class="trash-status">
      <span>{shown.length.toLocaleString()} {shown.length === 1 ? "photo" : "photos"}{hidden > 0 ? `, ${hidden.toLocaleString()} hidden` : ""}</span>
      <Button variant="ghost" size="sm" onclick={() => restore(shown.map((photo) => photo.id))}><Undo2 class="size-4" />Restore all</Button>
      <Button variant="danger" size="sm" onclick={() => (confirming = true)}><Trash2 class="size-4" />Delete files</Button>
    </div>
    <ul>
      {#each shown as photo, index (photo.id)}
        <li>
          <PhotoCover label={photo.title} {photo} {...TILE} onOpen={() => (viewing = index)} />
          <Button variant="secondary" size="sm" aria-label={`Restore ${photo.title}`} onclick={() => restore([photo.id])}>Restore</Button>
        </li>
      {/each}
    </ul>
  {:else if photos}
    <StatePlaceholder icon={Trash2} title="Trash is empty" />
  {:else if !error}
    <StatePlaceholder icon={Trash2} title="Loading trash" busy />
  {/if}
</div>

{#if viewing !== null && shown[viewing]}
  <EntityLightbox cards={shown.map((photo) => entityCardToThumbnailCard(photo))} initialIndex={viewing} onClose={() => (viewing = null)} />
{/if}

<ConfirmDialog
  open={confirming}
  title={`Delete ${shown.length.toLocaleString()} ${shown.length === 1 ? "photo" : "photos"}?`}
  message="Their files are deleted from the server's disk. This cannot be undone."
  confirmLabel="Delete files"
  danger
  onConfirm={deleteFiles}
  onClose={() => (confirming = false)}
/>

<style>
  .trash {
    display: grid;
    grid-template-columns: minmax(0, 1fr);
    gap: 0.9rem;
  }

  .trash-status {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.5rem;
    min-height: 2rem;
  }

  .trash-status span {
    flex: 1;
    color: var(--color-text-secondary);
    font-size: 0.875rem;
  }

  ul {
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(min(9.5rem, 45%), 1fr));
    gap: 0.75rem;
    margin: 0;
    padding: 0;
    list-style: none;
  }

  li {
    position: relative;
    isolation: isolate;
  }

  li > :global(button:last-child) {
    position: absolute;
    right: 0.4rem;
    bottom: 0.4rem;
    /* Above the thumbnail's own layers. */
    z-index: 3;
  }
</style>
