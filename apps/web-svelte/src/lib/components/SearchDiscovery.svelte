<script lang="ts">
  import { BookOpen, Clapperboard, Heart, ListFilter } from "@lucide/svelte";
  import { Button, buttonVariants, Skeleton } from "@prismedia/ui-svelte";
  import { ENTITY_KIND, ENTITY_LIST_SORT, ENTITY_LIST_STATUS } from "$lib/api/generated/codes";
  import { fetchEntityShelf } from "$lib/api/entities";
  import { buildHrefWithFrom } from "$lib/back-navigation";
  import { entityCardToThumbnailCard } from "$lib/entities/entity-grid";
  import type { EntityThumbnailCard } from "$lib/entities/entity-thumbnail";
  import { resolveEntityHref } from "$lib/entities/entity-routes";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import { searchHref, type SearchCriteria } from "$lib/search/search-url";
  import { ALL_SEARCH_KINDS } from "$lib/search/models";
  import EntityShelf from "./entities/EntityShelf.svelte";

  const nsfw = useNsfw();
  const suggestions = [
    { label: "Movie night", icon: Clapperboard, description: "Unwatched · On disk · Up to 2 hr", criteria: { query: "", kinds: [ENTITY_KIND.movie],
      filters: { status: ENTITY_LIST_STATUS.unwatched, hasFile: true, durationMaxSeconds: 7200 } } },
    { label: "Unread books", icon: BookOpen, criteria: { query: "", kinds: [ENTITY_KIND.book],
      filters: { status: ENTITY_LIST_STATUS.unwatched, hasFile: true } } },
    { label: "Favorites", icon: Heart, criteria: { query: "", kinds: ALL_SEARCH_KINDS, filters: { favorite: true } } },
  ] as const;
  let rows = $state.raw<Map<string, EntityThumbnailCard[] | null>>(new Map());
  let retry = $state(0);

  async function preview(criteria: SearchCriteria, hideNsfw: boolean, signal: AbortSignal) {
    const shelf = await fetchEntityShelf({
      ...criteria.filters, hideNsfw, kind: [...(criteria.kinds ?? ALL_SEARCH_KINDS)].join(","),
      sort: ENTITY_LIST_SORT.relevance, limit: 12,
    }, { signal });
    return shelf.items.flatMap(item => {
      const href = resolveEntityHref(item.kind, item.id);
      return href ? [entityCardToThumbnailCard(item, buildHrefWithFrom(href, "/search"))] : [];
    });
  }

  $effect(() => {
    const hideNsfw = nsfw.mode === "off";
    const controller = new AbortController();
    void retry;
    rows = new Map();
    for (const { label, criteria } of suggestions) {
      void preview(criteria, hideNsfw, controller.signal).catch(() => null).then(cards => {
        if (!controller.signal.aborted) rows = new Map(rows).set(label, cards);
      });
    }
    return () => controller.abort();
  });
</script>

<div class="flex min-w-0 flex-col gap-5">
  <div class="flex flex-wrap items-center gap-2">
    <h1 class="mr-2 w-full font-heading text-lg font-semibold sm:w-auto">Search your library</h1>
    {#each suggestions as suggestion (suggestion.label)}
      <a class={buttonVariants({ variant: "outline", size: "sm" })} href={searchHref(suggestion.criteria)}>
        <suggestion.icon aria-hidden="true" />{suggestion.label}
      </a>
    {/each}
  </div>
  {#each suggestions as suggestion (suggestion.label)}
    {@const cards = rows.get(suggestion.label)}
    {#if cards?.length}
      <EntityShelf label={suggestion.label} {cards} sizing="height" itemHeight="clamp(216px, 16vw, 228px)" href={searchHref(suggestion.criteria)}>
        {#snippet headerAccessory()}
          {#if "description" in suggestion}
            <span class="hidden text-sm text-muted-foreground md:inline">{suggestion.description}</span>
          {/if}
        {/snippet}
      </EntityShelf>
    {/if}
  {/each}
  {#if !rows.size}
    <Skeleton class="h-44 w-full" />
  {:else if [...rows.values()].some(cards => cards === null)}
    <div class="flex items-center gap-2 text-sm text-muted-foreground" role="status">
      Some previews couldn’t load. <Button variant="ghost" size="sm" onclick={() => { retry += 1; }}>Retry</Button>
    </div>
  {:else if rows.size === suggestions.length && ![...rows.values()].some(cards => cards?.length)}
    <p class="flex items-center gap-2 text-sm text-muted-foreground">
      <ListFilter class="size-4" aria-hidden="true" /> Type a title, or choose filters to explore without typing.
    </p>
  {/if}
</div>
