<script lang="ts">
  import { afterNavigate, goto } from "$app/navigation";
  import { page } from "$app/state";
  import { Search, SearchX, AlertTriangle, SlidersHorizontal, Loader2, CornerDownLeft, X } from "@lucide/svelte";
  import { Badge, Button, buttonVariants, SearchInput, ToggleGroup } from "@prismedia/ui-svelte";
  import SearchResultGroup from "$lib/components/SearchResultGroup.svelte";
  import StatePlaceholder from "$lib/components/StatePlaceholder.svelte";
  import StarRatingPicker from "$lib/components/StarRatingPicker.svelte";
  import { buildHrefWithFrom } from "$lib/back-navigation";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import { ALL_SEARCH_KINDS, type SearchEntityKind, type SearchResponse } from "$lib/search/models";
  import { firstSearchResult, loadMoreSearchResults, searchEntities } from "$lib/search/entity-search";
  import { SEARCH_KIND_CONFIG } from "$lib/components/search-kind-config";

  import { DISCOVERABLE_REQUEST_KINDS } from "$lib/requests/request-helpers";
  import { useSession } from "$lib/stores/session.svelte";

  const nsfw = useNsfw();
  const session = useSession();

  const filterId = $props.id();
  let query = $state(page.url.searchParams.get("q") ?? "");
  let activeKinds = $state<SearchEntityKind[]>(initialKinds(page.url));
  let filtersOpen = $state(false);
  let minRating = $state<number | null>(initialRating(page.url));
  let findingRelated = $state(false);
  let results = $state<SearchResponse | null>(null);
  let loading = $state(false);
  let failed = $state(false);
  let loadingMore = $state(false);
  let moreFailed = $state(false);
  let retry = $state(0);
  let inputRef = $state<HTMLInputElement | null>(null);
  let searchGeneration = 0;

  function initialRating(url: URL): number | null {
    const rating = Number(url.searchParams.get("ratingMin"));
    return Number.isInteger(rating) && rating >= 1 && rating <= 5 ? rating : null;
  }

  function initialKinds(url: URL): SearchEntityKind[] {
    const raw = url.searchParams.get("kinds")?.split(",") ?? [];
    const parsed = ALL_SEARCH_KINDS.filter(kind => raw.includes(kind));
    return parsed.length ? parsed : [...ALL_SEARCH_KINDS];
  }

  const hasQuery = $derived(query.trim().length >= 2);
  const topResult = $derived(firstSearchResult(results));
  const allKinds = $derived(activeKinds.length === ALL_SEARCH_KINDS.length);
  const hasFilters = $derived(minRating != null || !allKinds);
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
  const currentPath = $derived.by(() => {
    const params = new URLSearchParams();
    if (query.trim()) params.set("q", query.trim());
    if (!allKinds) params.set("kinds", activeKinds.join(","));
    if (minRating != null) params.set("ratingMin", String(minRating));
    return params.size ? `/search?${params}` : "/search";
  });

  // The command palette can navigate to another search while this page stays mounted.
  afterNavigate(({ to }) => {
    if (!to?.url || to.url.pathname !== "/search" || to.url.pathname + to.url.search === currentPath) return;
    query = to.url.searchParams.get("q") ?? "";
    activeKinds = initialKinds(to.url);
    minRating = initialRating(to.url);
    filtersOpen = false;
  });

  // Keep typing local. Only explicit navigation should restart the page or change focus.
  $effect(() => { inputRef?.focus({ preventScroll: true }); });
  $effect(() => {
    const href = currentPath;
    const timer = window.setTimeout(() => {
      if (href !== page.url.pathname + page.url.search) {
        void goto(href, { replaceState: true, keepFocus: true, noScroll: true });
      }
    }, 200);
    return () => window.clearTimeout(timer);
  });

  function chooseKinds(selected: string[]) {
    const kinds = ALL_SEARCH_KINDS.filter(kind => selected.includes(kind));
    activeKinds = kinds.length ? kinds : [...ALL_SEARCH_KINDS];
  }

  $effect(() => {
    const q = query.trim();
    const hideNsfw = nsfw.mode === "off";
    const kinds = [...activeKinds];
    const minimum = minRating;
    void retry;
    searchGeneration += 1;
    const controller = new AbortController();
    results = null;
    findingRelated = false;
    failed = false;
    loadingMore = false;
    moreFailed = false;
    loading = q.length >= 2;
    if (q.length < 2) return;
    const timer = window.setTimeout(async () => {
      try {
        const data = await searchEntities({
          query: q, hideNsfw, kinds, minRating: minimum, signal: controller.signal,
          directLimit: 160, relatedSourceLimit: 6, relatedLimitPerSource: 60,
          onDirectResults: (direct) => {
            if (controller.signal.aborted) return;
            results = direct;
            loading = false;
            findingRelated = true;
          },
        });
        if (!controller.signal.aborted) results = data;
      } catch {
        if (!controller.signal.aborted) failed = true;
      } finally {
        if (!controller.signal.aborted) {
          loading = false;
          findingRelated = false;
        }
      }
    }, 300);
    return () => { controller.abort(); window.clearTimeout(timer); };
  });

  function clearFilters() {
    minRating = null;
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
      if (results === current) results = next;
    } catch {
      if (results === current) moreFailed = true;
    } finally {
      // A new search resets the loading state and owns its own continuation.
      if (searchGeneration === generation) loadingMore = false;
    }
  }
</script>

<svelte:head><title>Search · Prismedia</title></svelte:head>

