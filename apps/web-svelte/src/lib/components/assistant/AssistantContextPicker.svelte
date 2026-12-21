<script lang="ts">
  import { tick } from "svelte";
  import { X } from "@lucide/svelte";
  import { Button, Command, Dialog, Separator } from "@prismedia/ui-svelte";
  import { MAX_CONTEXT_ITEMS, type AssistantContextStore } from "$lib/assistant/assistant-context.svelte";
  import CommandSearchResult from "$lib/components/CommandSearchResult.svelte";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import { fetchEntities, type EntityCard } from "$lib/api/entities";
  import { ENTITY_LIST_SORT } from "$lib/api/generated/codes";
  import { ENTITY_KINDS, labelForEntityKind } from "$lib/entities/entity-codes";
  import AssistantContextChips from "./AssistantContextChips.svelte";

  let { context, onclose }: { context: AssistantContextStore; onclose: () => void } = $props();
  const nsfw = useNsfw();
  let query = $state("");
  let input = $state<HTMLInputElement | null>(null);
  let api = $state<Command.CommandRootApi | null>(null);
  let results = $state.raw<EntityCard[]>([]);
  let cursor = $state<string | null>(null);
  let loading = $state(false);
  let failed = $state(false);
  let loadPage: (() => Promise<void>) | undefined;
  const selected = $derived(new Set(context.pending.map(item => item.id)));
  const full = $derived(selected.size >= MAX_CONTEXT_ITEMS);
  const groups = $derived.by(() => {
    const grouped = new Map<string, EntityCard[]>();
    for (const item of results) {
      if (selected.has(item.id)) continue;
      const group = grouped.get(item.kind);
      if (group) group.push(item);
      else grouped.set(item.kind, [item]);
    }
    return Array.from(grouped, ([kind, items]) => ({ kind, items }));
  });

  $effect(() => {
    const term = query.trim();
    const hideNsfw = nsfw.mode !== "show";
    results = [];
    cursor = null;
    failed = false;
    loading = !!term;
    if (!term) return;
    const controller = new AbortController();
    const signal = controller.signal;
    // Include nested entities such as episodes, seasons and chapters, even without a browse route.
    const search = async () => {
      const after = cursor;
      failed = false;
      loading = true;
      try {
        const page = await fetchEntities({
          kind: ENTITY_KINDS.join(","), query: term, hideNsfw, sort: ENTITY_LIST_SORT.relevance,
          limit: 30, cursor: after ?? undefined,
        }, { signal });
        if (signal.aborted) return;
        if (after && page.nextCursor === after) throw new Error("Search did not advance.");
        results = Array.from(new Map([...results, ...page.items].map(item => [item.id, item])).values());
        cursor = page.nextCursor;
      } catch {
        if (!signal.aborted) failed = true;
      } finally {
        if (!signal.aborted) {
          loading = false;
          await tick();
          if (!after && !signal.aborted) api?.updateSelectedToIndex(0);
        }
      }
    };
    loadPage = search;
    const timer = setTimeout(search, 200);
    return () => { controller.abort(); clearTimeout(timer); loadPage = undefined; };
  });

  function add(item: EntityCard) {
    context.add(item);
    input?.focus();
    input?.select();
  }
</script>

<Dialog open ariaLabel="Add context" onClose={onclose} initialFocus={() => input}
  class="top-[10dvh] bottom-auto my-0 max-h-[80dvh] w-full translate-y-0 overflow-hidden sm:max-w-xl">
  <div class="flex items-center justify-between px-4 pt-3 pb-2">
    <h2 class="font-heading text-base font-medium">Add context</h2>
    <Button size="sm" onclick={onclose}>Done</Button>
  </div>
  {#if selected.size}
    <div class="px-3 pb-2"><AssistantContextChips {context} /></div>
  {/if}
  <Command.Root bind:api shouldFilter={false} loop label="Search library" class="min-h-0 rounded-none">
    <div class="flex items-center gap-1 px-3 pb-2">
      <div class="min-w-0 flex-1">
        <Command.Input bind:ref={input} bind:value={query} aria-label="Search library" placeholder="Search your library…" />
      </div>
      {#if query}
        <Button variant="ghost" size="icon-sm" aria-label="Clear search"
          onkeydown={event => { if (event.key === "Enter") event.stopPropagation(); }}
          onclick={() => { query = ""; input?.focus(); }}><X /></Button>
      {/if}
    </div>
    <Separator />
    <Command.List aria-label="Library items" aria-busy={loading} class="max-h-[45dvh] min-h-0 p-1">
      {#if full}
        <Command.Empty forceMount>Remove an item to add more. Up to {MAX_CONTEXT_ITEMS} per message.</Command.Empty>
      {:else if !query.trim()}
        <Command.Empty forceMount>Search for media, people, studios or collections.</Command.Empty>
      {:else if loading && !results.length}
        <Command.Empty forceMount><span role="status">Searching…</span></Command.Empty>
      {:else if !failed && !groups.length}
        <Command.Empty forceMount>{results.length ? "All matches on this page are included." : "No matches found."}</Command.Empty>
      {/if}
      {#if !full}
        {#each groups as group (group.kind)}
          <Command.Group heading={labelForEntityKind(group.kind)}>
            {#each group.items as item (item.id)}
              <CommandSearchResult {item} onSelect={() => add(item)} />
            {/each}
          </Command.Group>
        {/each}
      {/if}
    </Command.List>
  </Command.Root>
  {#if !full && (failed || cursor)}
    <div class="flex items-center justify-center gap-2 border-t border-border-subtle p-2">
      {#if failed}<span role="alert" class="text-sm text-text-muted">Search couldn’t load.</span>{/if}
      <Button variant="ghost" size="sm" disabled={loading} onclick={() => void loadPage?.()}>
        {failed ? "Retry search" : loading ? "Loading…" : "Show more"}
      </Button>
    </div>
  {/if}
</Dialog>
