<script lang="ts">
  import { Alert, Button, buttonVariants } from "@prismedia/ui-svelte";
  import type { Component, Snippet } from "svelte";
  import { onMount, untrack } from "svelte";
  import { Plus } from "@lucide/svelte";
  import { goto } from "$app/navigation";
  import { ImageLibraries } from "$lib/hooks/image-libraries.svelte";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import { useSession } from "$lib/stores/session.svelte";
  import { isMediaEntityKind } from "$lib/entities/entity-codes";
  import { useBulkEditor } from "$lib/entities/bulk-edit.svelte";
  import EntityLightbox from "$lib/components/EntityLightbox.svelte";
  import PageHeader from "$lib/components/PageHeader.svelte";
  import EntityGrid from "./EntityGrid.svelte";
  import NameInputDialog from "./NameInputDialog.svelte";
  import ConfirmDialog from "./ConfirmDialog.svelte";
  import DeleteMediaDialog from "./DeleteMediaDialog.svelte";
  import {
    clearEntityIndexPageCache,
    EntityIndexPageState,
  } from "./entity-index-page.svelte.ts";
  import type {
    EntityGridBulkAction,
    EntityGridRequest,
    EntityGridServerQuery,
  } from "$lib/entities/entity-grid";
  import type { EntityThumbnailCard } from "$lib/entities/entity-thumbnail";
  import { resolveEntityHref } from "$lib/entities/entity-routes";
  import {
    createTaxonomyEntity,
    deleteTaxonomyEntity,
    isManageableTaxonomyKind,
  } from "$lib/api/taxonomy";
  import { isDeletableMediaKind } from "$lib/api/entity-deletion";
  import type { EntityCard } from "$lib/api/entities";
  import { entityPaper } from "$lib/entities/entity-paper";

  interface Props {
    /** Header actions for the visible cards; `loading` is true until the first page of them arrives. */
    pageActions?: Snippet<[cards: EntityThumbnailCard[], loading: boolean]>;
    actionHref?: string;
    actionIcon?: Component;
    actionLabel?: string;
    emptyMessage: string;
    emptyTitle: string;
    enableFeedView?: boolean;
    /** Offers the libraries with images as a filter. */
    enableLibraryFilter?: boolean;
    enableLightbox?: boolean;
    errorMessage?: string;
    icon: Component;
    initialMediaWall?: boolean;
    kind: string;
    lightboxTitle?: string;
    /**
     * Server filter parameters that always apply, regardless of the grid's filter
     * controls. Used by constrained sub-views such as Comics/eBooks to lock the
     * book type/format. Spread after the user's filters so the lock always wins.
     */
    lockedServerQuery?: Partial<EntityGridServerQuery>;
    /** Hide the book type/format filter chips (for routes that already lock those filters). */
    lockBookFilters?: boolean;
    prefsKey: string;
    /** Refresh the visible library when a persistent player changes its contents. */
    refreshEvent?: string;
    resolveHref?: (item: EntityCard) => string | undefined;
    title: string;
    /**
     * Singular noun for the entity, used in the add button and delete confirmation (e.g. "tag").
     * Required to expose create/delete management for the user-managed taxonomy kinds.
     */
    itemNoun?: string;
  }

  let {
    pageActions,
    actionHref,
    actionIcon: ActionIcon,
    actionLabel,
    emptyMessage,
    emptyTitle,
    enableFeedView = false,
    enableLibraryFilter = false,
    enableLightbox = false,
    errorMessage,
    icon: Icon,
    initialMediaWall = false,
    kind,
    lockedServerQuery,
    lockBookFilters = false,
    prefsKey,
    refreshEvent,
    resolveHref,
    title,
    lightboxTitle = title,
    itemNoun,
  }: Props = $props();

  const nsfw = useNsfw();
  const session = useSession();
  const bulkEditor = useBulkEditor();
  let lastEditVersion = bulkEditor.version;
  let grid = $state<ReturnType<typeof EntityGrid>>();
  const libraries = new ImageLibraries(untrack(() => enableLibraryFilter));
  // Create/delete management is offered only for the user-managed taxonomy kinds and when the
  // page provides a singular noun for the labels.
  const canManage = $derived(isManageableTaxonomyKind(kind) && Boolean(itemNoun));
  // File-backed media kinds get a permanent delete-with-files bulk action instead.
  const canDeleteMedia = $derived(!canManage && isDeletableMediaKind(kind));
  const noun = $derived(itemNoun ?? "item");
  const pageAccent = $derived(entityPaper(kind));

  let createOpen = $state(false);
  let confirmDeleteOpen = $state(false);
  let pendingDeleteIds = $state<string[]>([]);

  const bulkActions = $derived<EntityGridBulkAction[]>(
    canManage || canDeleteMedia
      ? [
          {
            id: "delete",
            label: canManage ? `Delete ${noun}` : "Delete files",
            tone: "danger",
            isAvailable: canDeleteMedia
              ? (selectedIds) => selectedIds.length > 0 && selectedIds.every((id) =>
                  page.cards.some((card) => card.entity.id === id && card.hasSourceMedia))
              : undefined,
            onRun: (selectedIds) => {
              pendingDeleteIds = selectedIds;
              confirmDeleteOpen = true;
            },
          },
        ]
      : [],
  );

  async function handleCreate(name: string) {
    if (!isManageableTaxonomyKind(kind)) return;
    const { id } = await createTaxonomyEntity(kind, { title: name, isNsfw: false });
    clearEntityIndexPageCache();
    const href = resolveEntityHref(kind, id);
    if (href) {
      await goto(href);
    } else {
      await page.loadInitial();
    }
  }

  async function handleConfirmDelete() {
    if (!isManageableTaxonomyKind(kind)) return;
    await Promise.all(pendingDeleteIds.map((id) => deleteTaxonomyEntity(kind, id)));
    await reloadAfterDelete();
  }

  async function reloadAfterDelete() {
    pendingDeleteIds = [];
    clearEntityIndexPageCache();
    await page.loadInitial();
  }

  const page = new EntityIndexPageState({
    getKind: () => kind,
    getHideNsfw: () => nsfw.mode === "off",
    resolveHref: (item) => resolveHref?.(item),
    // Static per-route literal; capture once at construction.
    lockedServerQuery: untrack(() => lockedServerQuery),
  });

  let lastNsfwMode = $state(nsfw.mode);
  let lightboxCards = $state.raw<EntityThumbnailCard[]>([]);
  let lightboxIndex = $state(0);
  let remoteTotalCount = $derived(page.totalCount);

  onMount(() => {
    void page.ensureLoaded();
    const event = refreshEvent;
    if (!event) return;
    const reload = () => void page.loadInitial();
    window.addEventListener(event, reload);
    return () => window.removeEventListener(event, reload);
  });

  $effect(() => {
    if (lastEditVersion === bulkEditor.version) return;
    lastEditVersion = bulkEditor.version;
    untrack(() => {
      grid?.resetAfterBulkEdit();
      void page.loadInitial();
    });
  });

  $effect(() => {
    if (nsfw.mode !== lastNsfwMode) {
      lastNsfwMode = nsfw.mode;
      void page.loadInitial();
    }
  });

  function handleRequestChange(request: EntityGridRequest) {
    page.setQuery(request.query ?? "");
    page.setServerQuery(request.server);
  }

  function handleCardActivate(card: EntityThumbnailCard, visibleCards: EntityThumbnailCard[]) {
    if (!enableLightbox) return;

    const nextCards = visibleCards.length > 0 ? visibleCards : [card];
    const nextIndex = nextCards.findIndex((candidate) => candidate.entity.id === card.entity.id);

    lightboxCards = nextCards;
    lightboxIndex = Math.max(0, nextIndex);
  }

  function closeLightbox() {
    lightboxCards = [];
    lightboxIndex = 0;
  }
