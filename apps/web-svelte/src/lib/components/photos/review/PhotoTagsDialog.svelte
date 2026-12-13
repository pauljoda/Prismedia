<script lang="ts">
  import { Alert, Dialog } from "@prismedia/ui-svelte";
  import {
    fetchPhotoTags,
    fetchSelectedPhotoTags,
    updatePhotoTags,
  } from "$lib/api/photos";
  import { FormActions, TagSelect, type TagOption } from "$lib/components/forms";

  /** Changes the tags of one photo. */
  interface Props {
    hideNsfw: boolean | undefined;
    onClose: () => void;
    onSaved: () => void | Promise<void>;
    open: boolean;
    photoId: string | null;
  }

  let { hideNsfw, onClose, onSaved, open, photoId }: Props = $props();

  let options = $state.raw<TagOption[]>([]);
  /** Tags the photo had when the dialog opened. */
  let before = $state.raw<string[]>([]);
  let values = $state.raw<string[]>([]);
  let loading = $state(true);
  let saving = $state(false);
  let error = $state<string | null>(null);

  const added = $derived(values.filter((name) => !includes(before, name)));
  const dropped = $derived(before.filter((name) => !includes(values, name)));

  $effect(() => {
    if (!open || !photoId) return;
    const abort = new AbortController();
    loading = true;
    saving = false;
    error = null;
    Promise.all([
      fetchSelectedPhotoTags([photoId], hideNsfw, { signal: abort.signal }),
      fetchPhotoTags({ hideNsfw }, { signal: abort.signal }),
    ])
      .then(([selected, all]) => {
        before = selected.tags.map((tag) => tag.name);
        values = before;
        options = all.tags.map((tag) => ({ name: tag.name, count: tag.count }));
        loading = false;
      })
      .catch((cause: unknown) => {
        if (!abort.signal.aborted) error = messageOf(cause);
      });
    return () => abort.abort();
  });

  async function save() {
    if (!photoId) return;
    saving = true;
    error = null;
    try {
      await updatePhotoTags([photoId], added, dropped);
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
  <div class="grid gap-4 p-5">
    <h2 class="m-0 font-heading text-lg font-semibold">Edit tags</h2>
    {#if loading && error}
      <Alert.Root variant="destructive"><Alert.Description>{error}</Alert.Description></Alert.Root>
    {:else}
      <TagSelect label="Tags" {values} {options} disabled={loading || saving} onChange={(next) => (values = next)} />
      <FormActions onSave={save} onCancel={onClose} {saving} saveDisabled={loading || (added.length === 0 && dropped.length === 0)} {error} />
    {/if}
  </div>
</Dialog>
