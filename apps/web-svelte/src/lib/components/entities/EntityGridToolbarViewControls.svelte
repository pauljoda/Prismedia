<script lang="ts">
  import { Image, LayoutGrid, List, Rows3 } from "@lucide/svelte";
  import { Button, ToggleGroup } from "@prismedia/ui-svelte";
  import { ENTITY_GRID_VIEW_MODE, type EntityGridViewMode } from "$lib/entities/entity-grid";
  import ThumbnailSizeControl from "./ThumbnailSizeControl.svelte";

  interface Props {
    enableFeedView?: boolean;
    maxScale: number;
    mediaWall: boolean;
    minScale: number;
    onMediaWallChange: (mediaWall: boolean) => void;
    onScaleChange: (scale: number) => void;
    onViewModeChange: (viewMode: EntityGridViewMode) => void;
    scale: number;
    viewMode: EntityGridViewMode;
  }

  let {
    enableFeedView = false,
    maxScale,
    mediaWall,
    minScale,
    onMediaWallChange,
    onScaleChange,
    onViewModeChange,
    scale,
    viewMode,
  }: Props = $props();

  const views = $derived([
    { value: ENTITY_GRID_VIEW_MODE.grid, label: "Grid", icon: LayoutGrid },
    { value: ENTITY_GRID_VIEW_MODE.list, label: "List", icon: List },
    ...(enableFeedView ? [{ value: ENTITY_GRID_VIEW_MODE.feed, label: "Feed", icon: Rows3 }] : []),
  ]);

  function selectView(next: string) {
    const view = views.find((view) => view.value === next);
    if (view && view.value !== viewMode) onViewModeChange(view.value);
  }
</script>

<div class="view-controls">
  <ToggleGroup.Root type="single" variant="outline" size="sm" aria-label="View mode"
    bind:value={() => viewMode, selectView}>
    {#each views as view (view.value)}
      <ToggleGroup.Item value={view.value} title={`${view.label} view`} aria-label={`${view.label} view`}>
        <view.icon class="size-3.5" />
      </ToggleGroup.Item>
    {/each}
  </ToggleGroup.Root>

  {#if viewMode !== ENTITY_GRID_VIEW_MODE.list}
    <Button variant={mediaWall ? "secondary" : "ghost"} size="icon-sm"
      title="Media wall" aria-label="Media wall" aria-pressed={mediaWall}
      onclick={() => onMediaWallChange(!mediaWall)}>
      <Image class="size-3.5" />
    </Button>

    <ThumbnailSizeControl min={minScale} max={maxScale} value={scale} label="Thumbnail columns" onChange={onScaleChange} />
  {/if}
</div>

<style>
  .view-controls {
    display: flex;
    align-items: center;
    gap: 0.3rem;
  }
</style>
