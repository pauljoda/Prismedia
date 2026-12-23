<script lang="ts">
  import type { Snippet } from "svelte";

  /** Holds a page's toolbar panel and the bars tucked beneath it, kept in view below the app header. */
  interface Props {
    children: Snippet;
    /** Reports the toolbar's current height, for content that has to stay clear of it. */
    height?: number;
    /** Whether the toolbar stays in view while the page scrolls. */
    sticky?: boolean;
  }

  let { children, height = $bindable(0), sticky = true }: Props = $props();
</script>

<div bind:offsetHeight={height} class="toolbar-shell" class:is-sticky={sticky}>
  <div class="toolbar-stack">
    {@render children()}
  </div>
</div>

<style>
  .toolbar-shell {
    position: relative;
    z-index: 4;
    display: flex;
    flex-direction: column;
    padding-top: 0.5rem;
    background: transparent;
    pointer-events: none;

    --toolbar-detail-slideout-inset: 5px;
    --toolbar-bar-overlap: 0.5rem;
  }

  .toolbar-shell.is-sticky {
    position: sticky;
    top: var(--prismedia-canvas-header-height, 3.5rem);
  }

  .toolbar-stack {
    display: flex;
    flex-direction: column;
    min-width: 0;
    pointer-events: auto;
  }

  .toolbar-stack :global(.toolbar-bar) {
    position: relative;
    display: flex;
    align-items: center;
    min-width: 0;
    margin-inline: var(--toolbar-detail-slideout-inset);
    margin-top: calc(-1 * var(--toolbar-bar-overlap));
    border-radius: 0 0 var(--radius-lg) var(--radius-lg);
    background: var(--paper-grain) 0 0 / 256px var(--color-surface-2);
    box-shadow: var(--shadow-panel);
    animation: slide-under var(--duration-moderate) var(--ease-enter);
  }

  /* A bar drawn open with its page is simply there. */
  :global([data-untouched]) .toolbar-stack :global(.toolbar-bar) { animation-duration: 0s; }

  /* Bars come out from under the toolbar they belong to. */
  @keyframes slide-under { from { translate: 0 -70%; opacity: 0; } }
</style>
