<script lang="ts">
  import { Button, Dialog } from "@prismedia/ui-svelte";
  import type { Place } from "$lib/api/photo-map";
  import { setPhotoPlace } from "$lib/api/photo-review";
  import { FormActions } from "$lib/components/forms";
  import PlaceField from "./PlaceField.svelte";

  /** Sets where the selected photos were taken, or goes back to what their files say. */
  interface Props {
    onClose: () => void;
    onSaved: () => void | Promise<void>;
    open: boolean;
    photoIds: string[];
  }

  let { onClose, onSaved, open, photoIds }: Props = $props();

  let place = $state.raw<Place | null>(null);
  let saving = $state(false);
  let error = $state<string | null>(null);

  $effect(() => {
    if (!open) return;
    place = null;
    saving = false;
    error = null;
  });

  async function save(next: Place | null) {
    saving = true;
    error = null;
    try {
      await setPhotoPlace(photoIds, next);
      onClose();
      await onSaved();
    } catch (cause) {
      error = cause instanceof Error ? cause.message : String(cause);
      saving = false;
    }
  }
</script>

<Dialog {open} ariaLabel="Set place" {onClose} dismissible={!saving} class="w-[28rem]">
  <div class="grid gap-4 p-5">
    <h2 class="m-0 flex items-baseline gap-2.5 font-heading text-lg font-semibold">
      Set place
      <span class="text-sm font-normal text-text-muted">{photoIds.length.toLocaleString()} {photoIds.length === 1 ? "photo" : "photos"}</span>
    </h2>
    <PlaceField disabled={saving} onChange={(next) => (place = next)} value={place} />
    <div>
      <Button variant="ghost" size="sm" disabled={saving} onclick={() => void save(null)}>Use the place in {photoIds.length === 1 ? "its file" : "their files"}</Button>
    </div>
    <FormActions onSave={() => save(place)} onCancel={onClose} {saving} saveDisabled={!place} {error} />
  </div>
</Dialog>
