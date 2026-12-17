<script lang="ts">
  import { LockKeyhole } from "@lucide/svelte";
  import { reviewFieldLabels } from "$lib/components/identify-review";
  import { METADATA_PATCH_FIELD } from "$lib/entities/entity-codes";
  import { Alert } from "@prismedia/ui-svelte";
  import FormActions from "$lib/components/forms/FormActions.svelte";

  interface Props {
    cancelLabel: string;
    changedFields?: readonly string[];
    errors: readonly string[];
    onCancel: () => void;
    onSave: () => void;
    saveDisabled: boolean;
    saveLabel: string;
    saving: boolean;
  }

  let {
    cancelLabel,
    changedFields = [],
    errors,
    onCancel,
    onSave,
    saveDisabled,
    saveLabel,
    saving,
  }: Props = $props();
  const automaticallyProtected = new Set<string>([
    METADATA_PATCH_FIELD.title, METADATA_PATCH_FIELD.description, METADATA_PATCH_FIELD.classification, METADATA_PATCH_FIELD.credits,
  ]);
  const labels = $derived(changedFields.map(field => reviewFieldLabels[field] ?? field[0].toUpperCase() + field.slice(1)));
  const protectedLabels = $derived(changedFields.filter(field => automaticallyProtected.has(field)).map(field => reviewFieldLabels[field]));
</script>

<div class="sticky bottom-[var(--prismedia-bottom-dock-padding,0px)] z-20 flex flex-col gap-3 border-t border-border-default bg-surface-2 px-4 py-3 shadow-lg sm:px-8">
  {#if errors.length > 0}
    <Alert.Root variant="destructive">
      <Alert.Title>Changes need attention</Alert.Title>
      <Alert.Description>
        {#each errors as error (error)}
          <p>{error}</p>
        {/each}
      </Alert.Description>
    </Alert.Root>
  {/if}
  <div class="flex flex-wrap items-center gap-x-4 gap-y-2">
    <div role="status" class="min-w-0 flex-[1_1_16rem] text-sm">
      {#if labels.length}
        <p><strong class="font-medium text-text-primary">{labels.length} {labels.length === 1 ? "change" : "changes"}</strong>
          <span class="ml-2 text-text-secondary">{labels.join(" · ")}</span>
        </p>
        {#if protectedLabels.length}
          <p class="mt-1 flex items-center gap-1.5 text-caption text-text-muted">
            <LockKeyhole class="size-3 shrink-0" aria-hidden="true" />
            Protected from provider updates on save · {protectedLabels.join(", ")}
          </p>
        {/if}
      {:else}
        <span class="text-text-muted">No unsaved changes</span>
      {/if}
    </div>
    <div class="min-w-0 flex-[1_1_24rem]">
      <FormActions stackOnNarrow={false} {onSave} {onCancel} {saving} {saveDisabled} {saveLabel} {cancelLabel} />
    </div>
  </div>
</div>
