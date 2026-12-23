<script lang="ts">
  import { afterNavigate, goto } from "$app/navigation";
  import { page } from "$app/state";
  import type { Snapshot } from "@sveltejs/kit";
  import { tick } from "svelte";
  import { SvelteSet } from "svelte/reactivity";
  import { fetchEntities } from "$lib/api/entities";
  import { Search, SearchX, AlertTriangle, SlidersHorizontal, Loader2, CornerDownLeft } from "@lucide/svelte";
  import { Badge, Button, buttonVariants, SearchInput } from "@prismedia/ui-svelte";
  import SearchResultGroup from "$lib/components/SearchResultGroup.svelte";
  import BulkSelectionBar from "$lib/components/entities/BulkSelectionBar.svelte";
  import ToolbarShell from "$lib/components/entities/ToolbarShell.svelte";
  import { isMediaEntityKind } from "$lib/entities/entity-codes";
  import { useBulkEditor } from "$lib/entities/bulk-edit.svelte";
  import StatePlaceholder from "$lib/components/StatePlaceholder.svelte";
  import PinSearch from "$lib/components/PinSearch.svelte";
  import SearchFilters from "$lib/components/SearchFilters.svelte";
  import SearchDiscovery from "$lib/components/SearchDiscovery.svelte";
  import { hasSearchCriteria, parseSearchParams, searchHref } from "$lib/search/search-url";
  import { buildHrefWithFrom } from "$lib/back-navigation";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import { ALL_SEARCH_KINDS, type SearchEntityKind, type SearchResponse } from "$lib/search/models";
  import { firstSearchResult, loadMoreSearchResults, searchEntities } from "$lib/search/entity-search";
  import { DISCOVERABLE_REQUEST_KINDS } from "$lib/requests/request-helpers";
  import { useSession } from "$lib/stores/session.svelte";

  const nsfw = useNsfw();
  const session = useSession();
  const bulkEditor = useBulkEditor();
  const GROUP_PAGE_SIZE = 20;

  const filterId = $props.id();
  const initial = parseSearchParams(new URLSearchParams(page.url.search));
  let query = $state(initial.query);
  let activeKinds = $state<SearchEntityKind[]>(initial.kinds);
  let filtersOpen = $state(false);
  let minRating = $state(initial.minRating);
  let filters = $state.raw(initial.filters);
  let findingRelated = $state(false);
  let results = $state<SearchResponse | null>(null);
  let loading = $state(false);
  let failed = $state(false);
  let loadingMore = $state(false);
  let moreFailed = $state(false);
  let retry = $state(0);
  let inputRef = $state<HTMLInputElement | null>(null);
  let searchGeneration = 0;
  let surface: HTMLDivElement;
  let expanded = $state<Partial<Record<SearchEntityKind, number>>>({});
  let extraPages = 0;
  let selectionActive = $state(false);
  const selecting = $derived(session.isAdmin && selectionActive);
  const selected = new SvelteSet<string>();
  // Both the card list and Select all use this exact slice, excluding collapsed and unloaded matches.
  const displayedGroups = $derived((results?.groups ?? []).map(group => {
    const count = expanded[group.kind] ?? GROUP_PAGE_SIZE;
    const items = group.items.slice(0, count);
    return { group: { ...group, items }, media: isMediaEntityKind(group.kind), remaining: group.items.length - items.length, count };
  }));
  const visibleIds = $derived(displayedGroups.flatMap(({ group, media }) => media ? group.items.map(item => item.id) : []));
  const selectedIds = $derived(visibleIds.filter(id => selected.has(id)));

  function setSelectionActive(active: boolean) {
    selectionActive = active;
    if (!active) selected.clear();
  }

  function setSelected(id: string, value: boolean) {
    if (value) selected.add(id);
    else selected.delete(id);
  }

  // Keep only navigation state. Re-fetch every page under the current permissions.
  interface SearchPosition {
    userId?: string;
    hideNsfw: boolean;
    expanded: typeof expanded;
    extraPages: number;
    focusPath?: string;
    top: number;
    filtersOpen: boolean;
  }
  let pendingPosition: SearchPosition | undefined;
  export const snapshot: Snapshot<SearchPosition> = {
    capture: () => {
      const link = document.activeElement;
      return {
        userId: session.user?.id, hideNsfw: nsfw.mode === "off", expanded: { ...expanded }, extraPages,
        focusPath: link instanceof HTMLAnchorElement && surface.contains(link) ? link.pathname : undefined,
        top: surface.closest("main")?.scrollTop ?? 0, filtersOpen,
      };
    },
    restore: position => {
      if (!position || position.userId !== session.user?.id || position.hideNsfw !== (nsfw.mode === "off")) return;
      pendingPosition = ready ? position : undefined;
      filtersOpen = position.filtersOpen;
    },
  };

  const criteria = $derived({ query, kinds: activeKinds, minRating, filters });
  const ready = $derived(hasSearchCriteria(criteria));
  const hasQuery = $derived(query.trim().length >= 2);
  const topResult = $derived(firstSearchResult(results));
  const allKinds = $derived(activeKinds.length === ALL_SEARCH_KINDS.length);
  const filterCount = $derived(Number(!allKinds) + Number(minRating != null) + Object.keys(filters).length);
  const hasFilters = $derived(filterCount > 0);
  const loadedCount = $derived(results?.groups.reduce((total, group) => total + group.items.length, 0) ?? 0);
  const incomplete = $derived(findingRelated || Boolean(results?.continuation));
  const requestHref = $derived.by(() => {
    if (!session.canRequestContent || !hasQuery || results?.continuation) return null;
    const params = new URLSearchParams({ title: query.trim() });
    if (activeKinds.length === 1) {
      const matches = DISCOVERABLE_REQUEST_KINDS.filter(info => info.entityKind === activeKinds[0]);
      if (matches.length === 1) params.set("kind", matches[0].kind);
    }
    return `/request?${params}`;
  });
  const currentPath = $derived(searchHref(criteria));

  // The command palette can navigate to another search while this page stays mounted.
  afterNavigate(({ to }) => {
    if (!to?.url || to.url.pathname !== "/search" || to.url.pathname + to.url.search === currentPath) return;
    const incoming = parseSearchParams(to.url.searchParams);
    query = incoming.query;
    activeKinds = incoming.kinds;
    minRating = incoming.minRating;
    filters = incoming.filters;
    filtersOpen = false;
  });

  // Keep typing local. Only explicit navigation should restart the page or change focus.
  $effect(() => {
    if (!window.matchMedia?.("(pointer: coarse)").matches) inputRef?.focus({ preventScroll: true });
  });
  $effect(() => {
    const href = currentPath;
    const timer = window.setTimeout(() => {
      if (href !== page.url.pathname + page.url.search) {
        void goto(href, { replaceState: true, reset: false });
      }
    }, 200);
    return () => window.clearTimeout(timer);
  });

  function chooseKinds(selected: string[]) {
    const kinds = ALL_SEARCH_KINDS.filter(kind => selected.includes(kind));
    activeKinds = kinds.length ? kinds : [...ALL_SEARCH_KINDS];
  }

  $effect(() => {
    const search = criteria;
    const hideNsfw = nsfw.mode === "off";
    void retry;
    void bulkEditor.version;
    setSelectionActive(false);
    searchGeneration += 1;
    const controller = new AbortController();
    expanded = {};
    extraPages = 0;
    results = null;
    findingRelated = false;
    failed = false;
    loadingMore = false;
    moreFailed = false;
    loading = ready;
    if (!ready) return;
    const timer = window.setTimeout(async () => {
      const position = pendingPosition;
      pendingPosition = undefined;
      if (position) expanded = position.expanded;
      try {
        let data = await searchEntities({
          ...search, hideNsfw, signal: controller.signal,
          directLimit: 160, relatedSourceLimit: 6, relatedLimitPerSource: 60,
          onDirectResults: (direct) => {
            if (controller.signal.aborted || position?.extraPages) return;
            results = direct;
            loading = false;
            findingRelated = true;
          },
        });
        if (controller.signal.aborted) return;
        results = data;
        if (position) {
          while (extraPages < position.extraPages && data.continuation && !data.partialFailure) {
            data = await loadMoreSearchResults(data, params => fetchEntities(params, { signal: controller.signal }));
            if (controller.signal.aborted) return;
            results = data;
            extraPages++;
          }
          findingRelated = false;
          loading = false;
          await tick();
          if (controller.signal.aborted) return;
          const main = surface.closest("main");
          if (main) main.scrollTop = position.top;
          if (position.focusPath) {
            const target = [...surface.querySelectorAll<HTMLAnchorElement>("a.entity-thumbnail")]
              .find(link => link.pathname === position.focusPath);
            target?.focus({ preventScroll: true });
            target?.scrollIntoView?.({ block: "nearest" });
          }
        }
      } catch {
        if (!controller.signal.aborted) failed = true;
      } finally {
        if (!controller.signal.aborted) {
          loading = false;
          findingRelated = false;
        }
      }
    }, 300);
    return () => { pendingPosition = undefined; controller.abort(); window.clearTimeout(timer); };
  });

  function clearFilters() {
    minRating = null;
    filters = {};
    activeKinds = [...ALL_SEARCH_KINDS];
  }

  async function loadMore() {
    if (!results?.continuation || loadingMore) return;
    const current = results;
    const generation = searchGeneration;
    loadingMore = true;
    moreFailed = false;
    try {
      const next = await loadMoreSearchResults(current);
      if (results === current) {
        results = next;
        extraPages++;
      }
    } catch {
      if (results === current) moreFailed = true;
    } finally {
      // A new search resets the loading state and owns its own continuation.
      if (searchGeneration === generation) loadingMore = false;
    }
  }
