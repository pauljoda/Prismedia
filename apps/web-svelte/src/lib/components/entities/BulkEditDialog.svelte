<script lang="ts">
  import { Minus, Plus, RotateCcw, Undo2, X } from "@lucide/svelte";
  import { Badge, Button, Checkbox, Dialog, Meter } from "@prismedia/ui-svelte";
  import EntityPicker, { type EntityPickerItem } from "$lib/components/forms/EntityPicker.svelte";
  import { MAX_BULK_TAGS, type BulkEditor } from "$lib/entities/bulk-edit.svelte";
  import { ENTITY_KIND } from "$lib/entities/entity-codes";
  import { searchEntityPickerItems } from "$lib/entities/entity-picker-search";
  import { useNsfw } from "$lib/nsfw/store.svelte";

  let { editor, onClose }: { editor: BulkEditor; onClose: () => void } = $props();
  const nsfw = useNsfw();
  const hideNsfw = $derived(nsfw.mode !== "show");
  const overLimit = $derived(editor.addTags.length + editor.removeTags.length > MAX_BULK_TAGS);
  const checkboxId = $props.id();
  let heading = $state<HTMLParagraphElement>();
  let expanded = $state(false);

  function items(count: number) {
    return `${count.toLocaleString()} ${count === 1 ? "item" : "items"}`;
  }

  async function findTags(query: string, excluded: EntityPickerItem[]) {
    const tags = await searchEntityPickerItems(ENTITY_KIND.tag, query, { hideNsfw });
    return tags.filter(tag => !excluded.some(other => other.id === tag.id));
  }

  const title = $derived.by(() => {
    if (editor.isUndoing) return "Undoing changes";
    if (editor.isApplying) return "Applying changes";
    if (editor.busy) return "Checking selected items";
    if (editor.isPreview) return "Review changes";
    if (editor.isUndoResult) return "Undo results";
    if (editor.isResult) return "Edit results";
    return `Edit ${items(editor.ids.length)}`;
  });

  const preview = $derived([
    ...editor.previewItems.filter(item => item.willChange),
    ...editor.previewItems.filter(item => !item.willChange),
  ]);

  // Keep focus inside the dialog when a step replaces the active button.
  $effect(() => {
    title;
    heading?.focus();
    expanded = false;
  });
</script>

