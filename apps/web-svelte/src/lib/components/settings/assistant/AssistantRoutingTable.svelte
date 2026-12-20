<!--
  Where each kind of work runs: one row per kind of work, one column per enabled connection, with
  each column headed by its billing. On narrow screens, or with many connections, every row lists
  its connections as labelled choices instead.
-->
<script lang="ts">
  import type { Snippet } from "svelte";
  import type { AssistantModelAssignmentView, AssistantModelCatalogView, AssistantProviderView } from "$lib/api/generated/model";
  import { ASSISTANT_MODEL_ROLE } from "$lib/api/generated/codes";
  import AssistantConnectionMark from "./AssistantConnectionMark.svelte";
  import AssistantModelRow from "./AssistantModelRow.svelte";
  import { BILLING_LABELS, billingOf } from "./assistant-providers";

  interface Props {
    assignments: AssistantModelAssignmentView[];
    providers: AssistantProviderView[];
    catalogs: Record<string, AssistantModelCatalogView | "loading">;
    loadCatalog: (providerId: string, refresh?: boolean) => void;
    onSave: (role: string, providerId: string | null, model: string | null, effort: string | null, maxOutputTokens: number | null) => Promise<string | null>;
    /** Extra column detail by connection id, such as an API balance. */
    notes?: Record<string, string>;
    /** Rendered after the Chat row, as a `.routing-row`. */
    afterChat?: Snippet;
  }

  let { assignments, providers, catalogs, loadCatalog, onSave, notes = {}, afterChat }: Props = $props();

  /** More columns than this read better as per-row choices. */
  const MAX_COLUMNS = 4;
  const columns = $derived(providers.filter(item => item.enabled));
  const wide = $derived(columns.length > 0 && columns.length <= MAX_COLUMNS);

  function eligible(role: string) {
    return role === ASSISTANT_MODEL_ROLE.chat ? providers : providers.filter(item => item.allowAutomation !== false);
  }
</script>

