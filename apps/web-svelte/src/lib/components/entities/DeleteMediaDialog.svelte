<script lang="ts">
  import { bulkDeleteMediaEntities } from "$lib/api/entity-deletion";
  import ConfirmDialog from "./ConfirmDialog.svelte";

  /** Confirms and permanently deletes file-backed Entities together with their files. */
  interface Props {
    open: boolean;
    ids: string[];
    onClose: () => void;
    /** Called after the deletion ran, even when some Entities could not be deleted. */
    onDeleted: () => void | Promise<void>;
  }

  let { open, ids, onClose, onDeleted }: Props = $props();

  const single = $derived(ids.length === 1);

  async function confirmDelete() {
    const result = await bulkDeleteMediaEntities(ids, true);
    await onDeleted();
    if (result.failures.length > 0) {
      throw new Error(result.failures.map((failure) => failure.message).join(" · "));
    }
  }
</script>

<ConfirmDialog
  {open}
  title={`Delete ${single ? "this item" : `${ids.length} items`} permanently?`}
  message={`This permanently removes ${single ? "the Entity and every structural child" : "these Entities and every structural child"} from the library, deletes ${single ? "its" : "their"} managed source files and generated assets, and stops all monitoring and acquisition work — including stuck operations. This cannot be undone.`}
  confirmLabel="Delete files"
  danger
  onConfirm={confirmDelete}
  {onClose}
/>