{#snippet count(label: string, value: number)}
  <div class="flex flex-col-reverse gap-1">
    <dt class="text-label text-muted-foreground">{label}</dt>
    <dd class="tabular-nums text-lg leading-tight">{value.toLocaleString()}</dd>
  </div>
{/snippet}

{#snippet tagSummary(label: string, tags: EntityPickerItem[])}
  {#if tags.length}
    <div class="flex flex-wrap items-center gap-1.5">
      <span class="min-w-24 text-muted-foreground">{label}</span>
      {#each tags as tag (tag.id)}
        <Badge class="max-w-full"><span class="truncate" title={tag.title}>{tag.title}</span></Badge>
      {/each}
    </div>
  {/if}
{/snippet}

<Dialog open {onClose} ariaLabel={title} initialFocus={() => heading ?? null}
  dismissible={!editor.busy} class="w-[34rem] overflow-hidden">
  <div class="flex shrink-0 items-center justify-between gap-2 px-4 pt-3 sm:px-5 sm:pt-4">
    <p bind:this={heading} tabindex="-1" class="font-heading text-lg font-semibold outline-none">{title}</p>
    {#if !editor.busy}
      <Button variant="ghost" size="icon" aria-label="Close" onclick={onClose}><X /></Button>
    {/if}
  </div>

  <div class="min-h-0 space-y-4 overflow-y-auto px-4 pt-1 pb-5 sm:px-5">
    {#if editor.busy}
      <div role="status" class="pt-3">
        <Meter value={editor.processedCount} max={editor.totalCount}
          label={`${editor.processedCount.toLocaleString()} of ${items(editor.totalCount)}`} />
      </div>
    {:else if editor.isDraft || editor.isPreview}
      <p class="text-sm text-muted-foreground">
        Changes affect everyone who uses this library.
        {#if editor.isPreview && editor.hasHistory && editor.plannedCount}
          Applying replaces the previous edit in this tab’s history.
        {/if}
      </p>
      {#if editor.isDraft}
        <div class="grid grid-cols-1 gap-4 sm:grid-cols-2">
          {#key hideNsfw}
            <EntityPicker label="Tags to add" icon={Plus} addNewLabel="tag" placeholder="Find existing tags…"
              values={editor.addTags} onChange={tags => editor.addTags = tags}
              onSearch={query => findTags(query, editor.removeTags)} />
            <EntityPicker label="Tags to remove" icon={Minus} addNewLabel="tag" placeholder="Find existing tags…"
              values={editor.removeTags} onChange={tags => editor.removeTags = tags}
              onSearch={query => findTags(query, editor.addTags)} />
          {/key}
        </div>
        {#if overLimit}
          <p role="alert" class="text-sm text-destructive">Choose up to {MAX_BULK_TAGS} tags across both fields.</p>
        {/if}
        <label for={checkboxId} class="flex min-h-control cursor-pointer items-center gap-2 text-sm font-medium">
          <Checkbox id={checkboxId} size="md" checked={editor.markOrganized}
            onchange={checked => editor.markOrganized = checked} />
          Mark as organized
        </label>
      {:else}
        <div class="space-y-2 text-sm">
          {@render tagSummary("Add tags", editor.addTags)}
          {@render tagSummary("Remove tags", editor.removeTags)}
          {#if editor.markOrganized}<p>Mark as organized</p>{/if}
        </div>
      {/if}
    {/if}

    {#if editor.isResult && editor.lastChanges}
      {@const changes = editor.lastChanges}
      <p class="text-sm text-muted-foreground">
        {[
          changes.addTagIds.length && `Add ${changes.addTagIds.length} ${changes.addTagIds.length === 1 ? "tag" : "tags"}`,
          changes.removeTagIds.length && `Remove ${changes.removeTagIds.length} ${changes.removeTagIds.length === 1 ? "tag" : "tags"}`,
          changes.markOrganized && "Mark as organized",
        ].filter(Boolean).join(" · ")}
      </p>
    {/if}

    {#if !editor.busy && (editor.isPreview || editor.isResult)}
      <dl class={["grid gap-y-3 border-y border-border py-3", editor.failedCount ? "grid-cols-2 sm:grid-cols-4" : "grid-cols-3"]}>
        {#if editor.isPreview}
          {@render count("Will change", editor.plannedCount)}
        {:else if editor.isUndoResult}
          {@render count("Undone", editor.undoneCount)}
        {:else}
          {@render count("Changed", editor.changedCount)}
        {/if}
        {@render count("Unchanged", editor.unchangedCount)}
        {@render count("Skipped", editor.skippedCount)}
        {#if editor.failedCount}{@render count("Unconfirmed", editor.failedCount)}{/if}
      </dl>
      {#if editor.isPreview}
        {#if !editor.plannedCount}
          <p class="text-sm">No changes to apply.</p>
        {/if}
        <ul aria-label="Selected items" class="space-y-2 text-sm">
          {#each expanded ? preview : preview.slice(0, 4) as item (item.entityId)}
            <li class="flex items-center justify-between gap-3">
              <span class="truncate" title={item.title ?? undefined}>{item.title || "Unavailable item"}</span>
              <span class="shrink-0 text-label text-muted-foreground">
                {item.skipped ? "Skipped" : item.willChange ? "Will change" : "Unchanged"}
              </span>
            </li>
          {/each}
        </ul>
        {#if preview.length > 4}
          <Button variant="outline" size="sm" aria-expanded={expanded} onclick={() => expanded = !expanded}>
            {expanded ? "Show fewer" : `Show all ${items(preview.length)}`}
          </Button>
        {/if}
      {/if}
      {#if editor.skippedCount}
        <p class="text-sm text-muted-foreground">Skipped items were unavailable or had changed.</p>
      {/if}
      {#if editor.isResult && (editor.canRetry || editor.canUndo)}
        {#if editor.canRetry}
          <p class="text-sm">
            {editor.isUndoResult
              ? "Retry to confirm interrupted changes and finish undoing this edit."
              : "Retry to confirm interrupted changes before you can undo this edit."}
          </p>
        {/if}
        <p class="text-sm text-muted-foreground">
          Use <strong>{editor.canRetry ? "Resume edit" : "Last edit"}</strong> in the header to reopen this result.
          It’s available until you close the tab or apply another edit.
        </p>
      {/if}
    {/if}
    {#if editor.error}<p role="alert" class="text-sm text-destructive [overflow-wrap:anywhere]">{editor.error}</p>{/if}
  </div>

  {#if !editor.busy}
    <div class="flex shrink-0 flex-wrap items-center justify-end gap-2 border-t border-border px-4 py-3 sm:px-5">
      {#if editor.isDraft}
        <Button variant="ghost" onclick={onClose}>Cancel</Button>
        <Button disabled={overLimit || !editor.canPreview} onclick={() => void editor.preview()}>Preview changes</Button>
      {:else if editor.isPreview}
        <Button variant="ghost" onclick={() => editor.edit()}>Back</Button>
        <Button disabled={!editor.canApply} onclick={() => void editor.apply()}>
          {editor.plannedCount ? `Apply to ${items(editor.plannedCount)}` : "Apply changes"}
        </Button>
      {:else if editor.isResult}
        {#if editor.canUndo}
          <Button variant="outline" class="mr-auto" onclick={() => void editor.undo()}><Undo2 />Undo</Button>
        {/if}
        {#if editor.canRetry}
          <Button variant="outline" onclick={() => void editor.retry()}><RotateCcw />Retry unconfirmed</Button>
        {/if}
        <Button onclick={onClose}>Done</Button>
      {/if}
    </div>
  {/if}
</Dialog>
