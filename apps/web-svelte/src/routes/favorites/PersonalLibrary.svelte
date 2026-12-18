<script lang="ts">
  import { onMount, untrack } from "svelte";
  import { Heart, Star, RotateCcw, SlidersHorizontal } from "@lucide/svelte";
  import { Button, SearchInput, Select, buttonVariants, cn } from "@prismedia/ui-svelte";
  import { fetchEntities, type EntityCard } from "$lib/api/entities";
  import { ENTITY_LIST_SORT, ENTITY_KIND_DEFINITIONS, type EntityListSortCode } from "$lib/api/generated/codes";
  import { labelForEntityKind } from "$lib/entities/entity-codes";
  import { ENTITY_GRID_VIEW_MODE } from "$lib/entities/entity-grid-display";
  import type { EntityThumbnailCard } from "$lib/entities/entity-thumbnail";
  import EntityGridContent from "$lib/components/entities/EntityGridContent.svelte";
  import StatePlaceholder from "$lib/components/StatePlaceholder.svelte";
  import PersonalCard from "$lib/favorites/PersonalCard.svelte";
  import { allKinds, anyRating, availability, defaultFilters, noRating, personalCards, personalQuery, type PersonalFilters } from "$lib/favorites/favorites";
  import { usePageSnapshots } from "$lib/stores/page-snapshots.svelte";

  let { rated, hideNsfw }: { rated: boolean; hideNsfw: boolean } = $props();
  const snapshots = usePageSnapshots();
  const labelOption = (value: string) => ({ value, label: value });
  const kinds = [
    labelOption(allKinds),
    ...Object.values(ENTITY_KIND_DEFINITIONS).filter(def => def.navigation)
      .map(({ kind }) => ({ value: kind, label: labelForEntityKind(kind) }))
      .sort((a, b) => a.label.localeCompare(b.label)),
  ];
  const ratings = $derived([
    labelOption(anyRating),
    ...[5, 4, 3, 2, 1].map(star => ({ value: String(star), label: star === 5 ? "5 stars" : `${star}+ stars` })),
    ...(rated ? [] : [labelOption(noRating)]),
  ]);
  const files = Object.values(availability).map(labelOption);
  const sorts = $derived([
    ...(rated ? [] : [{ label: "Recently favorited", value: ENTITY_LIST_SORT.favoritedAt }]),
    { label: "Highest rated", value: ENTITY_LIST_SORT.rating },
    { label: "Title A–Z", value: ENTITY_LIST_SORT.title },
    { label: "Recently added", value: ENTITY_LIST_SORT.dateAdded },
    { label: "Last active", value: ENTITY_LIST_SORT.lastActive },
  ]);

  // The route remounts on tab, session or visibility changes.
  let filters = $state<PersonalFilters>(untrack(() => defaultFilters(rated)));
  let expanded = $state(false);
  let items = $state.raw<EntityCard[]>([]);
  let cards = $state.raw<EntityThumbnailCard[]>([]);
  let total = $state(0);
  let more = $state<string | null>(null);
  let loading = $state(true);
  let error = $state("");
  let read: AbortController | undefined;
  let depth = 1;
  let restoredDepth: number | undefined;
  const byId = $derived(new Map(items.map(item => [item.id, item])));
  const searchLabel = $derived(rated ? "Search rated titles" : "Search favorites");
  const active = $derived([filters.kind !== allKinds, filters.stars !== anyRating, filters.files !== availability.all].filter(Boolean).length);
  const filtered = $derived(!!filters.term.trim() || active > 0);

  onMount(() => {
    const forget = snapshots.registerSurface<{ filters: PersonalFilters; depth: number }>(
      rated ? "personal-rated" : "personal-favorites", {
        capture: () => ({ filters: $state.snapshot(filters), depth }),
        restore: state => { restoredDepth = state.depth; filters = state.filters; },
      },
    );
    return () => { read?.abort(); forget(); };
  });

  $effect(() => {
    const query = personalQuery(filters, rated, hideNsfw);
    read?.abort();
    cards = [];
    items = [];
    more = null;
    loading = true;
    error = "";
    // Changing any filter starts at the first page, even after loading more.
    const target = restoredDepth ?? 1;
    restoredDepth = undefined;
    depth = 1;
    const timer = setTimeout(() => void load(query, target), query.query ? 200 : 0);
    return () => clearTimeout(timer);
  });

  // A restored grid or a change to the rating order may span more than one cursor page.
  async function load(query = personalQuery(filters, rated, hideNsfw), pages = 1, append = false) {
    read?.abort();
    const controller = new AbortController();
    read = controller;
    const { signal } = controller;
    loading = true;
    error = "";
    try {
      const next = new Map(append ? byId : []);
      let cursor = append ? more : null;
      let count = 0;
      let fetched = 0;
      do {
        const result = await fetchEntities({ ...query, cursor: cursor ?? undefined }, { signal });
        if (signal.aborted) return;
        for (const item of result.items) next.set(item.id, item);
        count = Number(result.totalCount);
        cursor = result.nextCursor;
        fetched++;
      } while (cursor && fetched < pages);
      const nextItems = [...next.values()];
      const nextCards = await personalCards(nextItems, hideNsfw, filters.kind === allKinds);
      if (signal.aborted) return;
      items = nextItems;
      cards = nextCards;
      total = count;
      more = cursor;
      depth = append ? depth + fetched : fetched;
    } catch (reason) {
      if (!signal.aborted) error = reason instanceof Error ? reason.message : "Could not load your library.";
    } finally {
      if (!signal.aborted) loading = false;
    }
  }

  function update(next: EntityCard) {
    if (!byId.has(next.id)) return;
    items = items.map(item => item.id === next.id ? next : item);
    // Refresh the slice when a rating changes sort order or membership. Paging stays server-owned.
    void load(undefined, depth);
  }

  function reset() {
    filters = defaultFilters(rated);
  }