<div class="routing" data-wide={wide || undefined} style:--routing-columns={columns.length}>
  <div class="routing-grid">
    <div class="routing-head" aria-hidden="true">
      <span class="text-kicker text-text-muted">Work</span>
      <span class="text-kicker text-text-muted">Model</span>
      {#each columns as column (column.id)}
        <span class="flex min-w-0 flex-col items-center gap-1 text-center">
          <AssistantConnectionMark provider={column} size="sm" />
          <span class="w-full truncate text-label text-text-primary">{column.name}</span>
          <span class="w-full truncate font-mono text-mono-sm text-text-muted">{BILLING_LABELS[billingOf(column)]}</span>
          {#if notes[column.id]}<span class="-mt-1 w-full truncate font-mono text-mono-sm text-text-muted">{notes[column.id]}</span>{/if}
        </span>
      {/each}
      <span></span>
    </div>
    {#if !columns.length}
      <p class="routing-row text-sm text-text-muted">Turn on a connection to choose models.</p>
    {/if}
    {#each assignments as assignment (assignment.role)}
      <AssistantModelRow {assignment} providers={eligible(assignment.role)} {columns} {catalogs} {loadCatalog} {onSave} />
      {#if assignment.role === ASSISTANT_MODEL_ROLE.chat}{@render afterChat?.()}{/if}
    {/each}
  </div>
</div>

<style>
  .routing {
    container: routing / inline-size;
  }

  .routing-grid {
    display: flex;
    flex-direction: column;
  }

  .routing-head {
    display: none;
  }

  .routing :global(.routing-row) {
    display: grid;
    grid-template-columns: minmax(0, 1fr) auto;
    column-gap: 1rem;
    row-gap: 0.25rem;
    align-items: center;
    padding-block: 1rem;
    border-top: 1px solid var(--color-border-subtle);
  }

  .routing-head + :global(.routing-row) {
    border-top: 0;
  }

  .routing :global(.routing-work),
  .routing :global(.routing-model) {
    grid-column: 1;
    min-width: 0;
  }

  .routing :global(.routing-action) {
    grid-column: 2;
    grid-row: 1 / span 2;
  }

  .routing :global(.routing-choices) {
    grid-column: 1 / -1;
    display: flex;
    flex-wrap: wrap;
    gap: 0.5rem;
    margin-top: 0.625rem;
  }

  .routing :global(.routing-choices:empty) {
    display: none;
  }

  .routing :global(.routing-detail) {
    grid-column: 1 / -1;
    margin-top: 0.75rem;
  }

  .routing :global(.routing-cell) {
    position: relative;
    display: inline-flex;
    min-height: var(--spacing-control);
    align-items: center;
    gap: 0.625rem;
    border: 1px solid var(--color-border-subtle);
    border-radius: var(--radius-sm);
    background: var(--color-surface-1);
    padding: 0.375rem 0.75rem 0.375rem 0.625rem;
    font-size: var(--text-control);
    color: var(--color-text-secondary);
    transition: background-color var(--duration-normal, 160ms), border-color var(--duration-normal, 160ms);
  }

  .routing :global(button.routing-cell:hover) {
    background: var(--color-surface-2);
    color: var(--color-text-primary);
  }

  .routing :global(button.routing-cell:focus-visible) {
    outline: 2px solid var(--color-ring);
    outline-offset: 2px;
  }

  .routing :global(.routing-cell[data-state="on"]) {
    border-color: var(--color-border-accent);
    background: var(--color-surface-3);
    color: var(--color-text-primary);
  }

  .routing :global(.routing-cell:disabled) {
    opacity: 0.5;
  }

  .routing :global(.routing-cell-off) {
    display: none;
  }

  .routing :global(.routing-cell-text) {
    display: inline-flex;
    min-width: 0;
    align-items: center;
    gap: 0.5rem;
  }

  /* The ring is neutral; the settings accent fills only the connection doing the work. */
  .routing :global(.routing-dot) {
    position: relative;
    flex: none;
    width: 0.875rem;
    height: 0.875rem;
    border-radius: 999px;
    border: 1.5px solid var(--color-border-default);
    transition: border-color var(--duration-normal, 160ms);
  }

  .routing :global(.routing-dot)::after {
    content: "";
    position: absolute;
    inset: 2px;
    border-radius: inherit;
    background: color-mix(in srgb, var(--settings-accent, var(--color-text-primary)) 75%, var(--color-text-primary));
    transform: scale(0);
    transition: transform var(--duration-moderate, 240ms) cubic-bezier(0, 0, 0.2, 1);
  }

  .routing :global([data-state="on"] .routing-dot) {
    border-color: color-mix(in srgb, var(--settings-accent, var(--color-text-primary)) 70%, var(--color-text-primary));
  }

  .routing :global([data-state="on"] .routing-dot)::after {
    transform: scale(1);
  }

  /* The connection being edited, before its model is saved. */
  .routing :global([data-state="target"] .routing-dot) {
    border-style: dashed;
    border-color: var(--color-text-secondary);
  }

  .routing :global([data-state="pending"] .routing-dot) {
    border-style: dashed;
    border-color: var(--color-text-secondary);
    animation: routing-turn 1.2s linear infinite;
  }

  @keyframes routing-turn {
    to { transform: rotate(360deg); }
  }

  @media (prefers-reduced-motion: reduce) {
    .routing :global(.routing-dot),
    .routing :global(.routing-dot)::after,
    .routing :global(.routing-cell) {
      transition: none;
      animation: none;
    }
  }

  @container routing (min-width: 46rem) {
    .routing[data-wide] .routing-grid {
      display: grid;
      grid-template-columns: minmax(6.5rem, 9rem) minmax(11rem, 1fr) repeat(var(--routing-columns), minmax(6.5rem, 9.5rem)) auto;
      column-gap: 1rem;
    }

    .routing[data-wide] .routing-head,
    .routing[data-wide] :global(.routing-row) {
      grid-column: 1 / -1;
      display: grid;
      grid-template-columns: subgrid;
      align-items: center;
    }

    .routing[data-wide] .routing-head {
      align-items: end;
      padding-block: 0.875rem;
    }

    .routing[data-wide] .routing-head + :global(.routing-row) {
      border-top: 1px solid var(--color-border-subtle);
    }

    .routing[data-wide] :global(.routing-work),
    .routing[data-wide] :global(.routing-model),
    .routing[data-wide] :global(.routing-action) {
      grid-column: auto;
      grid-row: auto;
    }

    .routing[data-wide] :global(.routing-model-span) {
      grid-column: 2 / -2;
    }

    .routing[data-wide] :global(.routing-choices) {
      display: contents;
    }

    .routing[data-wide] :global(.routing-cell),
    .routing[data-wide] :global(.routing-cell-off) {
      display: flex;
      justify-content: center;
      justify-self: stretch;
      min-height: 2.5rem;
      border-color: transparent;
      background: transparent;
      color: var(--color-text-muted);
    }

    .routing[data-wide] :global(.routing-cell[data-state="on"]) {
      border-color: transparent;
      background: var(--color-surface-2);
    }

    .routing[data-wide] :global(.routing-cell-text) {
      position: absolute;
      width: 1px;
      height: 1px;
      overflow: hidden;
      clip-path: inset(50%);
      white-space: nowrap;
    }

    .routing[data-wide] :global(.routing-dot) {
      width: 1rem;
      height: 1rem;
    }

    .routing[data-wide] :global(.routing-action) {
      justify-self: end;
    }

    .routing[data-wide] :global(.routing-detail) {
      grid-column: 1 / -1;
    }
  }
</style>
