<script lang="ts">
  import {
    ChevronsDownUp,
    ChevronsUpDown,
    SlidersHorizontal,
  } from "@lucide/svelte";
  import type { Snippet } from "svelte";
  import { Badge, Button } from "@prismedia/ui-svelte";
  import type { FilterPreset } from "$lib/filter-presets";
  import type {
    EntityGridSort,
    EntityGridSortDir,
    EntityGridViewMode,
  } from "$lib/entities/entity-grid";
  import EntityGridPresetDropdown from "./EntityGridPresetDropdown.svelte";
  import EntityGridToolbarSearch from "./EntityGridToolbarSearch.svelte";
  import EntityGridToolbarViewControls from "./EntityGridToolbarViewControls.svelte";
  import ToolbarPanel from "./ToolbarPanel.svelte";

  interface Props {
    children: Snippet;
    selecting: boolean;
    activeFilterCount: number;
    activePresetId: string | null;
    barsCollapsed: boolean;
    drawerOpen: boolean;
    enableFeedView: boolean;
    entityKind?: string;
    hasCollapsibleRows: boolean;
    maxScale: number;
    mediaWall: boolean;
    minScale: number;
    onApplyPreset: (preset: FilterPreset) => void;
    onDeletePreset: (id: string) => void;
    onDrawerOpenChange: (open: boolean) => void;
    onMediaWallChange: (mediaWall: boolean) => void;
    onOverwritePreset: (id: string) => void;
    onQueryChange: (query: string) => void;
    onReshuffle: () => void;
    onSavePreset: (name: string) => void;
    onScaleChange: (scale: number) => void;
    onSortByChange: (sortBy: EntityGridSort) => void;
    onSortDirChange: (sortDir: EntityGridSortDir) => void;
    onToggleCollapse: () => void;
    onViewModeChange: (viewMode: EntityGridViewMode) => void;
    presets: FilterPreset[];
    query: string;
    scale: number;
    sortBy: EntityGridSort;
    sortDir: EntityGridSortDir;
    viewMode: EntityGridViewMode;
  }

  let {
    children,
    selecting,
    activeFilterCount,
    activePresetId,
    barsCollapsed,
    drawerOpen,
    enableFeedView,
    entityKind,
    hasCollapsibleRows,
    maxScale,
    mediaWall,
    minScale,
    onApplyPreset,
    onDeletePreset,
    onDrawerOpenChange,
    onMediaWallChange,
    onOverwritePreset,
    onQueryChange,
    onReshuffle,
    onSavePreset,
    onScaleChange,
    onSortByChange,
    onSortDirChange,
    onToggleCollapse,
    onViewModeChange,
    presets,
    query,
    scale,
    sortBy,
    sortDir,
    viewMode,
  }: Props = $props();
</script>

<ToolbarPanel compact>
  <div class="grid-tools" class:selecting>
    <EntityGridToolbarSearch
      {entityKind}
      {onQueryChange}
      {onReshuffle}
      {onSortByChange}
      {onSortDirChange}
      {query}
      {sortBy}
      {sortDir}
    />

    <div class="controls-row">
      <div class="control-cluster">
        <EntityGridToolbarViewControls
          {enableFeedView}
          {maxScale}
          {mediaWall}
          {minScale}
          {onMediaWallChange}
          {onScaleChange}
          {onViewModeChange}
          {scale}
          {viewMode}
        />
      </div>

      <div class="control-cluster control-cluster-trailing">
        <Button
          variant={drawerOpen ? "secondary" : "outline"}
          size="md"
          class="filter-toggle"
          aria-label="Filters"
          aria-expanded={drawerOpen}
          onclick={() => onDrawerOpenChange(!drawerOpen)}
        >
          <SlidersHorizontal class="h-3.5 w-3.5" />
          <span class="hidden min-[520px]:inline">Filters</span>
          {#if activeFilterCount > 0}
            <Badge class="h-4 px-1 text-caption">{activeFilterCount}</Badge>
          {/if}
        </Button>

        <EntityGridPresetDropdown
          {activePresetId}
          {presets}
          {onApplyPreset}
          {onSavePreset}
          {onOverwritePreset}
          {onDeletePreset}
        />

        {#if hasCollapsibleRows}
          <Button
            variant="ghost"
            size="icon-sm"
            title={barsCollapsed ? "Show active filters" : "Hide active filters"}
            aria-label={barsCollapsed ? "Show active filters" : "Hide active filters"}
            aria-expanded={!barsCollapsed}
            onclick={onToggleCollapse}
          >
            {#if barsCollapsed}
              <ChevronsUpDown class="h-3.5 w-3.5" />
            {:else}
              <ChevronsDownUp class="h-3.5 w-3.5" />
            {/if}
          </Button>
        {/if}
      </div>
    </div>
    {@render children()}
  </div>
</ToolbarPanel>

<style>
  .grid-tools {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: .5rem;
    container: grid-tools / inline-size;
  }
  .controls-row, .control-cluster {
    display: flex;
    align-items: center;
    gap: .35rem;
    min-width: 0;
  }
  .controls-row { flex-wrap: wrap; }
  .control-cluster-trailing { order: -1; }
  .grid-tools.selecting :global(.bulk-bar) { border-top: 1px solid var(--color-border-subtle); padding-top: .35rem; }
  @container grid-tools (max-width: 57rem) {
    .controls-row { flex: 1 1 auto; justify-content: space-between; }
    .control-cluster-trailing { order: 0; }
  }
  @container grid-tools (max-width: 34rem) {
    .controls-row, .control-cluster { gap: .1rem; }
    .grid-tools :global(.bulk-bar button[aria-label="Select"] span) { display: none; }
    .grid-tools :global(.bulk-bar button[aria-label="Select"]) {
      width: var(--spacing-control-sm);
      padding-inline: 0;
    }
  }
  @container grid-tools (max-width: 25rem) {
    /* Use the same icon targets as View mode when labels no longer fit. */
    .control-cluster-trailing :global(:is(.filter-toggle, .preset-toggle)) {
      min-width: var(--spacing-control-sm);
      height: var(--spacing-control-sm);
      padding-inline: 0;
    }
    .control-cluster-trailing :global(.filter-toggle > span:not([data-slot])),
    .control-cluster-trailing :global(.preset-toggle > span) {
      display: none;
    }
  }
  @container grid-tools (max-width: 17rem) {
    /* Pair sorting with filters and grid view controls with selection. */
    .controls-row { display: contents; }
    .control-cluster:not(.control-cluster-trailing),
    .grid-tools :global(.bulk-bar) { order: 1; }
    .control-cluster-trailing, .grid-tools :global(.bulk-bar) { margin-inline-start: auto; }
  }
</style>
