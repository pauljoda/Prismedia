<script lang="ts">
  import { Ban, Check, FileQuestion, FileText, Files, ShieldAlert } from "@lucide/svelte";
  import { Alert, Button, Disclosure, Select, Toggle, Skeleton, type SelectOption } from "@prismedia/ui-svelte";
  import type { AcquisitionManualImportReview, AcquisitionSummary } from "$lib/api/generated/model";
  import { selectableFile, importPlan } from "$lib/requests/manual-import";
  import { formatBytes } from "$lib/utils/format";

  let {
    review,
    kind,
    statusMessage,
    assignments,
    busy = false,
    onAssignmentChange,
    onImport,
    onReject,
  }: {
    kind?: AcquisitionSummary["kind"];
    review: AcquisitionManualImportReview | null;
    /** Preserve the acquisition's explanation when the review has no separate warning. */
    statusMessage?: string | null;
    assignments: Record<string, string>;
    busy?: boolean;
    onAssignmentChange: (targetEntityId: string, sourceRelativePath: string) => void;
    onImport: () => void;
    onReject: () => void;
  } = $props();

  let remainingOnly = $state(false);
  const plan = $derived(importPlan(review, assignments, kind));
  const remaining = $derived((review?.targets.length ?? 0) - plan.selections.length);
  const unsafe = $derived(Boolean(review?.files.some(file => file.isDangerous)));
  const warning = $derived(review?.warning || statusMessage || (unsafe ? "Verify the remaining media before importing." : null));
  const sourceOptions = $derived<SelectOption[]>([
    { value: "", label: "No file selected" },
    ...(review?.files ?? [])
      .filter(selectableFile)
      .map((file) => ({
        value: file.sourceRelativePath,
        label: file.sourceRelativePath,
        annotation: file.verificationFailure ? "Verification failed"
          : plan.used.has(file.sourceRelativePath) ? "Mapped" : formatBytes(Number(file.sizeBytes)),
      })),
  ]);

  function targetLabel(position: string | number | null | undefined, title: string): string {
    const prefix = position != null ? `${String(position).padStart(2, "0")} · ` : "";
    return `${prefix}${title}`;
  }

  function fileKindLabel(file: AcquisitionManualImportReview["files"][number]): string {
    if (file.isDangerous) return "Blocked, potentially dangerous";
    if (file.verificationFailure) return "Verification failed; retrying will verify this file again.";
    return file.canMap ? "Available for mapping" : "Other downloaded file";
  }
</script>

<section
  class="@container/review flex min-w-0 flex-col gap-4"
  aria-labelledby={review?.available ? "manual-import-heading" : undefined}
  aria-label={review?.available ? undefined : "Downloaded file review"}
