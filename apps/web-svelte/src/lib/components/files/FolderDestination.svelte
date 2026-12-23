<script lang="ts">
  import { ArrowUp, ChevronRight, Folder, Loader2 } from "@lucide/svelte";
  import { Badge, Button } from "@prismedia/ui-svelte";
  import { untrack } from "svelte";
  import { fetchFileChildren, type FileEntry } from "$lib/api/files";
  import { FILE_ENTRY_KIND } from "$lib/api/generated/codes";
  import { parentPath } from "$lib/files/file-tree-state";

  let { rootId, startFolder, blocked, disabled, onChoose }: {
    rootId: string;
    startFolder: string;
    blocked: string[];
    disabled: boolean;
    onChoose: (path: string) => void;
  } = $props();

  let folder = $state(untrack(() => startFolder));
  let folders = $state<FileEntry[]>([]);
  let loading = $state(false);
  let unavailable = $state(false);

  function choose(path: string) {
    folder = path;
    onChoose(path);
  }

  $effect(() => {
    const controller = new AbortController();
    const { signal } = controller;
    const excluded = new Set(blocked);
    loading = true;
    unavailable = false;
    folders = [];
    void fetchFileChildren(rootId, folder, { signal }).then(response => {
      if (signal.aborted) return;
      folders = response.entries.filter(item =>
        item.kind === FILE_ENTRY_KIND.directory && !excluded.has(item.path));
    }).catch(() => {
      if (!signal.aborted) unavailable = true;
    }).finally(() => {
      if (!signal.aborted) loading = false;
    });
    return () => controller.abort();
  });
</script>

<section class="min-w-0 space-y-2" aria-label="Browse destination folders">
  <p class="text-xs text-text-muted">Choose a folder or edit the path below.</p>
  <div class="rounded-sm border border-border-subtle bg-surface-1">
    <div class="flex items-center gap-2 border-b border-border-subtle px-2 py-1.5">
      <Button type="button" variant="secondary" size="icon-sm" aria-label="Parent folder" disabled={disabled || !folder}
        onclick={() => choose(parentPath(folder))}><ArrowUp /></Button>
      <span class="min-w-0 tabular-nums text-xs [overflow-wrap:anywhere]">/{folder}</span>
    </div>
    <div class="max-h-[24dvh] overflow-y-auto p-1">
      {#if loading}
        <Loader2 class="m-2 size-4 animate-spin" aria-label="Loading folders" />
      {:else if !folders.length}
        <p class="p-2 text-xs text-text-muted">{unavailable ? "Couldn’t load folders here." : "No other folders here."}</p>
      {:else}
        {#each folders as item (item.path)}
          <Button type="button" variant="ghost" size="sm" class="h-auto min-h-9 w-full justify-start whitespace-normal text-left"
            {disabled} onclick={() => choose(item.path)}>
            <Folder /><span class="min-w-0 grow [overflow-wrap:anywhere]">{item.name}</span>
            {#if item.excluded}<Badge>Excluded</Badge>{/if}
            <ChevronRight />
          </Button>
        {/each}
      {/if}
    </div>
  </div>
</section>