</script>

<div class="grid grid-cols-[auto_minmax(0,1fr)] items-center gap-2 @[42rem]:grid-cols-[minmax(0,1fr)_minmax(0,1fr)] @[64rem]:grid-cols-[minmax(0,1.5fr)_repeat(4,minmax(0,1fr))]">
  <div class="col-span-2 min-w-0 @[42rem]:col-span-1">
    <SearchInput bind:value={filters.term} placeholder={searchLabel} ariaLabel={searchLabel} />
  </div>
  <Button variant={active ? "secondary" : "outline"} class="@[42rem]:hidden" aria-expanded={expanded}
    onclick={() => expanded = !expanded}><SlidersHorizontal />Filters{active ? ` (${active})` : ""}</Button>
  <div class="min-w-0 @[64rem]:order-last">
    <Select options={sorts} value={filters.sort} ariaLabel="Sort by" onchange={value => filters.sort = value as EntityListSortCode} />
  </div>
  <div class={cn("col-span-2 min-w-0 gap-2 @[23rem]:grid-cols-2 @[36rem]:grid-cols-3 @[42rem]:grid @[64rem]:contents", expanded ? "grid" : "hidden")}>
    <Select options={kinds} value={filters.kind} ariaLabel="Media type" onchange={value => filters.kind = value} />
    <Select options={ratings} value={filters.stars} ariaLabel="Rating" onchange={value => filters.stars = value} />
    <Select options={files} value={filters.files} ariaLabel="Availability" onchange={value => filters.files = value} />
  </div>
</div>

{#if error}
  <div role="alert" class="surface-panel flex items-center justify-between gap-3 p-3 text-sm text-error-text">
    {error}
    <Button size="sm" variant="secondary" onclick={() => load(undefined, depth)}>Retry</Button>
  </div>
{/if}

{#if cards.length}
  <div class="flex flex-wrap items-center justify-between gap-2">
    <p class="text-sm text-text-secondary" role="status">{total.toLocaleString()} {rated ? "rated" : "favorite"} {total === 1 ? "item" : "items"}</p>
    {#if filtered}
      <Button size="sm" variant="ghost" onclick={reset}><RotateCcw />Clear filters</Button>
    {/if}
  </div>
{/if}
{#if !loading && !error && !cards.length && !filtered}
  <StatePlaceholder icon={rated ? Star : Heart} title={rated ? "No ratings yet" : "No favorites yet"}
    description={rated ? "Rate a title to see it here." : "Choose the heart on a title to save it here."}>
    <a href="/search" class={buttonVariants({ size: "sm", variant: "secondary" })}>Explore library</a>
  </StatePlaceholder>
{:else if cards.length || !error}
  <div class="library-index">
    <EntityGridContent {cards} {loading} hasVisibleCards={cards.length > 0}
      viewMode={ENTITY_GRID_VIEW_MODE.grid} cardLinks mediaWall={false} selectable={false}
      selectedIds={[]} selectionActive={false} onCardSelectedChange={() => {}} hoverPreviewSuppressed={() => false}
      emptyTitle="No matching items" emptyMessage="Try another search or clear your filters." onResetFilters={reset}>
      {#snippet item(card)}
        {@const source = byId.get(card.entity.id)}
        {#if source}<PersonalCard {source} {card} onUpdate={update} />{/if}
      {/snippet}
    </EntityGridContent>
  </div>
  {#if more}
    <div class="flex justify-center">
      <Button variant="secondary" disabled={loading} onclick={() => load(undefined, 1, true)}>
        {loading ? "Loading…" : `Show more · ${cards.length.toLocaleString()} of ${total.toLocaleString()}`}
      </Button>
    </div>
  {/if}
{/if}
