<script lang="ts">
  import { goto } from "$app/navigation";
  import { Dialog } from "@prismedia/ui-svelte";
  import { createCollection } from "$lib/api/collections";
  import { COLLECTION_MODE } from "$lib/api/generated/codes";
  import type { CollectionRuleGroup } from "$lib/collections/models";
  import { clearEntityIndexPageCache } from "$lib/components/entities/entity-index-page.svelte";
  import { FormActions, TextField } from "$lib/components/forms";

  /** Names a new album, creates it, and opens it. */
  interface Props {
    /** Makes the album and returns its id, in place of an empty album. */
    create?: (title: string) => Promise<string>;
    open: boolean;
    onClose: () => void;
    /** Makes a smart album that follows these rules. */
    rules?: CollectionRuleGroup;
    suggestedTitle?: string;
  }

  let { create: make, open, onClose, rules, suggestedTitle = "" }: Props = $props();

  let title = $state("");
  let saving = $state(false);
  let error = $state<string | null>(null);

  const heading = $derived(rules ? "New smart album" : "New album");

  $effect(() => {
    if (!open) return;
    title = suggestedTitle;
    saving = false;
    error = null;
  });

  async function create() {
    if (saving || !title.trim()) return;
    saving = true;
    error = null;
    try {
      const id = make
        ? await make(title.trim())
        : (await createCollection({
          title: title.trim(),
          mode: rules ? COLLECTION_MODE.dynamic : COLLECTION_MODE.manual,
          ruleTreeJson: rules ? JSON.stringify(rules) : null,
        })).id;
      clearEntityIndexPageCache();
      onClose();
      await goto(`/photos/albums/${id}`);
    } catch (cause) {
      error = cause instanceof Error ? cause.message : String(cause);
      saving = false;
    }
  }
</script>

<Dialog {open} ariaLabel={heading} {onClose} dismissible={!saving} class="w-[26rem]">
  <form
    class="grid gap-4 p-5"
    onsubmit={(event) => {
      event.preventDefault();
      void create();
    }}
  >
    <h2 class="m-0 font-heading text-lg font-semibold">{heading}</h2>
    <TextField label="Name" value={title} onChange={(value) => (title = value)} disabled={saving} required />
    <FormActions saveLabel="Create" onSave={create} onCancel={onClose} {saving} saveDisabled={!title.trim()} {error} />
  </form>
</Dialog>
