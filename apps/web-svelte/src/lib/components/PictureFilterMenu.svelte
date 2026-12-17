<script lang="ts">
  import { onMount } from "svelte";
  import { Contrast, RotateCcw, SlidersHorizontal } from "@lucide/svelte";
  import { Button, Toggle } from "@prismedia/ui-svelte";
  import { neutralAdjustments } from "$lib/entities/visual-filters";
  import PictureFilterControls from "./PictureFilterControls.svelte";
  import type { PictureFilters } from "./picture-filters.svelte";

  let {
    filters, inspector = false, compact = false, itemLabel = "This item",
  }: {
    filters: PictureFilters;
    /** Render the docked inspector instead of its toolbar controls. */
    inspector?: boolean;
    compact?: boolean;
    itemLabel?: string;
  } = $props();

  const active = $derived(filters.enabled && filters.adjusted);
  const origin = $derived(filters.state?.inherited?.title);
  const own = $derived(filters.state?.own && !filters.restoring);
  let panel = $state<HTMLElement>();

  onMount(() => {
    if (!panel) return;
    const previous = document.activeElement;
    panel.focus({ preventScroll: true });
    return () => {
      if (previous instanceof HTMLElement && previous.isConnected && panel?.contains(document.activeElement)) {
        previous.focus({ preventScroll: true });
      }
    };
  });
</script>

{#if inspector}
  <section aria-label="Picture settings" tabindex="-1" bind:this={panel} class="inspector">
    <header class="flex shrink-0 items-center gap-3 border-b border-border-subtle px-4 py-3">
      <div class="min-w-0 flex-1">
        <h3 class="font-heading font-semibold">Picture</h3>
        {#if filters.state}
          <p class="mt-0.5 text-xs break-words text-text-secondary">
            {#if filters.changed && !filters.restoring}
              Preview · {itemLabel}
            {:else if own}
              {itemLabel}
            {:else if origin}
              From {origin}
            {:else}
              Original
            {/if}
          </p>
        {/if}
      </div>
      {#if filters.state}
        <Toggle ariaLabel="Preview filters" checked={filters.enabled}
          onchange={enabled => filters.enabled = enabled} />
      {/if}
    </header>
    {#if filters.state?.canEdit}
      <div class="min-h-0 flex-1 overflow-y-auto overscroll-contain px-4">
        <PictureFilterControls bind:values={filters.draft} disabled={filters.saving} />
        {#if filters.state.own}
          <Button type="button" size="sm" variant="ghost" class="mb-4"
            disabled={filters.saving || filters.restoring}
            title={origin ? `Use filters from ${origin}` : "Remove this override"}
            onclick={() => filters.restore()}>
            {origin ? "Restore inherited" : "Remove override"}
          </Button>
        {/if}
      </div>
      {#if filters.error}<p role="alert" class="px-4 py-1 text-sm">{filters.error}</p>{/if}
      <footer class="flex shrink-0 flex-wrap items-center justify-end gap-1 border-t border-border-subtle p-3">
        <Button type="button" size="sm" variant="ghost" disabled={filters.saving} class="mr-auto"
          onclick={() => filters.draft = neutralAdjustments()}>
          <RotateCcw /> Original
        </Button>
        <Button variant="ghost" type="button" disabled={filters.saving}
          onclick={() => filters.setOpen(false)}>Cancel</Button>
        <Button type="button" disabled={filters.saving || !filters.changed}
          onclick={() => void filters.save()}>{filters.saving ? "Saving…" : "Save"}</Button>
      </footer>
    {:else if filters.error}
      <div class="flex items-center justify-between gap-3 p-3">
        <p role="alert">{filters.error}</p>
        <Button type="button" variant="secondary" onclick={() => filters.retry()}>Retry</Button>
      </div>
    {:else if !filters.state}
      <p role="status" class="p-4">Loading…</p>
    {/if}
  </section>
{:else}
  {#if filters.adjusted}
    <Button type="button" size={compact ? "detail-icon" : "icon-lg"} variant={active ? "secondary" : "ghost"}
      aria-label="Picture filters" aria-pressed={active}
      title={active ? "Show original picture" : "Apply picture filters"}
      onclick={() => filters.enabled = !filters.enabled}>
      <Contrast />
    </Button>
  {/if}
  {#if filters.state?.canEdit || filters.error || filters.open}
    <Button type="button" size={compact ? "detail-icon" : "icon-lg"}
      variant={filters.open ? "secondary" : "ghost"} aria-expanded={filters.open}
      aria-label="Picture settings" title="Picture settings" onclick={() => filters.setOpen(!filters.open)}>
      <SlidersHorizontal />
    </Button>
  {/if}
{/if}

<style>
  .inspector {
    display: flex;
    flex-direction: column;
    min-height: 0;
    min-width: 0;
    height: 100%;
    overflow: hidden;
    outline: none;
    background: var(--color-surface-1);
    color: var(--color-text-primary);
    padding-inline: env(safe-area-inset-left) env(safe-area-inset-right);
    padding-bottom: env(safe-area-inset-bottom);
  }
</style>
