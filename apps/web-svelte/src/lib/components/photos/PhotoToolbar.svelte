<script lang="ts">
  import { CalendarDays, ListChecks, PencilLine, SlidersHorizontal } from "@lucide/svelte";
  import { Badge, Button, SearchableSelect, SearchInput, Select, ToggleGroup } from "@prismedia/ui-svelte";
  import { CAPABILITY_KIND, ENTITY_KIND } from "$lib/entities/entity-codes";
  import {
    entityGridFilterFromId,
    type EntityGridBulkAction,
    type EntityGridFilterOption,
  } from "$lib/entities/entity-grid";
  import BulkSelectionBar from "$lib/components/entities/BulkSelectionBar.svelte";
  import EntityGridFilterDrawer from "$lib/components/entities/EntityGridFilterDrawer.svelte";
  import EntityGridToolbarActiveFilters from "$lib/components/entities/EntityGridToolbarActiveFilters.svelte";
  import ThumbnailSizeControl from "$lib/components/entities/ThumbnailSizeControl.svelte";
  import ToolbarPanel from "$lib/components/entities/ToolbarPanel.svelte";
  import ToolbarShell from "$lib/components/entities/ToolbarShell.svelte";
  import { formatPhotoMonth } from "$lib/photos/photo-dates";
  import type { PhotoMark } from "$lib/photos/photo-layout";
  import type { PhotoControls } from "$lib/photos/photo-controls.svelte";
  import { PHOTO_DENSITY, PHOTO_VIEW, type PhotoView } from "$lib/photos/photo-prefs";
  import type { PhotoSelection } from "$lib/photos/photo-selection.svelte";

  /** Search, view, filter, and selection controls of the Photos page. */
  interface Props {
    bulkActions: EntityGridBulkAction[];
    compact: boolean;
    controls: PhotoControls;
    /** Whether the selected photos are being edited. */
    editing: boolean;
    /** Set when something on the page failed and can be tried again. */
    errorMessage: string | null;
    height: number;
    marks: readonly PhotoMark[];
    onJump: (monthIndex: number) => void;
    onRetry: () => void;
    onToggleEditing: () => void;
    onToggleNsfw: (nsfw: boolean) => void;
    onViewChange: (view: PhotoView) => void;
    selection: PhotoSelection;
    /** Whether photos are on screen, so that their view, size, and selection can be changed. */
    showsPhotos: boolean;
    showSize: boolean;
    sticky: boolean;
  }

  let {
    bulkActions,
    compact,
    controls,
    editing,
    errorMessage,
    height = $bindable(),
    marks,
    onJump,
    onRetry,
    onToggleEditing,
    onToggleNsfw,
    onViewChange,
    selection,
    showsPhotos,
    showSize,
    sticky,
  }: Props = $props();

  const ALL_LIBRARIES = "all";
  // The drawer shows a group for each kind of capability it is given.
  const filterGroups: EntityGridFilterOption[] = [
    { id: CAPABILITY_KIND.rating, label: "", count: 0, capabilityKind: CAPABILITY_KIND.rating },
    { id: CAPABILITY_KIND.flags, label: "", count: 0, capabilityKind: CAPABILITY_KIND.flags },
  ];

  let drawerOpen = $state(false);

  const prefs = $derived(controls.prefs);

  const monthOptions = $derived(marks.map(({ month, count }) => ({
    value: month ?? formatPhotoMonth(null),
    label: formatPhotoMonth(month),
    description: `${count.toLocaleString()} ${count === 1 ? "photo" : "photos"}`,
  })));

  function jumpToMonth(value: string) {
    const index = monthOptions.findIndex((option) => option.value === value);
    if (index >= 0) onJump(index);
  }

  const activeFilters = $derived(
    prefs.filterIds
      .map((id) => entityGridFilterFromId(id, []))
      .filter((option): option is EntityGridFilterOption => option !== undefined),
  );
  const libraryOptions = $derived([
    { value: ALL_LIBRARIES, label: "All libraries" },
    ...controls.visibleLibraries.map(({ id, label }) => ({ value: id, label })),
  ]);
  const collectionItems = $derived(
    selection.ids.map((entityId) => ({ entityType: ENTITY_KIND.image, entityId })),
  );

  function setFilterIds(filterIds: string[]) {
    controls.prefs.filterIds = filterIds;
  }

  function changeView(next: string) {
    if (next === PHOTO_VIEW.days || next === PHOTO_VIEW.months) onViewChange(next);
  }
</script>

