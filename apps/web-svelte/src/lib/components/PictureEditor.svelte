<script lang="ts">
  import { Button, Dialog, Toggle } from "@prismedia/ui-svelte";
  import { RotateCcw, SlidersHorizontal, X, Film, Image } from "@lucide/svelte";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import { ENTITY_KIND } from "$lib/entities/entity-codes";
  import { neutralAdjustments, type VisualFilterSource } from "$lib/entities/visual-filters";
  import { PictureFilters } from "./picture-filters.svelte";
  import PictureFilter from "./PictureFilter.svelte";
  import PictureFilterControls from "./PictureFilterControls.svelte";
  import PictureSources from "./PictureSources.svelte";
  import PicturePreview from "./PicturePreview.svelte";

  let { entityId, title, kind, onClose }: {
    entityId: string; title: string; kind: string; onClose: () => void;
  } = $props();

  const nsfw = useNsfw();
  const hideNsfw = $derived(nsfw.mode !== "show");
  const gallery = $derived(kind === ENTITY_KIND.gallery);
  const scope = $derived(gallery ? "gallery" : kind === ENTITY_KIND.videoSeason ? "season" : "series");
  const filters = new PictureFilters(() => entityId, () => hideNsfw);
  let source = $state.raw<VisualFilterSource>();
  let pictureFilter = $state("");
  const inherited = $derived(filters.state?.inherited);

  $effect(() => {
    // Discard the previous preview if the viewer tightens their visibility settings.
    if (hideNsfw) source = undefined;
  });

  async function save() {
    await filters.save();
    if (!filters.error && !filters.saving) onClose();
  }
</script>

<Dialog open fullscreen ariaLabel="Picture settings" {onClose} dismissible={!filters.saving}>
  <div class="layout">
    <section class="preview">
      <header class="flex items-center gap-3 border-b border-border-subtle bg-surface-1 py-3 ps-3 pe-5">
        <Button variant="ghost" size="icon-lg" aria-label="Close editor" disabled={filters.saving} onclick={onClose}><X /></Button>
        <div class="min-w-0">
          <p class="text-xs text-text-secondary">Picture settings · Shared {scope}</p>
          <h2 class="font-heading font-semibold truncate">{title}</h2>
        </div>
      </header>
      <PictureFilter settings={filters.enabled ? filters.draft : null} bind:filter={pictureFilter} />
      <div class="stage">
        {#if source}
          {#key source.entityId}
            <PicturePreview entityId={source.entityId} {pictureFilter} {hideNsfw} />
          {/key}
        {:else}
          <span>Choose {gallery ? "an image" : "an episode"} to preview.</span>
        {/if}
      </div>
      <div class="source-bar flex items-center gap-3 px-4 py-3 border-t border-border-subtle bg-surface-1">
        <span class="flex gap-2 items-center text-sm text-text-secondary">
          {#if gallery}<Image class="size-4" />{:else}<Film class="size-4" />{/if} Preview
        </span>
        <div class="flex-1 min-w-0">
          {#key hideNsfw}
            <PictureSources {entityId} {hideNsfw} {gallery} bind:selected={source} />
          {/key}
        </div>
      </div>

    </section>
    <aside class="adjustments bg-surface-1" aria-label="Adjustments">
      <header class="flex items-center gap-3 border-b border-border-subtle px-5 py-4">
        <SlidersHorizontal class="size-5 text-text-secondary" />
        <h3 class="flex-1 font-heading font-semibold">{filters.enabled ? "Picture" : "Original picture"}</h3>
        <Toggle ariaLabel="Preview filters" checked={filters.enabled} onchange={enabled => filters.enabled = enabled} />
      </header>
      <div class="options min-h-0 overflow-y-auto px-5">
      {#if filters.state?.canEdit}
        <p class="mt-4 text-xs leading-relaxed text-text-secondary">
          {#if filters.restoring}
            {inherited ? "Restoring settings from " + inherited.title : "Removing settings for this " + scope}
          {:else if !filters.state.own && inherited && !filters.changed}
            Inherited from {inherited.title}
          {:else}
            Applies to {gallery ? "images" : "episodes"} without a more specific setting.
          {/if}
        </p>
        {#if source?.hasOverride}
          <p class="mt-2 text-xs text-text-secondary">This preview shows your draft. Outside the editor, this item keeps its more specific setting.</p>
        {/if}
        <PictureFilterControls bind:values={filters.draft} disabled={filters.saving} />
        <div class="flex flex-wrap items-center justify-between gap-2 mt-2">
          <Button variant="ghost" size="sm" disabled={filters.saving} onclick={() => filters.draft = neutralAdjustments()}>
            <RotateCcw /> Original
          </Button>
          {#if filters.state.own}
            <Button variant="ghost" size="sm" disabled={filters.saving || filters.restoring} onclick={() => filters.restore()}>
              {inherited ? "Use series settings" : "Remove settings"}
            </Button>
          {/if}
        </div>
      {:else if filters.state}
        <p>Only administrators can change shared picture settings.</p>
      {:else if !filters.error}
        <p role="status">Loading picture settings…</p>
      {/if}
      {#if filters.error}
        <p role="alert" class="mt-2 text-sm">{filters.error}</p>
        {#if !filters.state}<Button variant="ghost" onclick={() => filters.retry()}>Retry</Button>{/if}
      {/if}
      </div>
      <footer class="flex gap-2 p-4 border-t border-border-subtle">
    <Button variant="ghost" disabled={filters.saving} onclick={onClose}>Cancel</Button>
    <Button class="grow" disabled={!filters.state?.canEdit || filters.saving || !filters.changed} onclick={save}>
      {filters.saving ? "Saving…" : "Save for " + scope}
    </Button>
      </footer>
    </aside>
  </div>
</Dialog>

<style>
  .layout {
    display: grid; height: 100%; min-height: 0;
    grid-template-columns: minmax(0,1fr) minmax(20rem,25%);
    grid-template-rows: minmax(0,1fr);
  }
  .preview, .adjustments {
    display: grid; grid-template-rows: auto minmax(0,1fr) auto;
    min-width: 0; min-height: 0;
  }
  .adjustments { border-inline-start: 1px solid var(--color-border-subtle); }
  .preview header, .adjustments header { min-height: 4.5rem; }
  .source-bar, .adjustments footer { min-height: 4.75rem; }
  .stage {
    position: relative; display: grid; place-items: center;
    background: black; font-size: var(--text-label); overflow: hidden;
    container-type: size;
  }
  .stage :global(.prismedia-media-engine) { max-height: 100cqh; }
  @media (max-width: 52rem) and (orientation: portrait), (max-width: 36rem) {
    .layout {
      grid-template-columns: minmax(0, 1fr);
      grid-template-rows: min(43dvh, 56.25vw + 7.25rem) minmax(0, 1fr);
    }
    .adjustments { border-inline-start: none; border-top: 1px solid var(--color-border-subtle); }
    .source-bar, .adjustments footer, .preview header, .adjustments header { min-height: 0; padding-block: .5rem; }
  }
  @media (orientation: landscape) and (max-height: 34rem) {
    .layout { grid-template-columns: minmax(0,1fr) minmax(17rem,38%); }
    .source-bar, .adjustments footer, .preview header, .adjustments header { min-height: 0; padding-block: .375rem; }
  }
</style>
