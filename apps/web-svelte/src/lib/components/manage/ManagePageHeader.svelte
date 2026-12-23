<script lang="ts">
  import type { Component, Snippet } from "svelte";
  import { PaperCut, cn } from "@prismedia/ui-svelte";

  interface Props {
    title: string;
    icon?: Component;
    /** Compact facts under the title: counts, and states that need attention. */
    status?: Snippet;
    actions?: Snippet;
    actionsClass?: string;
    class?: string;
  }

  let { title, icon: Icon, status, actions, actionsClass, class: className }: Props = $props();
</script>

<!-- The header for pages that belong to no single kind: a neutral sheet over the mark's own papers. -->
<header class={cn("manage-head", className)}>
  <div class="title">
    <div class="paper"><PaperCut at="var(--cut-at)" spectrum /></div>
    <h1>
      {#if Icon}<Icon class="title-icon" aria-hidden="true" />{/if}
      {title}
    </h1>
    {#if status}
      <div class="flex flex-wrap items-center gap-x-6 gap-y-2">{@render status()}</div>
    {/if}
  </div>
  {#if actions}
    <div class={cn("actions flex flex-wrap items-center gap-2", actionsClass)}>{@render actions()}</div>
  {/if}
</header>

<style>
  .manage-head {
    --cut-at: clamp(14rem, 36%, 26rem);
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
  .paper { position: absolute; z-index: -1; inset: calc(-1 * (var(--prismedia-canvas-header-height, 0px) + 6rem)) calc(-1 * var(--spacing-gutter)) -1rem; }

  .title { display: grid; gap: 0.35rem; min-width: 0; max-width: calc(var(--cut-at) - 1.5rem); }
  h1 { display: inline-flex; align-items: center; gap: 0.6rem; font-size: clamp(1.75rem, 2.6vw, 2.35rem); line-height: 1.15; }
  h1 :global(.title-icon) { flex: none; width: 0.78em; height: 0.78em; color: var(--color-text-secondary); }

  /* The papers run behind the controls, so they lie on a tray of their own. */
  @media (min-width: 641px) {
    .actions { padding: 0.3rem; border-radius: var(--radius-md); background: var(--paper-grain) 0 0 / 256px var(--color-surface-1); box-shadow: var(--shadow-card); }
  }

  /* A page may have no controls for this person or section; an empty tray would leave a dot on the paper. */
  .actions:not(:has(:global(*))) { display: none; }

  /* On phones the sheet holds only the title; the controls sit on the page below it. */
  @media (max-width: 640px) {
    .manage-head { --cut-at: 62%; gap: 1.75rem; margin-bottom: 1.25rem; }
    .actions { width: 100%; }
    .actions > :global(:has(input)) { width: 100%; max-width: none; }
    .title { position: relative; width: 100%; min-height: 3rem; align-content: center; max-width: none; }
    .title h1 { max-width: calc(var(--cut-at) - 1.5rem); }
  }
</style>
