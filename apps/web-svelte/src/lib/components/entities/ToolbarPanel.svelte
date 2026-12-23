<script lang="ts">
  import type { Snippet } from "svelte";

  /** The main panel of a page toolbar, with the page's accent along its top edge. */
  let { children, compact = false }: { children: Snippet; compact?: boolean } = $props();
</script>

<div class="toolbar-hero" class:compact>
  {@render children()}
</div>

<style>
  .toolbar-hero {
    position: relative;
    z-index: 3;
    display: flex;
    flex-direction: column;
    gap: 0.75rem;
    padding: 1rem;
    border-radius: var(--radius-lg);
    background: var(--paper-grain) 0 0 / 256px var(--color-surface-1);
    box-shadow: var(--shadow-panel);
  }

  .toolbar-hero.compact { padding: 0.45rem; }
</style>
