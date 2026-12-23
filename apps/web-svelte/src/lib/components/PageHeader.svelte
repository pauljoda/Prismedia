<script lang="ts">
  import type { Component, Snippet } from "svelte";
  import { PaperCut } from "@prismedia/ui-svelte";

  /** Title row at the top of a page, printed on a sheet cut from the page's own paper. */
  interface Props {
    icon: Component<{ class?: string }>;
    title: string;
    /** Exact number of matches, once the index has loaded. */
    count?: number;
    /** Actions shown at the end of the row. */
    children?: Snippet;
  }

  let { icon: Icon, title, count, children }: Props = $props();
</script>

<header class="page-head">
  <div class="page-head-paper"><PaperCut at="var(--cut-at)" /></div>
  <div class="page-head-meta">
    <h1 class="page-head-title">
      <Icon class="page-head-icon" />
      {title}
    </h1>
    {#if count !== undefined}
      <span class="page-count">{count.toLocaleString()}</span>
    {/if}
  </div>
  {@render children?.()}
</header>

<style>
  .page-head {
    --cut-at: clamp(15rem, 34%, 25rem);
    position: relative;
    isolation: isolate;
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 0.75rem 1rem;
    min-height: 3.5rem;
    margin-bottom: 2.25rem;
  }

  /* The sheet runs up under the see-through top bar and out to the page's edges. */
  .page-head-paper {
    position: absolute;
    z-index: -1;
    inset: calc(-1 * (var(--prismedia-canvas-header-height, 0px) + 6rem)) calc(-1 * var(--spacing-gutter)) -1rem;
  }

  .page-head-meta {
    min-width: 0;
    max-width: calc(var(--cut-at) - 1.5rem);
    display: flex;
    align-items: last baseline;
    gap: 0.8rem;
  }

  .page-head-title {
    display: inline-flex;
    align-items: center;
    gap: 0.6rem;
    font-size: clamp(1.75rem, 2.6vw, 2.35rem);
    line-height: 1.15;
  }

  .page-head-title :global(.page-head-icon) {
    flex: none;
    width: 0.78em;
    height: 0.78em;
    color: var(--entity-accent);
  }

  .page-count {
    color: var(--color-text-secondary);
    font-weight: 500;
  }

  @media (max-width: 640px) {
    .page-head { --cut-at: 62%; }
  }
</style>
