<script lang="ts">
  import { Info } from "@lucide/svelte";
  import { Button } from "@prismedia/ui-svelte";
  import type { EntityMetadataProposal } from "$lib/api/identify-types";
  import {
    proposalHasField,
    reviewBaseFieldKeys,
  } from "$lib/components/identify-review";
  import ReviewFieldTable from "./ReviewFieldTable.svelte";
  import ReviewSection from "./ReviewSection.svelte";

  interface Props {
    proposal: EntityMetadataProposal;
    lockedFields?: ReadonlySet<string>;
    selectedFields?: Record<string, boolean>;
    onFieldChange?: (field: string, selected: boolean) => void;
    onAllFields?: (selected: boolean) => void;
    currentValue?: (field: string) => string;
    title?: string;
    selectable?: boolean;
    variant?: "compare" | "summary";
  }

  let {
    proposal,
    selectedFields = {},
    lockedFields = new Set<string>(),
    onFieldChange = () => undefined,
    onAllFields = () => undefined,
    currentValue = () => "",
    title = "Base fields",
    selectable = true,
    variant = "compare",
  }: Props = $props();

  const fields = $derived(reviewBaseFieldKeys(proposal).filter((field) => proposalHasField(proposal, field)));
  const selectedCount = $derived(fields.filter((field) => selectedFields[field] && !lockedFields.has(field)).length);
</script>

<ReviewSection
  panelId={`base-fields-${proposal.proposalId}`}
  {title}
  meta={variant === "summary" ? `${fields.length} fields` : `${selectedCount} of ${fields.length} accepted`}
>
  {#snippet icon()}
    <Info class="h-3.5 w-3.5 text-text-accent" />
  {/snippet}
  {#snippet actions()}
    {#if selectable && variant === "compare"}
      <Button type="button" variant="ghost" size="sm" class="h-auto px-1.5 py-0.5" onclick={() => onAllFields(true)}>
        All
      </Button>
      <Button type="button" variant="ghost" size="sm" class="h-auto px-1.5 py-0.5" onclick={() => onAllFields(false)}>
        None
      </Button>
    {/if}
  {/snippet}

  <ReviewFieldTable
    {proposal}
    rows={fields.map(field => ({ field, current: currentValue(field) }))}
    {selectedFields}
    {lockedFields}
    {onFieldChange}
    {selectable}
    compare={variant === "compare"}
    showCheckbox={variant === "compare"}
  />
</ReviewSection>
