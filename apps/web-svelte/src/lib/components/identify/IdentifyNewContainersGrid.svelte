<script lang="ts">
  import { Button } from "@prismedia/ui-svelte";
  import { FolderPlus } from "@lucide/svelte";
  import type { EntityMetadataProposal } from "$lib/api/identify-types";
  import {
    reviewImagePreviewUrl,
    structuralDescendantProposals,
  } from "$lib/components/identify-review";
  import { aspectRatioForKind, toAspectRatioValue } from "$lib/entities/entity-thumbnail";

  interface Props {
    /** Provider containers that applying will create (volumes, seasons, discs, …). */
    containers: EntityMetadataProposal[];
    /** Called when a container is activated, to drill into the children filed inside it. */
    onWalkChild?: (container: EntityMetadataProposal) => void;
  }

  let { containers, onWalkChild }: Props = $props();

  function containerCover(container: EntityMetadataProposal): string | undefined {
    const image = container.images?.find((img) => img.kind === "cover" || img.kind === "poster" || img.kind === "thumbnail");
    return image ? reviewImagePreviewUrl(image, container.targetKind) : undefined;
  }

  function matchedInside(container: EntityMetadataProposal): number {
    return structuralDescendantProposals(container).filter((node) => Boolean(node.targetEntityId)).length;
  }
</script>

<div class="containers-grid p-3.5">
  {#each containers as container (container.proposalId)}
    {@const cover = containerCover(container)}
    {@const title = container.patch?.title ?? container.targetKind}
    {@const filed = matchedInside(container)}
    <div class="container-tile">
      <div class="container-cover-wrap">
        <Button variant="ghost" size="sm"
          type="button"
          class="container-cover h-auto whitespace-normal"
          style="aspect-ratio: {toAspectRatioValue(aspectRatioForKind(container.targetKind))};"
          onclick={() => onWalkChild?.(container)}
          aria-label={`Review new ${title}`}
        >
          {#if cover}
            <img src={cover} alt={title} loading="lazy" referrerpolicy="no-referrer" />
          {:else}
            <div class="container-cover-empty"></div>
          {/if}
          <span class="container-new-badge"><FolderPlus class="h-3 w-3" /><span>New</span></span>
        </Button>
      </div>
      <div class="container-title" title={title}>{title}</div>
      <div class="container-subtitle">{filed} filed inside</div>
    </div>
  {/each}
</div>

<style>
  .containers-grid {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(min(8rem, 100%), 9.5rem));
    justify-content: start;
    gap: 0.5rem;
  }

  .container-tile { display: grid; gap: 0.3rem; }
  .container-cover-wrap { position: relative; }
  .container-cover-wrap :global(.container-cover) { position: relative; display: block; width: 100%; overflow: hidden; border-radius: var(--radius-sm); border: 1px solid var(--color-border-accent); background: var(--color-surface-2); cursor: pointer; }
  .container-cover-wrap :global(.container-cover img) { width: 100%; height: 100%; object-fit: cover; }
  .container-cover-empty { width: 100%; height: 100%; background: var(--color-surface-2); }
  .container-new-badge { position: absolute; left: 0.3rem; bottom: 0.3rem; display: inline-flex; align-items: center; gap: 0.25rem; border-radius: 4px; border: 1px solid var(--color-border-accent-strong); background: color-mix(in srgb, #060810 65%, transparent); color: var(--color-text-accent); font-size: var(--text-caption); font-variant-numeric: tabular-nums; padding: 0.12rem 0.35rem; }
  .container-title { font-size: var(--text-caption); line-height: 1.2; color: var(--color-text-primary); overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .container-subtitle { font-size: var(--text-caption); line-height: 1.2; color: var(--color-text-muted); overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
</style>
