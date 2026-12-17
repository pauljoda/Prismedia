<script lang="ts">
  import { LockKeyhole } from "@lucide/svelte";
  import { Checkbox } from "@prismedia/ui-svelte";
  import type { EntityMetadataProposal } from "$lib/api/identify-types";
  import { reviewFieldLabels } from "$lib/components/identify-review";
  import ReviewFieldValue from "./ReviewFieldValue.svelte";

  interface Props {
    proposal: EntityMetadataProposal;
    rows: { field: string; current: string }[];
    selectedFields: Record<string, boolean>;
    lockedFields: ReadonlySet<string>;
    onFieldChange: (field: string, selected: boolean) => void;
    compare?: boolean;
    selectable?: boolean;
    showCheckbox?: boolean;
  }

  let {
    proposal, rows, selectedFields, lockedFields, onFieldChange,
    compare = true, selectable = true, showCheckbox = true,
  }: Props = $props();
</script>

{#if rows.length}
  <div class="@container">
    <div class="columns hidden border-b border-border-subtle bg-surface-1 py-2 text-caption text-text-muted @min-[32rem]:grid" class:compare>
      <span>Field</span>
      {#if compare}<span>Current</span>{/if}
      <span>Proposed</span>
    </div>
    <ul class="divide-y divide-border-subtle">
      {#each rows as { field, current } (field)}
        {@const label = reviewFieldLabels[field] ?? field}
        {@const locked = lockedFields.has(field)}
        {@const selected = selectedFields[field] && !locked}
        <li class="columns grid py-3 text-sm [overflow-wrap:anywhere]" class:compare>
          <div class="flex flex-wrap items-start gap-x-2 gap-y-1 self-start text-caption font-medium text-text-secondary">
            {#if showCheckbox}
              <Checkbox
                size="md"
                disabled={!selectable || locked}
                checked={selected ?? false}
                aria-label="Accept {label}"
                onchange={(checked) => onFieldChange(field, checked)}
              />
            {/if}
            <span>{label}</span>
            {#if locked}
              <span class="inline-flex items-center gap-1 text-caption text-text-muted" title="Kept in your library">
                <LockKeyhole class="size-3" aria-hidden="true" />Protected
              </span>
            {/if}
          </div>
          {#if compare}
            <div class="min-w-0 text-text-secondary">
              <span class="mobile-label" data-label="Current"></span>
              {#if current}<p class="whitespace-pre-line">{current}</p>{:else}<span class="text-text-muted">Empty</span>{/if}
            </div>
          {/if}
          <div class="min-w-0" class:text-text-muted={showCheckbox && !selected} class:text-text-primary={!showCheckbox || selected}>
            {#if compare}<span class="mobile-label" data-label="Proposed"></span>{/if}
            <ReviewFieldValue {proposal} {field} />
          </div>
        </li>
      {/each}
    </ul>
  </div>
{/if}

<style>
  .columns {
    grid-template-columns: minmax(0, 1fr);
    gap: 0.5rem 1rem;
    padding-inline: 1rem;
  }
  .mobile-label::before {
    content: attr(data-label);
    font-size: var(--text-caption);
    color: var(--color-text-muted);
  }
  @container (min-width: 32rem) {
    .columns { grid-template-columns: 7rem minmax(0, 1fr); }
    .columns.compare { grid-template-columns: 7rem repeat(2, minmax(0, 1fr)); }
    .mobile-label { display: none; }
  }
</style>
