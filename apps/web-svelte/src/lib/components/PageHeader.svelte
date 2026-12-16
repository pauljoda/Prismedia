<script lang="ts">
  import type { Component, Snippet } from "svelte";

  /** Title row at the top of a library page. The icon takes the page's accent. */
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
  <div class="page-head-meta">
    <h1 class="page-head-title">
      <Icon class="h-5 w-5 page-head-icon" />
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
    display: flex;
    align-items: flex-end;
    justify-content: space-between;
    gap: 1rem;
    padding-bottom: 0.5rem;
    border-bottom: 1px solid var(--color-border-subtle);
    position: relative;
  }

  .page-head-meta {
    min-width: 0;
    display: flex;
    align-items: center;
  }

  .page-head-title {
    display: inline-flex;
    align-items: center;
    gap: 0.6rem;
    margin: 0;
    font-family: var(--font-heading, Geist, sans-serif);
    font-size: 1.55rem;
    font-weight: 600;
    letter-spacing: -0.025em;
    line-height: 1.05;
  }

  .page-head-title :global(.page-head-icon) {
    color: color-mix(in srgb, var(--entity-accent) 80%, var(--color-text-primary));
  }

  :global(.library-index) .page-head {
    flex-wrap: wrap;
    align-items: center;
    padding: 0;
    border: none;
  }
  :global(.library-index) .page-head-title {
    font-size: clamp(1.65rem, 2.4vw, 2.25rem);
    line-height: 1.2;
    gap: .65rem;
  }
  :global(.library-index) .page-head-title :global(.page-head-icon) {
    color: color-mix(in srgb, var(--library-accent, var(--entity-accent)) 80%, var(--color-text-primary));
    width: .85em;
    height: .85em;
  }
  .page-count {
    color: var(--color-text-muted);
    font: 500 .95rem/1 var(--font-mono);
    margin-left: .8rem;
  }
</style>