<div class="flex min-w-0 flex-col gap-6">
  <div class="flex min-w-0 flex-col gap-3">
    <div class="flex items-start gap-2">
      <SearchInput bind:element={inputRef} bind:value={query} ariaLabel="Search everything" class="min-w-0 flex-1" placeholder="Search your library…" {loading}
        onkeydown={event => {
          if (event.key === "Enter" && !event.isComposing && topResult && !loading) {
            event.preventDefault();
            void goto(buildHrefWithFrom(topResult.href, currentPath));
          }
        }} />
      <Button variant={filtersOpen ? "secondary" : "outline"} class="shrink-0" aria-expanded={filtersOpen} aria-controls={filterId} onclick={() => { filtersOpen = !filtersOpen; }}>
        <SlidersHorizontal data-icon="inline-start" /> Filters
        {#if hasFilters}<Badge variant="secondary">{Number(!allKinds) + Number(minRating != null)}</Badge>{/if}
      </Button>
    </div>
    {#if filtersOpen}
      <section id={filterId} aria-label="Search filters" class="flex flex-col gap-3 rounded-md border border-border bg-card p-4">
        <div class="flex items-center justify-between gap-3">
          <h2 class="font-heading text-sm font-medium">Media types</h2>
          <Button size="sm" variant="ghost" disabled={!hasFilters} onclick={clearFilters}>Reset filters</Button>
        </div>
        <ToggleGroup.Root type="multiple" variant="outline" spacing={2} class="flex-wrap justify-start"
          aria-label="Search entity kinds" bind:value={() => allKinds ? [] : activeKinds, chooseKinds}>
          {#each ALL_SEARCH_KINDS as kind (kind)}
            {@const config = SEARCH_KIND_CONFIG[kind]}
            <ToggleGroup.Item value={kind}><config.icon aria-hidden="true" />{config.label}</ToggleGroup.Item>
          {/each}
        </ToggleGroup.Root>
        <div class="flex flex-wrap items-center gap-x-4 gap-y-1 border-t border-border pt-3">
          <h2 class="font-heading text-sm font-medium">Minimum rating</h2>
          <StarRatingPicker value={minRating} onChange={value => { minRating = value; }} ariaLabelPrefix="Minimum" />
          {#if minRating != null}<Button variant="ghost" size="sm" onclick={() => { minRating = null; }}>Clear rating</Button>{/if}
        </div>
      </section>
    {/if}
    {#if !filtersOpen && hasFilters}
      <div class="flex flex-wrap gap-2">
        {#if !allKinds}
          {#each activeKinds as kind (kind)}
            <Button variant="outline" size="sm" onclick={() => chooseKinds(activeKinds.filter(value => value !== kind))}>
              {SEARCH_KIND_CONFIG[kind].label} <X aria-hidden="true" />
            </Button>
          {/each}
        {/if}
        {#if minRating != null}
          <Button variant="outline" size="sm" onclick={() => { minRating = null; }}>
            {minRating}+ stars <X aria-hidden="true" />
          </Button>
        {/if}
      </div>
    {/if}
    {#if topResult && results}
      <div class="flex min-w-0 items-center gap-3">
        <div class="flex min-w-0 flex-wrap items-center gap-2">
          <span class="shrink-0 text-sm text-muted-foreground" role="status">
            {loadedCount} {loadedCount === 1 ? "match" : "matches"}{incomplete ? " so far" : ""}
          </span>
          {#if allKinds && results.groups.length > 1 && !filtersOpen}
            <span class="mx-1 hidden h-4 border-l border-border sm:block" aria-hidden="true"></span>
            {#each results.groups as group (group.kind)}
              <Button variant="outline" size="sm" onclick={() => chooseKinds([group.kind])}>
                {group.label} <span class="font-mono text-xs text-muted-foreground">{group.total}{incomplete ? "+" : ""}</span>
              </Button>
            {/each}
          {/if}
        </div>
        <a href={buildHrefWithFrom(topResult.href, currentPath)}
          class="ml-auto hidden min-w-0 max-w-[40%] items-center gap-1.5 text-sm text-muted-foreground hover:text-foreground md:flex">
          <CornerDownLeft class="size-3.5 shrink-0" aria-hidden="true" />
          <span class="truncate">Open {topResult.title}{topResult.thumbnail?.subtitle ? ` · ${topResult.thumbnail.subtitle}` : ""}</span>
        </a>
      </div>
    {/if}
  </div>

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

  {#if !hasQuery}
    <StatePlaceholder icon={Search} title="Search your library" description="Find titles, people, and their related media. Enter at least two characters." />
  {:else if loading}
    <StatePlaceholder icon={Search} title="Searching your library" busy />
  {:else if failed}
    <StatePlaceholder icon={AlertTriangle} title="Search couldn't load" description="Check your connection and try again.">
      <Button variant="outline" onclick={() => { retry += 1; }}>Try again</Button>
    </StatePlaceholder>
  {:else if !results?.groups.length}
    <StatePlaceholder icon={SearchX} title={results?.continuation ? "No matches in the loaded results" : `No matches for “${query.trim()}”`} description={results?.continuation ? "Load more matches or adjust your filters." : hasFilters ? "Try another title or clear your filters." : "Try another title, person, or tag."}>
      <div class="flex flex-wrap justify-center gap-2">
        {#if hasFilters}<Button variant="outline" onclick={clearFilters}>Clear filters</Button>{/if}
        {#if requestHref}<a class={buttonVariants({ variant: "secondary" })} href={requestHref}>Open in Request</a>{/if}
      </div>
    </StatePlaceholder>
  {:else}
    {#each results.groups as group (group.kind)}
      <SearchResultGroup {group} {incomplete} {currentPath} topResultId={topResult?.id} />
    {/each}
  {/if}
</div>
