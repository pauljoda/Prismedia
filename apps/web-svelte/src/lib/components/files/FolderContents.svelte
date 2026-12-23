<script lang="ts">
  import { Badge, Button, Checkbox, SearchInput, Select } from "@prismedia/ui-svelte";
  import { ArrowDown, ArrowUp, ChevronRight, File, FileAudio, FileImage, FileText, FileVideo, Folder, FolderInput, HardDrive, ShieldOff, Trash2, Undo2, X } from "@lucide/svelte";
  import { SvelteSet } from "svelte/reactivity";
  import { FILE_ENTRY_KIND } from "$lib/api/generated/codes";
  import { formatFileSize, type FileTreeNodeMeta } from "$lib/files/file-tree-state";
  import type { FileActionId } from "$lib/files/file-actions";

  let { entries, onOpen, onBulk, libraries = false, readOnly = false }: {
    entries: FileTreeNodeMeta[];
    onOpen: (treePath: string) => void;
    onBulk?: (action: FileActionId, selection: FileTreeNodeMeta[]) => void;
    libraries?: boolean;
    readOnly?: boolean;
  } = $props();

  let query = $state("");
  let sort = $state("name");
  let descending = $state(false);
  const checked = new SvelteSet<string>();
  const selectable = $derived(!readOnly && !libraries && !!onBulk);
  const sortOptions = [
    { value: "name", label: "Name" },
    { value: "modified", label: "Modified" },
    { value: "size", label: "Size" },
  ];
  const names = new Intl.Collator(undefined, { numeric: true, sensitivity: "base" });
  const date = new Intl.DateTimeFormat(undefined, { dateStyle: "medium" });
  const filtered = $derived.by(() => {
    const words = query.trim().toLowerCase().split(/\s+/);
    return entries.filter(entry => words.every(word => entry.name.toLowerCase().includes(word))).sort((a, b) => {
      if (sort === "name" && a.kind !== b.kind) return a.kind === FILE_ENTRY_KIND.directory ? -1 : 1;
      const order = sort === "size" ? Number(a.sizeBytes ?? -1) - Number(b.sizeBytes ?? -1)
        : sort === "modified" ? (a.modifiedAt ?? "").localeCompare(b.modifiedAt ?? "") : 0;
      return (descending ? -1 : 1) * (order || names.compare(a.name, b.name));
    });
  });

  const pageSize = 100;
  let limit = $state(pageSize);
  const shown = $derived(filtered.slice(0, limit));
  const selection = $derived(shown.filter(item => checked.has(item.treePath)));
  const total = $derived(selection.reduce((size, item) => size + Number(item.sizeBytes), 0));
  const folders = $derived(entries.filter(entry => entry.kind === FILE_ENTRY_KIND.directory).length);

  $effect(() => {
    // A filter or refresh must never leave a hidden path selected for deletion.
    const visible = new Set(shown.map(entry => entry.treePath));
    for (const path of checked) if (!visible.has(path)) checked.delete(path);
  });

  function icon(entry: FileTreeNodeMeta) {
    if (libraries) return HardDrive;
    if (entry.kind === FILE_ENTRY_KIND.directory) return Folder;
    if (entry.mimeType?.startsWith("video/")) return FileVideo;
    if (entry.mimeType?.startsWith("audio/")) return FileAudio;
    if (entry.mimeType?.startsWith("image/")) return FileImage;
    if (entry.mimeType?.startsWith("text/")) return FileText;
    return File;
  }
</script>

