<script lang="ts">
  import { untrack } from "svelte";
  import { Button, Popover, SearchInput, buttonVariants } from "@prismedia/ui-svelte";
  import { ChevronDown, ChevronLeft, ChevronRight, Check } from "@lucide/svelte";
  import { previewSources, type VisualFilterSource } from "$lib/entities/visual-filters";

  let { entityId, hideNsfw, selected = $bindable(), gallery }: {
    entityId: string; hideNsfw: boolean; selected?: VisualFilterSource; gallery: boolean;
  } = $props();
  let rows = $state.raw<VisualFilterSource[]>([]);
  let query = $state("");
  let offset = $state(0);
  let total = $state(0);
  let open = $state(false);
  let busy = $state(true);
  let failed = $state(false);
  let retry = $state(0);
  const label = $derived(gallery ? "Preview image" : "Preview episode");
  function caption(item: VisualFilterSource) {
    return [item.seasonTitle, item.title].filter(Boolean).join(" · ");
  }
  $effect(() => {
    retry;
    const search = query.trim();
    const start = offset;
    const abort = new AbortController();
    const signal = abort.signal;
    busy = true;
    failed = false;
    const timer = setTimeout(async () => {
      try {
        const page = await previewSources(entityId, search, start, hideNsfw, signal);
        if (signal.aborted) return;
        rows = page.items;
        total = Number(page.total);
        if (!untrack(() => selected) && !start && !search) selected = page.items[0];
      } catch {
        if (!signal.aborted) failed = true;
      } finally {
        if (!signal.aborted) busy = false;
      }
    }, search ? 180 : 0);
    return () => { clearTimeout(timer); abort.abort(); };
  });
</script>

<Popover.Root bind:open>
  <Popover.Trigger class={buttonVariants({variant:"secondary"}) + " min-w-0 w-full justify-between gap-2"}
    aria-label={selected ? label + ", " + caption(selected) : label}>
    <span class="truncate">{selected ? caption(selected) : failed ? "Retry preview" : busy ? "Loading…" : "Choose source"}</span>
    <ChevronDown />
  </Popover.Trigger>
  <Popover.Content align="start" class="w-[min(30rem,90vw)] grid gap-2 p-2">
    <SearchInput maxlength={256} ariaLabel={label} placeholder={gallery ? "Search images" : "Search episodes"}
      bind:value={() => query, (value) => { query = value; offset = 0; }} />
    {#if failed}
      <Button variant="ghost" onclick={() => retry++}>Retry loading sources</Button>
    {:else if busy}
      <p role="status" class="p-3 text-sm">Loading…</p>
    {:else}
      {#key rows}
        <div class="max-h-[min(42dvh,22rem)] overflow-y-auto">
          {#each rows as row (row.entityId)}
            <Button variant="ghost" class="w-full h-auto min-h-11 justify-start whitespace-normal py-2 text-left"
              aria-pressed={selected?.entityId === row.entityId} onclick={() => { selected = row; open = false; }}>
              <span class="flex-1">{caption(row)}</span>
              {#if row.hasOverride}<span class="text-xs text-text-secondary">Override</span>{/if}
              {#if selected?.entityId === row.entityId}<Check />{/if}
            </Button>
          {:else}
            <p class="p-3 text-sm">No matching sources.</p>
          {/each}
        </div>
      {/key}
      {#if offset || rows.length < total}
        <div class="flex items-center justify-between text-sm">
          <Button size="icon" variant="ghost" aria-label="Previous sources" disabled={!offset}
            onclick={() => offset = Math.max(0, offset - 30)}><ChevronLeft /></Button>
          {offset + 1}–{offset + rows.length} of {total}
          <Button size="icon" variant="ghost" aria-label="Next sources" disabled={offset + rows.length >= total}
            onclick={() => offset += rows.length}><ChevronRight /></Button>
        </div>
      {/if}
    {/if}
  </Popover.Content>
</Popover.Root>