>
  {#if review?.available}
    <div class="flex flex-col gap-1.5">
      <h2 id="manual-import-heading" class="font-heading text-base font-semibold text-foreground">
        Choose files to import
      </h2>
      {#if review.message && review.message !== warning}
        <p class="max-w-prose text-sm leading-relaxed text-muted-foreground">{review.message}</p>
      {/if}
    </div>
  {:else if review?.message && review.message !== warning}
    <p class="max-w-prose text-sm leading-relaxed text-muted-foreground">{review.message}</p>
  {/if}

  {#if warning}
    <Alert.Root class="border-warning/30 bg-warning-muted p-4 text-warning-text">
      <ShieldAlert />
      <Alert.Title>{unsafe ? "Unsafe file blocked" : "Import needs attention"}</Alert.Title>
      <Alert.Description class="text-warning-text [overflow-wrap:anywhere]">{warning}</Alert.Description>
    </Alert.Root>
  {/if}

  {#if !review}
    <Skeleton class="h-20 w-full" aria-label="Loading downloaded files" />
  {/if}

  {#if review?.available}
    <div class="flex flex-wrap items-center justify-between gap-3">
      <p class="text-sm font-medium text-foreground" role="status">
        {plan.selections.length} of {review.targets.length} {review.targets.length === 1 ? "item" : "items"} mapped
      </p>
      {#if review.targets.length > 1}
        <label class="flex items-center gap-2 text-sm text-text-secondary">
          Unassigned only
          <Toggle ariaLabel="Unassigned only" checked={remainingOnly} disabled={busy} onchange={value => remainingOnly = value} />
        </label>
      {/if}
    </div>
    <div class="rounded-md border border-border-subtle bg-surface-1">
      {#each review.targets.filter(target => !remainingOnly || !assignments[target.entityId]) as target (target.entityId)}
        {@const choice = assignments[target.entityId] ?? ""}
        <div class="grid min-w-0 gap-2 border-b border-border-subtle p-3 last:border-b-0 @lg/review:grid-cols-[minmax(0,2fr)_minmax(0,3fr)] @lg/review:items-center @lg/review:gap-4">
          <div class="flex min-w-0 items-start gap-2.5">
            {#if plan.conflicts.has(choice)}
              <ShieldAlert class="mt-0.5 size-4 shrink-0 text-warning-text" />
            {:else if choice}
              <Check class="mt-0.5 size-4 shrink-0 text-text-secondary" />
            {:else}
              <FileQuestion class="mt-0.5 size-4 shrink-0 text-text-muted" />
            {/if}
            <div class="min-w-0">
              <p class="whitespace-normal text-sm font-medium text-text-primary [overflow-wrap:anywhere]">
                {targetLabel(target.position, target.title)}
              </p>
            </div>
          </div>
          <div class="min-w-0">
            <Select
              class="h-auto min-h-control py-2"
              wrap
              disabled={busy}
              variant={plan.conflicts.has(choice) ? "error" : "default"}
              value={choice}
              options={sourceOptions}
              ariaLabel={`Downloaded file for ${targetLabel(target.position, target.title)}`}
              onchange={(sourceRelativePath) => onAssignmentChange(target.entityId, sourceRelativePath)}
            />
          </div>
        </div>
      {:else}
        <p class="p-4 text-sm text-text-secondary">
          {remainingOnly ? "All items have a file. Turn off Unassigned only to review them." : "No requested items are available."}
        </p>
      {/each}
    </div>
  {/if}

  {#if review}
    <div class="flex flex-col gap-3 @2xl/review:flex-row @2xl/review:items-center @2xl/review:justify-between">
      <p class="text-sm leading-relaxed {plan.conflicts.size ? 'text-warning-text' : 'text-muted-foreground'}">
        {#if !review.available}
          Prismedia will remove this download, block the exact release, and search again.
        {:else if plan.conflicts.size}
          Each track needs a different file. Review the highlighted choices.
        {:else if !plan.ready}
          Select at least one file to import.
        {:else}
          {plan.used.size} {plan.used.size === 1 ? "file" : "files"} selected{remaining ? " · " + remaining + " unassigned" : ""}
        {/if}
      </p>
      <div class="flex flex-wrap items-center gap-2">
        <Button type="button" variant="outline" class="gap-1.5" disabled={busy} onclick={onReject}>
          <Ban data-icon="inline-start" />
          Reject and search again
        </Button>
        {#if review.available}
          <Button
            type="button"
            variant="primary"
            class="gap-1.5"
            disabled={busy || !plan.ready}
            onclick={onImport}
          >
            <Check data-icon="inline-start" />
            Accept and import
          </Button>
        {/if}
      </div>
    </div>

    <Disclosure title="Downloaded files" icon={Files} count={review.files.length}>
      <div class="min-w-0">
        {#each review.files as file (file.sourceRelativePath)}
          <div class="flex min-w-0 items-start justify-between gap-3 border-b border-border-subtle px-3 py-2.5 last:border-b-0">
            <span class="flex min-w-0 items-start gap-2.5">
              {#if file.isDangerous}
                <ShieldAlert class="mt-0.5 h-3.5 w-3.5 shrink-0 text-warning-text" />
              {:else}
                <FileText class="mt-0.5 h-3.5 w-3.5 shrink-0 text-text-muted" />
              {/if}
              <span class="min-w-0">
                <span class={file.isDangerous
                  ? "block whitespace-normal text-sm text-warning-text [overflow-wrap:anywhere]"
                  : "block whitespace-normal text-sm text-text-primary [overflow-wrap:anywhere]"}>{file.sourceRelativePath}</span>
                <span class={file.isDangerous
                  ? "mt-0.5 block text-xs text-warning-text"
                  : "mt-0.5 block text-xs text-text-muted"}>{fileKindLabel(file)}</span>
                {#if file.verificationFailure}
                  <span class="mt-1 block text-xs leading-relaxed text-warning-text [overflow-wrap:anywhere]">{file.verificationFailure}</span>
                {/if}
              </span>
            </span>
            <span class="shrink-0 tabular-nums text-xs text-text-muted">{formatBytes(Number(file.sizeBytes))}</span>
          </div>
        {/each}
      </div>
    </Disclosure>
  {/if}
</section>