<section aria-label={libraries ? "Libraries" : "Folder contents"} class="min-w-0">
  {#if !libraries}
    <div class="mb-3 flex flex-wrap items-center gap-2">
      <div class="min-w-0 flex-[1_1_13rem]">
        <SearchInput ariaLabel="Filter this folder" placeholder="Filter this folder" bind:value={query} />
      </div>
      <div class="flex min-w-0 grow basis-36 items-center gap-1 sm:grow-0">
        <div class="min-w-0 grow"><Select size="sm" ariaLabel="Sort by" options={sortOptions} value={sort}
          onchange={next => { sort = next; descending = next !== "name"; }} /></div>
        <Button variant="secondary" size="icon-sm" onclick={() => descending = !descending}
          aria-label={descending ? "Sort ascending" : "Sort descending"}>
          {#if descending}<ArrowDown />{:else}<ArrowUp />{/if}
        </Button>
      </div>
    </div>
  {/if}
  {#if !shown.length}
    <div class="flex flex-wrap items-center gap-3 rounded-md border border-dashed border-border-default p-4 text-sm text-text-muted">
      <Folder class="size-5" />
      {#if query.trim()}
        No matches in this folder.
        <Button variant="secondary" size="sm" onclick={() => query = ""}>Clear filter</Button>
      {:else if libraries}
        No libraries are available.
      {:else}
        This folder is empty.{!readOnly ? " Drop files here or use Upload." : ""}
      {/if}
    </div>
  {:else}
    <div class="rounded-md border border-border-subtle bg-surface-1">
      {#if !libraries}
        <div class="flex min-h-11 flex-wrap items-center gap-x-3 gap-y-2 rounded-t-md border-b border-border-subtle bg-surface-2 px-3 py-2 text-xs text-text-muted">
          {#if selectable}
            <Checkbox aria-label="Select all shown items" checked={selection.length === shown.length}
              indeterminate={selection.length > 0 && selection.length < shown.length}
              onchange={value => { if (value) shown.forEach(item => checked.add(item.treePath)); else checked.clear(); }} />
          {/if}
          {#if selection.length}
            <span class="mr-auto text-text-primary">{selection.length} selected{total > 0 && selection.every(item => item.sizeBytes != null) ? ` · ${formatFileSize(total)}` : ""}</span>
            <div class="flex flex-wrap gap-1.5">
              <Button variant="secondary" size="sm" onclick={() => onBulk?.("move", selection)}><FolderInput />Move</Button>
              {#if selection.every(item => !item.excluded)}
                <Button variant="secondary" size="sm" onclick={() => onBulk?.("exclude", selection)}><ShieldOff />Exclude</Button>
              {:else if selection.every(item => item.excluded)}
                <Button variant="secondary" size="sm" onclick={() => onBulk?.("remove-exclusion", selection)}><Undo2 />Include</Button>
              {/if}
              <Button variant="danger" size="icon-sm" aria-label="Delete selected" onclick={() => onBulk?.("delete", selection)}><Trash2 /></Button>
              <Button variant="ghost" size="icon-sm" aria-label="Clear selection" onclick={() => checked.clear()}><X /></Button>
            </div>
          {:else if query.trim() || shown.length < entries.length}
            {shown.length} of {filtered.length} shown
          {:else}
            {folders} {folders === 1 ? "folder" : "folders"} · {entries.length - folders} {entries.length - folders === 1 ? "file" : "files"}
          {/if}
          {#if !selection.length}
            <span class="column-headings ml-auto gap-3 pr-8 text-text-muted">
              <span>Modified</span><span class="text-right">Size</span>
            </span>
          {/if}
        </div>
      {/if}
      {#each shown as entry (entry.treePath)}
        {@const Icon = icon(entry)}
        {@const folder = entry.kind === FILE_ENTRY_KIND.directory}
        <div class="flex min-w-0 items-center gap-2 border-b border-border-subtle px-3 last:border-0 hover:bg-surface-2">
          {#if selectable}
            <Checkbox aria-label={`Select ${entry.name}`} checked={checked.has(entry.treePath)}
              onchange={value => { if (value) checked.add(entry.treePath); else checked.delete(entry.treePath); }} />
          {/if}
          <Button variant="ghost" size="sm" class="h-auto min-h-12 min-w-0 flex-1 justify-start gap-3 whitespace-normal px-1 py-2 text-left"
            aria-label={`Open ${entry.name}`} onclick={() => onOpen(entry.treePath)}>
            <Icon class={folder ? "size-4 text-text-primary" : "size-4 text-text-muted"} />
            <span class="file-row min-w-0 grow items-center gap-x-3 gap-y-1">
              <span class="min-w-0 [overflow-wrap:anywhere]">{entry.name}</span>
              {#if entry.excluded || (libraries && entry.isReadOnly)}
                <Badge>{entry.excluded ? "Excluded" : "Read-only"}</Badge>
              {:else}<span></span>{/if}
              <span class="text-xs font-normal text-text-muted">{entry.modifiedAt ? date.format(new Date(entry.modifiedAt)) : ""}</span>
              <span class="text-right tabular-nums text-xs font-normal text-text-muted">{entry.sizeBytes != null ? formatFileSize(Number(entry.sizeBytes)) : ""}</span>
            </span>
            {#if folder}<ChevronRight class="text-text-muted" />{:else}<span class="size-4 shrink-0"></span>{/if}
          </Button>
        </div>
      {/each}
    </div>
    {#if filtered.length > shown.length}
      <Button class="mt-2 w-full" size="sm" variant="secondary" onclick={() => limit += pageSize}>Show {Math.min(pageSize, filtered.length - shown.length)} more</Button>
    {/if}
  {/if}
</section>

<style>
  section { container-type: inline-size; }
  .column-headings { display: none; }
  .file-row { display: flex; flex-wrap: wrap; }
  .file-row > :first-child { width: 100%; }
  .file-row > :empty { display: none; }
  @container (min-width: 38rem) {
    .column-headings { display: grid; grid-template-columns: 8rem 6rem; }
    .file-row { display: grid; grid-template-columns: minmax(0, 1fr) auto 8rem 6rem; }
    .file-row > :empty { display: block; }
  }
</style>
