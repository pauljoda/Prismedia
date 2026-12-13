<script lang="ts">
  import { Alert, Button, Dialog } from "@prismedia/ui-svelte";
  import {
    fetchPhotoTags,
    fetchSelectedPhotoTags,
    updatePhotoTags,
    type PhotoTag,
  } from "$lib/api/photos";
  import { FormActions, TagSelect, type TagOption } from "$lib/components/forms";

  /** Changes the tags of the selected photos together. Tags that only some of them have stay unless changed. */
  interface Props {
    hideNsfw: boolean | undefined;
    onClose: () => void;
    onSaved: () => void | Promise<void>;
    open: boolean;
    photoIds: string[];
  }

  let { hideNsfw, onClose, onSaved, open, photoIds }: Props = $props();

  let options = $state.raw<TagOption[]>([]);
  /** Tags every photo had when the dialog opened. */
  let shared = $state.raw<string[]>([]);
  /** Tags every photo will have. */
  let values = $state.raw<string[]>([]);
  /** Tags that only some of the photos have. */
  let partial = $state.raw<PhotoTag[]>([]);
  let removed = $state.raw<string[]>([]);
  let loading = $state(true);
  let saving = $state(false);
  let error = $state<string | null>(null);

  const undecided = $derived(partial.filter((tag) => !removed.includes(tag.name) && !includes(values, tag.name)));
  const added = $derived(values.filter((name) => !includes(shared, name)));
  const dropped = $derived([...shared, ...removed].filter((name) => !includes(values, name)));

  $effect(() => {
    if (!open) return;
    const abort = new AbortController();
    const count = photoIds.length;
    loading = true;
    saving = false;
    error = null;
    removed = [];
    Promise.all([
      fetchSelectedPhotoTags(photoIds, hideNsfw, { signal: abort.signal }),
      fetchPhotoTags({ hideNsfw }, { signal: abort.signal }),
    ])
      .then(([selected, all]) => {
        shared = selected.tags.filter((tag) => tag.count === count).map((tag) => tag.name);
        values = shared;
        partial = selected.tags.filter((tag) => tag.count < count);
        options = all.tags.map((tag) => ({ name: tag.name, count: tag.count }));
        loading = false;
      })
      .catch((cause: unknown) => {
        if (!abort.signal.aborted) error = messageOf(cause);
      });
    return () => abort.abort();
  });

  async function save() {
    saving = true;
    error = null;
    try {
      await updatePhotoTags(photoIds, added, dropped);
      onClose();
      await onSaved();
    } catch (cause) {
      error = messageOf(cause);
      saving = false;
    }
  }

  function includes(names: readonly string[], name: string): boolean {
    return names.some((candidate) => candidate.toLowerCase() === name.toLowerCase());
  }

  function messageOf(cause: unknown): string {
    return cause instanceof Error ? cause.message : String(cause);
  }
</script>

<Dialog {open} ariaLabel="Edit tags" {onClose} dismissible={!saving} class="w-[30rem]">
  <div class="tags-dialog">
    <h2>Edit tags<span>{photoIds.length.toLocaleString()} {photoIds.length === 1 ? "photo" : "photos"}</span></h2>
    {#if loading && error}
      <Alert.Root variant="destructive"><Alert.Description>{error}</Alert.Description></Alert.Root>
    {:else}
      <TagSelect label={photoIds.length === 1 ? "Tags" : "On every photo"} {values} {options} disabled={loading || saving} onChange={(next) => (values = next)} />
      {#if undecided.length > 0}
        <div class="partial">
          <h3>On some photos</h3>
          <ul>
            {#each undecided as tag (tag.id)}
              <li>
                <span class="partial-name">{tag.name}</span>
                <span class="partial-count">{tag.count.toLocaleString()}</span>
                <Button variant="ghost" size="xs" aria-label={`Add ${tag.name} to all`} disabled={saving} onclick={() => (values = [...values, tag.name])}>Add to all</Button>
                <Button variant="ghost" size="xs" aria-label={`Remove ${tag.name}`} disabled={saving} onclick={() => (removed = [...removed, tag.name])}>Remove</Button>
              </li>
            {/each}
          </ul>
        </div>
      {/if}
      <FormActions onSave={save} onCancel={onClose} {saving} saveDisabled={loading || (added.length === 0 && dropped.length === 0)} {error} />
    {/if}
  </div>
</Dialog>

<style>
  .tags-dialog {
    display: grid;
    gap: 1.1rem;
    padding: 1.25rem;
  }

  h2 {
    display: flex;
    align-items: baseline;
    gap: 0.6rem;
    margin: 0;
    font-family: var(--font-heading, Geist, sans-serif);
    font-size: 1.1rem;
    font-weight: 600;
  }

  h2 span,
  .partial-count {
    color: var(--color-text-muted);
    font-family: var(--font-mono, "JetBrains Mono", monospace);
    font-size: 0.75rem;
    font-weight: 400;
  }

  h3 {
    margin: 0 0 0.35rem;
    color: var(--color-text-secondary);
    font-size: 0.85rem;
    font-weight: 500;
  }

  ul {
    max-height: 14rem;
    margin: 0;
    padding: 0;
    overflow-y: auto;
    list-style: none;
  }

  li {
    display: flex;
    align-items: center;
    gap: 0.5rem;
    min-height: 2.1rem;
    border-top: 1px solid var(--color-border-subtle);
  }

  .partial-name {
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  .partial-count {
    margin-right: auto;
  }
</style>