<ToolbarShell bind:height {sticky}>
  <!-- On phones the selection bar takes the place of the other controls, which leaves more room for photos. -->
  {#if !compact || !selection.active}
    <ToolbarPanel compact>
      <div class="photo-tools">
        <div class="toolbar-row search-row">
          <SearchInput bind:value={controls.query} ariaLabel="Search photos" placeholder="Search photos…" class="min-w-0 flex-1" onClear={() => (controls.query = "")} />
          {#if controls.visibleLibraries.length > 1}
            <Select
              class="w-auto max-w-[45%]"
              ariaLabel="Library"
              options={libraryOptions}
              value={prefs.libraryRootId ?? ALL_LIBRARIES}
              onchange={(value) => (controls.prefs.libraryRootId = value === ALL_LIBRARIES ? null : value)}
            />
          {/if}
          {#if showsPhotos && marks.length > 1}
            <SearchableSelect
              label="Jump to month"
              searchLabel="Find a month or year"
              emptyText="No matching months"
              options={monthOptions}
              maxResults={monthOptions.length}
              class="h-control w-auto shrink-0 gap-2 px-2"
              onchange={jumpToMonth}
            >
              {#snippet triggerContent()}
                <CalendarDays class="size-4" />
                <span class="jump-label">Jump to month</span>
              {/snippet}
            </SearchableSelect>
          {/if}
          {#if !showsPhotos}{@render filtersButton()}{/if}
        </div>
        {#if showsPhotos}
          <div class="toolbar-row view-row">
            <ToggleGroup.Root type="single" variant="outline" size="sm" aria-label="View" bind:value={() => prefs.view, changeView}>
              <ToggleGroup.Item value={PHOTO_VIEW.days}>Days</ToggleGroup.Item>
              <ToggleGroup.Item value={PHOTO_VIEW.months}>Months</ToggleGroup.Item>
            </ToggleGroup.Root>
            {#if showSize}
              <ThumbnailSizeControl
                label="Photo size"
                min={PHOTO_DENSITY.min}
                max={PHOTO_DENSITY.max}
                value={prefs.density}
                onChange={(density) => (controls.prefs.density = density)}
              />
            {/if}
            <div class="toolbar-trailing">
              {#if prefs.view === PHOTO_VIEW.days && !selection.active}
                <Button variant="ghost" size="sm" aria-label="Select" title="Select photos" onclick={() => (selection.active = true)}>
                  <ListChecks class="size-3.5" />
                  <span class="hidden min-[520px]:inline">Select</span>
                </Button>
              {/if}
              {@render filtersButton()}
            </div>
          </div>
        {/if}
      </div>
    </ToolbarPanel>
  {/if}

  {#if activeFilters.length > 0 && (!compact || !selection.active)}
    <EntityGridToolbarActiveFilters
      activeFilterIds={prefs.filterIds}
      {activeFilters}
      canClearFilters
      onActiveFilterIdsChange={setFilterIds}
      onClearFilters={() => controls.clear()}
    />
  {/if}

  {#if selection.active}
    <BulkSelectionBar
      actions={editButton}
      allSelectedNsfw={selection.photos.length > 0 && selection.photos.every((photo) => photo.isNsfw)}
      {bulkActions}
      class={compact ? "is-alone" : undefined}
      {collectionItems}
      collectionNoun="album"
      onClearSelection={() => selection.clear()}
      onSelectionActiveChange={() => selection.close()}
      onToggleNsfwFlag={onToggleNsfw}
      selectedCount={selection.ids.length}
      selectedIds={selection.ids}
      tuckedAfterPrevious={!compact && activeFilters.length > 0}
    />
  {/if}

  {#if errorMessage}
    <div class="toolbar-bar toolbar-error" role="alert">
      <span>{errorMessage}</span>
      <Button variant="outline" size="xs" onclick={onRetry}>Retry</Button>
    </div>
  {/if}

  <!-- Inside the shell, because the page can be scrolled far from its top when filters are opened. -->
  {#if drawerOpen && !selection.active}
    <EntityGridFilterDrawer
      activeFilterIds={prefs.filterIds}
      entityKind={ENTITY_KIND.image}
      filterOptions={filterGroups}
      onActiveFilterIdsChange={setFilterIds}
      showCounts={false}
    />
  {/if}
</ToolbarShell>

{#snippet editButton()}
  <Button variant={editing ? "secondary" : "ghost"} size="sm" aria-label="Edit" aria-expanded={editing} onclick={onToggleEditing}>
    <PencilLine class="size-3.5" />
    <span class="hidden min-[520px]:inline">Edit</span>
  </Button>
{/snippet}

{#snippet filtersButton()}
  <Button
    variant={drawerOpen ? "secondary" : "ghost"}
    size="sm"
    aria-label="Filters"
    aria-expanded={drawerOpen}
    onclick={() => (drawerOpen = !drawerOpen)}
  >
    <SlidersHorizontal class="size-3.5" />
    <span class="hidden min-[520px]:inline">Filters</span>
    {#if activeFilters.length > 0}<Badge class="h-4 px-1 text-[10px]">{activeFilters.length}</Badge>{/if}
  </Button>
{/snippet}

<style>
  .photo-tools {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: 0.5rem;
    container: grid-tools / inline-size;
  }

  .search-row {
    flex: 1 1 24rem;
  }

  .toolbar-row {
    display: flex;
    align-items: center;
    gap: 0.5rem;
    min-width: 0;
  }

  .toolbar-trailing {
    display: flex;
    align-items: center;
    gap: 0.3rem;
    margin-left: auto;
  }

  @container grid-tools (max-width: 53rem) {
    .view-row { flex: 1 1 100%; }
  }

  @container grid-tools (max-width: 30rem) {
    .jump-label { display: none; }
    .toolbar-row, .toolbar-trailing { gap: 0.1rem; }
    .view-row { flex-wrap: wrap; }
    .toolbar-trailing :global(button span:not([data-slot])) { display: none; }
  }

  /* Without the panel above it, the bar closes its own top edge. */
  :global(.toolbar-stack .bulk-bar.toolbar-bar.is-alone) {
    margin-top: 0;
    border-top: 1px solid var(--toolbar-detail-border);
    border-radius: var(--radius-md, 10px);
    padding-block: 0.5rem;
  }

  .toolbar-error {
    justify-content: space-between;
    gap: 0.75rem;
    padding: calc(0.5rem + var(--toolbar-bar-overlap)) 0.85rem 0.5rem;
    color: var(--color-destructive);
    font-size: 0.85rem;
  }
</style>
