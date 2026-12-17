<script lang="ts">
  import { onMount, untrack } from "svelte";
  import { Library } from "@lucide/svelte";
  import { Alert, Button } from "@prismedia/ui-svelte";
  import { aspectRatioForKind } from "$lib/entities/entity-thumbnail";
  import { ENTITY_KIND, ENTITY_KIND_DEFINITIONS } from "$lib/entities/entity-codes";
  import { resolveShelfHrefs } from "$lib/entities/entity-route-resolver";
  import { fetchEntityThumbnails } from "$lib/api/entities";
  import { buildEntityKindTabs, getEntityKindLabel, type EntityGridKindTab, type EntityGridRequest } from "$lib/entities/entity-grid";
  import { EntityIndexPageState } from "./entity-index-page.svelte";
  import EntityGridSection from "./EntityGridSection.svelte";
  import EntityGrid from "./EntityGrid.svelte";

  interface Props {
    id: string;
    title: string;
    prefsKey: string;
    hideNsfw: boolean;
  }

  const { id, title, prefsKey, hideNsfw }: Props = $props();
  // The host keys this grid by entity and visibility. Omitting relationshipCode
  // includes all credits, even when someone only worked behind the camera.
  let nestedLinks = $state.raw(new Map<string, string>());
  const library = new EntityIndexPageState({
    resolveHref: (item) => nestedLinks.get(item.id),
    getKind: () => undefined,
    getHideNsfw: () => hideNsfw,
    lockedServerQuery: { referencedBy: untrack(() => id) },
  });
  let kindTabs = $state.raw<EntityGridKindTab[]>();
  let filtered = $state(false);
  const poster = aspectRatioForKind(ENTITY_KIND.movie);
  const mixed = $derived(!library.serverQuery.kind && (kindTabs
    ? kindTabs.length > 1
    : library.items.some((item) => item.kind !== library.items[0]?.kind)));
  const cards = $derived(mixed
    ? library.cards.map(card => ({ ...card, aspectRatio: poster, fit: "cover" as const }))
    : library.cards);

  function update(request: EntityGridRequest) {
    filtered = Boolean(request.query || request.kind || request.filters.length);
    library.setQuery(request.query ?? "");
    library.setServerQuery({ ...request.server, kind: request.kind });
  }

  // Resolve the required ancestor for chapters, installments and seasons.
  // Keep the ordinary index links (including movie redirects) for direct hits.
  $effect(() => {
    const pending = library.items.filter((item) =>
      ENTITY_KIND_DEFINITIONS[item.kind]?.navigation?.requiredAncestorKind && !nestedLinks.has(item.id));
    if (!pending.length) return;
    let stale = false;
    void resolveShelfHrefs(pending, hideNsfw).then((links) => {
      if (!stale && links.size) nestedLinks = new Map([...nestedLinks, ...links]);
    });
    return () => { stale = true; };
  });

  // Use the complete unfiltered list when available. Only request a summary
  // when paging or saved filters prevent us from seeing every kind at once.
  const controller = new AbortController();
  let requestedSummary = false;
  $effect(() => {
    if (library.loadState !== "ready") return;
    if (!filtered && !library.nextCursor) {
      kindTabs = buildEntityKindTabs(library.cards);
      return;
    }
    if (requestedSummary || kindTabs) return;
    requestedSummary = true;
    void fetchEntityThumbnails([id], { hideNsfw, signal: controller.signal })
      .then(([summary]) => {
        if (controller.signal.aborted || kindTabs || !summary?.referenceCounts?.length) return;
        kindTabs = summary.referenceCounts.map(({ kind, count }) => ({
          kind, count: Number(count), label: getEntityKindLabel(kind),
        })).sort((a, b) => a.label.localeCompare(b.label));
      })
      .catch(() => {
        // A missing summary leaves the grid's loaded-kind choices available.
      });
  });

  onMount(() => {
    void library.ensureLoaded();
    return () => controller.abort();
  });
</script>

<EntityGridSection {title} icon={Library} count={library.totalCount} prefsKey={`${prefsKey}-section`}>
  {#if library.loadState === "error"}
    <Alert.Root variant="destructive" class="flex flex-wrap items-center justify-between gap-4 p-4">
      <Alert.Description>{library.errorMessage ?? "Could not load related items."}</Alert.Description>
      <Button variant="outline" size="sm" onclick={() => void library.loadInitial()}>Retry</Button>
    </Alert.Root>
  {:else}
    <EntityGrid
      {prefsKey}
      {kindTabs}
      dockControls={false}
      {cards}
      loading={library.loadState === "loading"}
      initialPageSize={library.pageSize}
      remoteTotalCount={library.totalCount}
      hasMore={library.nextCursor !== null}
      loadingMore={library.loadingMore}
      loadMoreError={library.loadMoreError}
      onLoadMore={() => library.loadMore()}
      onPageSizeChange={(size) => library.setPageSize(size)}
      onRequestChange={update}
      emptyTitle={filtered ? "No matches" : "No linked items yet"}
      emptyMessage={filtered ? "Try adjusting your search or filters." : "Items linked to this entry will appear here."}
    />
  {/if}
</EntityGridSection>
