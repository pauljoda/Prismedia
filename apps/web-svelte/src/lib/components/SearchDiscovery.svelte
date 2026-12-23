<script lang="ts">
  import { ChevronRight } from "@lucide/svelte";
  import { Button, Skeleton } from "@prismedia/ui-svelte";
  import { ENTITY_LIST_SORT, ENTITY_SORT_DIRECTION } from "$lib/api/generated/codes";
  import { fetchEntityShelf } from "$lib/api/entities";
  import { buildHrefWithFrom } from "$lib/back-navigation";
  import { isMediaEntityKind } from "$lib/entities/entity-codes";
  import { entityCardToThumbnailCard } from "$lib/entities/entity-grid";
  import type { EntityThumbnailCard } from "$lib/entities/entity-thumbnail";
  import { resolveShelfHrefs } from "$lib/entities/entity-route-resolver";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import { searchHref } from "$lib/search/search-url";
  import { suggestions } from "$lib/search/discovery";
  import { ALL_SEARCH_KINDS } from "$lib/search/models";
  import EntityShelf from "./entities/EntityShelf.svelte";
  import SearchLibrary from "./SearchLibrary.svelte";

  const nsfw = useNsfw();
  let artwork = $state.raw<Map<string, string[]>>(new Map());
  let recent = $state.raw<EntityThumbnailCard[]>();
  let failed = $state(false);
  let retry = $state(0);

  async function loadCovers({ label, criteria }: typeof suggestions[number], hideNsfw: boolean, signal: AbortSignal) {
    const { items } = await fetchEntityShelf({
      ...criteria.filters, hideNsfw, kind: criteria.kinds.join(","),
      sort: ENTITY_LIST_SORT.relevance, limit: 6,
    }, { signal });
    if (signal.aborted) return;
    const covers = items
      .map(item => item.coverThumbUrl || item.coverUrl)
      .filter((src): src is string => !!src)
      .slice(0, 3);
    artwork = new Map(artwork).set(label, covers);
  }

  async function loadRecent(hideNsfw: boolean, signal: AbortSignal) {
    const { items } = await fetchEntityShelf({
      hideNsfw, kind: ALL_SEARCH_KINDS.filter(isMediaEntityKind).join(","),
      sort: ENTITY_LIST_SORT.dateAdded, sortDirection: ENTITY_SORT_DIRECTION.descending, limit: 20,
    }, { signal });
    if (signal.aborted) return;
    const hrefs = await resolveShelfHrefs(items, hideNsfw);
    if (signal.aborted) return;
    recent = items.flatMap(item => {
      const href = hrefs.get(item.id);
      return href ? [entityCardToThumbnailCard(item, buildHrefWithFrom(href, "/search"))] : [];
    });
  }

  $effect(() => {
    const hideNsfw = nsfw.mode === "off";
    const controller = new AbortController();
    const { signal } = controller;
    void retry;
    artwork = new Map();
    recent = undefined;
    failed = false;
    for (const suggestion of suggestions) {
      void loadCovers(suggestion, hideNsfw, signal).catch(() => {
        if (!signal.aborted) failed = true;
      });
    }
    void loadRecent(hideNsfw, signal).catch(() => {
      if (signal.aborted) return;
      failed = true;
      recent = [];
    });
    return () => controller.abort();
  });
</script>

<div class="discovery">
  <h1 class="sr-only">Search your library</h1>
  <section>
    <h2>Discover</h2>
    <div class="presets">
      {#each suggestions as suggestion (suggestion.label)}
        {@const covers = artwork.get(suggestion.label) ?? []}
        <a class="preset" href={searchHref(suggestion.criteria)} aria-label={suggestion.label}>
          <span class="stack" aria-hidden="true">
            {#each covers as src, i (src + i)}
              <img {src} alt="" referrerpolicy="no-referrer"
                onerror={() => {
                  const current = artwork.get(suggestion.label) ?? [];
                  artwork = new Map(artwork).set(suggestion.label, current.filter(url => url !== src));
                }}
                style:--offset={i - (covers.length - 1) / 2} />
            {:else}
              <suggestion.icon class="size-8 text-text-secondary" />
            {/each}
          </span>
          <span class="min-w-0">
            <strong>{suggestion.label}</strong>
            <span class="description">{suggestion.description}</span>
          </span>
          <ChevronRight class="ml-auto size-4 shrink-0 text-text-muted" aria-hidden="true" />
        </a>
      {/each}
    </div>
  </section>
  <SearchLibrary />
  {#if recent?.length}
    <div class="-mx-3"><EntityShelf home label="Recently added" cards={recent} sizing="height" /></div>
  {:else if !recent}
    <Skeleton class="h-44 w-full" />
  {/if}
  {#if failed}
    <div class="flex items-center gap-2 text-sm text-muted-foreground" role="status">
      Some previews couldn’t load. <Button variant="ghost" size="sm" onclick={() => { retry += 1; }}>Retry</Button>
    </div>
  {/if}
</div>

<style>
  .discovery { container-type: inline-size; display:flex; flex-direction:column; gap:clamp(1.6rem,3vw,2.25rem); }
  h2 { font:600 clamp(1.4rem,2.3cqi,2rem)/1.2 var(--font-heading); letter-spacing:-.025em; margin-bottom:1.1rem; }
  .presets { display:grid; grid-template-columns:repeat(3,minmax(0,1fr)); gap:1rem; }
  .preset { display:flex; align-items:center; gap:clamp(.8rem,1.5cqi,1.6rem); padding:.65rem .7rem .65rem .25rem; border-radius:var(--radius-md); }
  .preset:is(:hover,:focus-visible) { background:var(--color-surface-1); }
  .stack { display:grid; place-items:center; width:clamp(6rem,10cqi,9rem); flex:none; height:clamp(5.8rem,9cqi,8rem); }
  .stack img {
    grid-area:1/1; height:clamp(5rem,8cqi,7.2rem); aspect-ratio:2/3; object-fit:cover;
    transform:translateX(calc(var(--offset) * 36%)) rotate(calc(var(--offset) * 8deg));
    border-radius:var(--radius-xs); box-shadow:0 2px 10px #0009; border:1px solid #ffffff21;
  }
  .stack img:nth-child(2):not(:last-child) { z-index:1; }
  strong { font:600 clamp(1.1rem,1.65cqi,1.5rem)/1.2 var(--font-heading); letter-spacing:-.015em; }
  .description { display:block; font-size:0.875rem; color:var(--color-text-secondary); margin-top:.32rem; text-wrap:pretty; }
  @container (max-width: 56rem) {
    .stack { width:5.5rem; height:5rem; }
    .stack img { height:4.5rem; }
    .preset { flex-direction:column; align-items:flex-start; gap:.6rem; }
    .preset > :global(svg) { display:none; }
  }
  @container (max-width: 44rem) {
    .presets { grid-template-columns:1fr; gap:.55rem; }
    .preset { flex-direction:row; align-items:center; gap:1rem; padding:.2rem 0; }
    .preset > :global(svg) { display:block; }
    .description { font-size:0.875rem; }
  }
</style>
