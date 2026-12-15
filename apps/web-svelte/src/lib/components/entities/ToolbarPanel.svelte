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
    border: 1px solid var(--toolbar-detail-border);
    border-radius: var(--radius-sm, 6px);
    background: var(--color-card);
    padding: 1rem 1.05rem;
  }

  .toolbar-hero::before {
    content: "";
    position: absolute;
    inset: 0 var(--radius-sm, 6px) auto var(--radius-sm, 6px);
    height: 2px;
    background: linear-gradient(
      to right,
      transparent 0%,
      color-mix(in srgb, var(--toolbar-page-accent) 46%, transparent) 12%,
      color-mix(in srgb, var(--toolbar-page-accent) 78%, #c7c9cc) 50%,
      color-mix(in srgb, var(--toolbar-page-accent) 46%, transparent) 88%,
      transparent 100%
    );
    pointer-events: none;
  }

  @media (max-width: 520px) {
    .toolbar-hero {
      padding: 0.8rem 0.75rem;
    }
  }

  .toolbar-hero.compact {
    padding: .4rem;
    background: color-mix(in srgb, var(--color-surface-1) 94%, transparent);
    backdrop-filter: blur(18px);
    border-color: var(--color-border-subtle);
    border-radius: var(--radius-md);
  }
  .toolbar-hero.compact::before { display: none; }
</style>
