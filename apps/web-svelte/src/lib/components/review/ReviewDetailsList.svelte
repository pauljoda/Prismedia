<script lang="ts">
  import { ChevronDown } from "@lucide/svelte";
  import { Button, Collapsible, cn } from "@prismedia/ui-svelte";
  import type { EntityMetadataProposal } from "$lib/api/identify-types";
  import {
    proposalFieldValue,
    proposalHasField,
    reviewBaseFieldKeys,
    readableProviderKey,
    reviewDateTypeLabel,
  } from "$lib/components/identify-review";
  import { METADATA_PATCH_FIELD } from "$lib/entities/entity-codes";
  import ReviewFieldTable from "./ReviewFieldTable.svelte";

  interface Props {
    proposal: EntityMetadataProposal;
    selectedFields: Record<string, boolean>;
    lockedFields?: ReadonlySet<string>;
    currentValue?: (field: string) => string;
    onFieldChange: (field: string, selected: boolean) => void;
    onAllFields: (selected: boolean) => void;
  }

  let { proposal, selectedFields, lockedFields = new Set<string>(), currentValue, onFieldChange, onAllFields }: Props = $props();

  let showUnchanged = $state(false);

  /**
   * Order, repetition, whitespace, and code-versus-label spellings are not changes worth reviewing:
   * a value compares as the set of its readable parts.
   */
  function parts(field: string, value: string): Set<string> {
    return new Set(
      readableCurrent(field, value)
        .split(/[,;]\s*/)
        .map((part) => part.replace(/\s+/g, " ").trim().toLowerCase())
        .filter(Boolean),
    );
  }

  function sameValue(field: string, current: string, proposed: string): boolean {
    if (field === METADATA_PATCH_FIELD.title || field === METADATA_PATCH_FIELD.description) {
      return current.trim() === proposed.trim();
    }
    const left = parts(field, current);
    const right = parts(field, proposed);
    return left.size === right.size && [...left].every((part) => right.has(part));
  }

  /** Current dates and stats arrive as "key: value" pairs; they read with the same labels as the proposal. */
  function readableCurrent(field: string, value: string): string {
    const label = field === METADATA_PATCH_FIELD.dates
      ? reviewDateTypeLabel
      : field === METADATA_PATCH_FIELD.stats
        ? readableProviderKey
        : null;
    if (!label) return value;
    return value
      .split(/,\s*/)
      .map((pair) => {
        const [key, ...rest] = pair.split(": ");
        return rest.length > 0 ? `${label(key ?? "")}: ${rest.join(": ")}` : pair;
      })
      .join(", ");
  }

  const rows = $derived(
    reviewBaseFieldKeys(proposal)
      .filter((field) => proposalHasField(proposal, field))
      .map((field) => {
        const current = readableCurrent(field, currentValue?.(field).trim() ?? "");
        const unchanged = current.length > 0 && sameValue(field, current, proposalFieldValue(proposal, field));
        return { field, current, unchanged };
      }),
  );
  const changes = $derived(rows.filter((row) => !row.unchanged));
  const unchanged = $derived(rows.filter((row) => row.unchanged));
  const selectedCount = $derived(rows.filter((row) => selectedFields[row.field] && !lockedFields.has(row.field)).length);
</script>

<section class="min-w-0 overflow-hidden rounded-[var(--radius-md)] border border-[var(--color-border-subtle)] bg-[var(--color-surface-2)]" aria-labelledby="review-details-heading-{proposal.proposalId}">
  <header class="flex items-center justify-between gap-3 border-b border-[var(--color-border-subtle)] px-4 py-2.5">
    <h3 id="review-details-heading-{proposal.proposalId}" class="font-heading text-sm font-semibold text-text-primary">
      Details <span class="ml-1 tabular-nums text-caption font-normal text-text-muted">{selectedCount}/{rows.length}</span>
    </h3>
    <div class="flex items-center gap-1">
      <Button variant="ghost" size="xs" onclick={() => onAllFields(true)}>All</Button>
      <Button variant="ghost" size="xs" onclick={() => onAllFields(false)}>None</Button>
    </div>
  </header>
  <ReviewFieldTable {proposal} rows={changes} {selectedFields} {lockedFields} {onFieldChange} compare={Boolean(currentValue)} />
  {#if unchanged.length > 0}
    <Collapsible.Root bind:open={showUnchanged}>
      <Collapsible.Trigger
        class="flex w-full items-center justify-between gap-3 border-t border-[var(--color-border-subtle)] px-4 py-2.5 text-left text-caption text-text-muted transition-colors hover:text-text-primary"
      >
        <span><span class="tabular-nums text-text-secondary">{unchanged.length}</span> unchanged</span>
        <ChevronDown class={cn("size-3.5 transition-transform motion-reduce:transition-none", showUnchanged && "rotate-180")} aria-hidden="true" />
      </Collapsible.Trigger>
      <Collapsible.Content>
        <ReviewFieldTable {proposal} rows={unchanged} {selectedFields} {lockedFields} {onFieldChange} compare={Boolean(currentValue)} />
      </Collapsible.Content>
    </Collapsible.Root>
  {/if}
</section>
