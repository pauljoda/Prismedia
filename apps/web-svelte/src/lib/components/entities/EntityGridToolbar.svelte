<script lang="ts">
  import { onMount } from "svelte";
  import type { FilterPreset } from "$lib/filter-presets";
  import { entityGridFilterFromId } from "$lib/entities/entity-grid";
  import type {
    EntityGridFilterOption,
    EntityGridBulkAction,
    EntityGridSort,
    EntityGridSortDir,
    EntityGridViewMode,
  } from "$lib/entities/entity-grid";
  import type { CollectionEntityType } from "$lib/collections/models";
  import BulkSelectionBar from "./BulkSelectionBar.svelte";
  import EntityGridToolbarActiveFilters from "./EntityGridToolbarActiveFilters.svelte";
  import EntityGridToolbarHero from "./EntityGridToolbarHero.svelte";
  import ToolbarShell from "./ToolbarShell.svelte";
  import { EntityGridToolbarCollapseController } from "./entity-grid-toolbar-collapse-controller.svelte";

  interface Props {
    activeFilterIds: string[];
    activePresetId?: string | null;
    allSelectedNsfw: boolean;
    /** True when every selected card is a wanted placeholder; enables the Remove wanted bulk action. */
    allSelectedWanted?: boolean;
    /** Removes the selected wanted placeholders (delete + discovery blacklist). */
    onRemoveWanted?: () => void;
    /** Persisted collapse state for the secondary toolbar rows; seeds the initial view. */
    barsCollapsed?: boolean;
    bulkActions: EntityGridBulkAction[];
    /** Collection-eligible members of the current selection, used by the Add to Collection menu. */
    collectionItems: { entityType: CollectionEntityType; entityId: string }[];
    canClearFilters: boolean;
    /** When true, exposes the vertical feed view mode toggle. */
    enableFeedView?: boolean;
    drawerOpen: boolean;
    /** Kind code of the grid, used to offer kind-specific sorts (e.g. references for taxonomy). */
    entityKind?: string;
    filterOptions: EntityGridFilterOption[];
    maxScale: number;
    minScale: number;
    onActiveFilterIdsChange: (ids: string[]) => void;
    onApplyPreset: (preset: FilterPreset) => void;
    /** Fired when the user manually collapses/expands the secondary rows, so the state can persist. */
    onBarsCollapsedChange?: (collapsed: boolean) => void;
    onClearFilters: () => void;
    onClearSelection: () => void;
    onEditSelected?: (ids: string[]) => void;
    onDeletePreset: (id: string) => void;
    onDrawerOpenChange: (open: boolean) => void;
    onSelectAllVisible: () => void;
    onSelectionActiveChange: (active: boolean) => void;
    onOverwritePreset: (id: string) => void;
    onQueryChange: (query: string) => void;
    onMediaWallChange: (mediaWall: boolean) => void;
    onSavePreset: (name: string) => void;
    onScaleChange: (scale: number) => void;
    onSortByChange: (sortBy: EntityGridSort) => void;
    onSortDirChange: (sortDir: EntityGridSortDir) => void;
    onToggleNsfwFlag: (markNsfw: boolean) => void;
    onReshuffle: () => void;
    onViewModeChange: (viewMode: EntityGridViewMode) => void;
    presets: FilterPreset[];
    mediaWall: boolean;
    query: string;
    scale: number;
    selectable: boolean;
    /** Whether the selection bar offers the Mark NSFW action (off for non-library grids). */
    showNsfwAction?: boolean;
    selectedCount: number;
    selectedIds: string[];
    selectionActive: boolean;
    sortBy: EntityGridSort;
    sortDir: EntityGridSortDir;
    viewMode: EntityGridViewMode;
  }

  let {
    activeFilterIds,
    activePresetId = null,
    allSelectedNsfw,
    allSelectedWanted = false,
    onRemoveWanted,
    barsCollapsed: initialBarsCollapsed = false,
    bulkActions,
    collectionItems,
    canClearFilters,
    enableFeedView = false,
    drawerOpen,
    entityKind,
    filterOptions,
    maxScale,
    minScale,
    onActiveFilterIdsChange,
    onApplyPreset,
    onBarsCollapsedChange,
    onClearFilters,
    onClearSelection,
    onEditSelected,
    onDeletePreset,
    onDrawerOpenChange,
    onSelectAllVisible,
    onSelectionActiveChange,
    onOverwritePreset,
    onQueryChange,
    onMediaWallChange,
    onSavePreset,
    onScaleChange,
    onSortByChange,
    onSortDirChange,
    onToggleNsfwFlag,
    onReshuffle,
    onViewModeChange,
    presets,
    mediaWall,
    query,
    scale,
    selectable,
    showNsfwAction = true,
    selectedCount,
    selectedIds,
    selectionActive,
    sortBy,
    sortDir,
    viewMode,
  }: Props = $props();

  const activeFilters = $derived(
    activeFilterIds
      .map((id) => entityGridFilterFromId(id, filterOptions))
      .filter((option): option is EntityGridFilterOption => Boolean(option)),
  );

  const hasCollapsibleRows = $derived(activeFilters.length > 0 || canClearFilters);
  const selecting = $derived(selectionActive || selectedCount > 0);

  // A persisted value seeds this mount; later prop changes must not overwrite a
  // manual in-session choice or the controller's scroll-driven compact state.
  // svelte-ignore state_referenced_locally
  const collapse = new EntityGridToolbarCollapseController(
    initialBarsCollapsed,
    (collapsed) => onBarsCollapsedChange?.(collapsed),
  );

  onMount(() => collapse.connectScroll());

</script>

<ToolbarShell>
  <EntityGridToolbarHero
    activeFilterCount={activeFilterIds.length}
    {activePresetId}
    barsCollapsed={collapse.barsCollapsed}
    {drawerOpen}
    {enableFeedView}
    {entityKind}
    {hasCollapsibleRows}
    {maxScale}
    {mediaWall}
    {minScale}
    {onApplyPreset}
    {onDeletePreset}
    {onDrawerOpenChange}
    {onMediaWallChange}
    {onOverwritePreset}
    {onQueryChange}
    {onReshuffle}
    {onSavePreset}
    {onScaleChange}
    {onSortByChange}
    {onSortDirChange}
    onToggleCollapse={() => collapse.toggle()}
    {onViewModeChange}
    {presets}
    {query}
    {scale}
    {sortBy}
    {sortDir}
    {viewMode}
    {selecting}
  >
    {#if selectable}
      <BulkSelectionBar
        {allSelectedNsfw}
        {allSelectedWanted}
        {onRemoveWanted}
        {bulkActions}
        {collectionItems}
        {onClearSelection}
        {onEditSelected}
        {onSelectAllVisible}
        {onSelectionActiveChange}
        {onToggleNsfwFlag}
        {showNsfwAction}
        {selectedCount}
        {selectedIds}
        {selectionActive}
        variant="inline"
        class={selecting ? "w-full" : ""}
      />
    {/if}
  </EntityGridToolbarHero>

  {#if !collapse.barsCollapsed && hasCollapsibleRows}
    <EntityGridToolbarActiveFilters
      {activeFilterIds}
      {activeFilters}
      {canClearFilters}
      {onActiveFilterIdsChange}
      {onClearFilters}
    />
  {/if}

</ToolbarShell>