</script>

<svelte:head><title>Search · Prismedia</title></svelte:head>

<div bind:this={surface} class="flex min-w-0 flex-col gap-6">
  <div class={["flex min-w-0 flex-col gap-3", topResult && results && "-mb-5"]}>
    <div class="flex items-center gap-2">
      <SearchInput bind:element={inputRef} bind:value={query} ariaLabel="Search everything" class="min-w-0 flex-1 min-h-12 px-1 sm:min-h-14 sm:px-2 bg-surface-1" inputClass="text-base md:text-lg" searchIconClass="size-5" placeholder="Search your library…" {loading}
        onkeydown={event => {
          if (event.key === "Enter" && !event.isComposing && topResult && !loading && !selecting) {
            event.preventDefault();
            void goto(buildHrefWithFrom(topResult.href, currentPath));
          }
        }} />
      <Button variant={filtersOpen ? "secondary" : "outline"} class="shrink-0 min-h-12 sm:min-h-14 sm:px-5 text-base" aria-expanded={filtersOpen} aria-controls={filterId} onclick={() => { filtersOpen = !filtersOpen; }}>
        <SlidersHorizontal data-icon="inline-start" /><span class="max-sm:sr-only">Filters</span>
        {#if hasFilters}<Badge variant="secondary">{filterCount}</Badge>{/if}
      </Button>
      {#if ready}<PinSearch {criteria} />{/if}
    </div>
    <SearchFilters id={filterId} open={filtersOpen} kinds={activeKinds} {filters} {minRating}
      onKinds={chooseKinds} onChange={next => { filters = next; }} onRating={value => { minRating = value; }}
      onReset={clearFilters} onDone={() => { filtersOpen = false; }} />
  </div>
  {#if topResult && results}
    <ToolbarShell sticky={selecting}>
      <div class="flex min-w-0 items-center gap-3">
        <div class="flex min-w-0 flex-wrap items-center gap-2" class:hidden={selecting}>
          <span class="shrink-0 text-sm text-muted-foreground" role="status">
            {#if results.totalCount != null && results.totalCount > loadedCount}
              {loadedCount} of {results.totalCount.toLocaleString()} matches
            {:else}
              {loadedCount} {loadedCount === 1 ? "match" : "matches"}{incomplete ? " so far" : ""}
            {/if}
          </span>
          {#if allKinds && results.groups.length > 1 && !filtersOpen}
            <span class="mx-1 hidden h-4 border-l border-border sm:block" aria-hidden="true"></span>
            {#each results.groups as group (group.kind)}
              <Button variant="outline" size="sm" onclick={() => chooseKinds([group.kind])}>
                {group.label} <span class="tabular-nums text-xs text-muted-foreground">{group.total}{incomplete ? "+" : ""}</span>
              </Button>
            {/each}
          {/if}
        </div>
        {#if !selecting}
          <a href={buildHrefWithFrom(topResult.href, currentPath)}
            class="ml-auto hidden min-w-0 max-w-[40%] items-center gap-1.5 text-sm text-muted-foreground hover:text-foreground md:flex">
            <CornerDownLeft class="size-3.5 shrink-0" aria-hidden="true" />
            <span class="truncate">Open {topResult.title}{topResult.thumbnail?.subtitle ? ` · ${topResult.thumbnail.subtitle}` : ""}</span>
          </a>
        {/if}
        {#if session.isAdmin && visibleIds.length}
          <BulkSelectionBar
            variant="inline"
            class={selecting ? "paper w-full rounded-md bg-surface-2 p-2 shadow-card" : "ml-auto shrink-0 md:ml-0"}
            {selectionActive}
            {selectedIds}
            selectedCount={selectedIds.length}
            onSelectionActiveChange={setSelectionActive}
            onClearSelection={() => selected.clear()}
            onSelectAllVisible={() => visibleIds.forEach(id => selected.add(id))}
            onEditSelected={ids => bulkEditor.open(ids)}
          />
        {/if}
      </div>
    </ToolbarShell>
  {/if}

  {#if results?.continuation && !loading}
    <div class="flex flex-wrap items-center justify-between gap-3">
      <p class="text-sm text-muted-foreground" role="status">
        {results.partialFailure || moreFailed ? "Some matches couldn't load. Your results are still available." : "Showing loaded matches. More are available."}
      </p>
      <Button variant="outline" disabled={loadingMore} onclick={loadMore}>
        {#if loadingMore}<Loader2 data-icon="inline-start" class="animate-spin" />{/if}
        {loadingMore ? "Loading matches…" : results.partialFailure || moreFailed ? "Retry remaining matches" : "Load more matches"}
      </Button>
    </div>
  {/if}

  {#if !ready}
    {#if query.trim()}
      <StatePlaceholder icon={Search} title="Keep typing" description="Enter at least two characters to search by name." />
    {:else if !filtersOpen}
      <SearchDiscovery />
    {/if}
  {:else if loading}
    <StatePlaceholder icon={Search} title="Searching your library" busy />
  {:else if failed}
    <StatePlaceholder icon={AlertTriangle} title="Search couldn't load" description="Check your connection and try again.">
      <Button variant="outline" onclick={() => { retry += 1; }}>Try again</Button>
    </StatePlaceholder>
  {:else if !results?.groups.length}
    <StatePlaceholder icon={SearchX} title={results?.continuation ? "No matches in the loaded results" : hasQuery ? `No matches for “${query.trim()}”` : "No items match these filters"} description={results?.continuation ? "Load more matches or adjust your filters." : hasFilters ? "Try another title or clear your filters." : "Try another title, person, or tag."}>
      <div class="flex flex-wrap justify-center gap-2">
        {#if hasFilters}<Button variant="outline" onclick={clearFilters}>Clear filters</Button>{/if}
        {#if requestHref}<a class={buttonVariants({ variant: "secondary" })} href={requestHref}>Open in Request</a>{/if}
      </div>
    </StatePlaceholder>
  {:else}
    <div class="grid gap-x-9 gap-y-7 grid-cols-[repeat(auto-fit,minmax(min(100%,28rem),1fr))]">
      {#each displayedGroups as { group, remaining, count, media } (group.kind)}
        <SearchResultGroup {group} {incomplete} {currentPath} topResultId={topResult?.id}
          {remaining} onExpand={() => { expanded[group.kind] = count + GROUP_PAGE_SIZE; }}
          {selected} onSelectedChange={selecting && media ? setSelected : undefined} />
      {/each}
    </div>
  {/if}
</div>