</script>

<svelte:head>
  <title>{title} · Prismedia</title>
</svelte:head>

<section
  class="library-index space-y-3"
  style={pageAccent.style}
>
  <PageHeader icon={Icon} {title} count={page.loadState === "ready" ? remoteTotalCount : undefined}>
    {#if pageActions}
      {@render pageActions(grid?.getPageCards() ?? [], page.loadState === "loading")}
    {:else if actionHref && actionLabel}
      <a
        href={actionHref}
        class={buttonVariants({ variant: "outline", size: "sm" })}
      >
        {#if ActionIcon}
          <ActionIcon class="h-4 w-4" />
        {/if}
        <span>{actionLabel}</span>
      </a>
    {:else if canManage}
      <Button variant="outline" size="sm" type="button" onclick={() => (createOpen = true)}>
        <Plus class="h-4 w-4" />
        <span>Add {noun}</span>
      </Button>
    {/if}
  </PageHeader>

  {#if page.loadState === "error"}
    <Alert.Root variant="destructive" class="flex flex-wrap items-center justify-between gap-4 p-4">
      <Alert.Description>{page.errorMessage ?? errorMessage ?? `Failed to load ${title.toLowerCase()}.`}</Alert.Description>
      <Button variant="outline" size="sm"
        type="button"
        onclick={() => void page.loadInitial()}
      >
        Retry
      </Button>
    </Alert.Root>
  {:else}
    <EntityGrid
      bind:this={grid}
      cards={page.cards}
      loading={page.loadState === "loading"}
      entityKind={kind}
      {prefsKey}
      libraries={libraries.visible}
      {lockBookFilters}
      {enableFeedView}
      {emptyTitle}
      {emptyMessage}
      {initialMediaWall}
      initialSortBy={isManageableTaxonomyKind(kind) ? "references" : "added"}
      initialSortDir="desc"
      initialPageSize={page.pageSize}
      hasMore={page.nextCursor !== null}
      loadingMore={page.loadingMore}
      loadMoreError={page.loadMoreError}
      {remoteTotalCount}
      bulkActions={canManage || canDeleteMedia ? bulkActions : undefined}
      onCardActivate={enableLightbox ? handleCardActivate : undefined}
      onEditSelected={session.isAdmin && isMediaEntityKind(kind) ? ids => bulkEditor.open(ids) : undefined}
      onPageSizeChange={(size) => page.setPageSize(size)}
      onLoadMore={() => page.loadMore()}
      onRequestChange={handleRequestChange}
    />
  {/if}
</section>

{#if canManage}
  <NameInputDialog
    open={createOpen}
    title={`New ${noun}`}
    placeholder={`${noun.charAt(0).toUpperCase()}${noun.slice(1)} name`}
    confirmLabel="Create"
    onConfirm={handleCreate}
    onClose={() => (createOpen = false)}
  />
  <ConfirmDialog
    open={confirmDeleteOpen}
    title={`Delete ${pendingDeleteIds.length === 1 ? noun : `${pendingDeleteIds.length} ${noun}s`}?`}
    message={`This removes ${pendingDeleteIds.length === 1 ? `the ${noun}` : `these ${noun}s`} and detaches ${pendingDeleteIds.length === 1 ? "it" : "them"} from any media. This cannot be undone.`}
    confirmLabel="Delete"
    danger
    onConfirm={handleConfirmDelete}
    onClose={() => (confirmDeleteOpen = false)}
  />
{:else if canDeleteMedia}
  <DeleteMediaDialog
    open={confirmDeleteOpen}
    ids={pendingDeleteIds}
    onDeleted={reloadAfterDelete}
    onClose={() => (confirmDeleteOpen = false)}
  />
{/if}

{#if lightboxCards.length > 0}
  <EntityLightbox
    cards={lightboxCards}
    initialIndex={lightboxIndex}
    onClose={closeLightbox}
    onRatingChange={clearEntityIndexPageCache}
    sharedKey={`index-${lightboxTitle}`}
  />
{/if}
