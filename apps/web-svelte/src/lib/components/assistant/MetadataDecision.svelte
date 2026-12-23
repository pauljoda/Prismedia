<script lang="ts">
  import { Button } from "@prismedia/ui-svelte";
  import { dismissMetadataReview, recheckMetadataReview, selectMetadataOption } from "$lib/api/generated/prismedia";
  import type { MetadataPreview, MetadataReview } from "$lib/api/generated/model";
  import { unwrapGenerated } from "$lib/api/generated-response";
  import ConfirmDialog from "$lib/components/entities/ConfirmDialog.svelte";

  interface Props {
    row: MetadataReview;
    enabled: boolean;
    showNsfw: boolean;
    expanded: boolean;
    toggle: () => void;
    finish: (message: string) => Promise<void>;
  }
  let { row, enabled, showNsfw, expanded, toggle, finish }: Props = $props();
  let busy = $state(false);
  let recheck = $state(false);
  let error = $state("");
  let choice = $state("");
  let preview = $state.raw<MetadataPreview | null>(null);
  const options = $derived(row.options ?? []);
  const artwork = $derived(options.some(item => item.artworkThumbnail));
  const reviewLabel = $derived.by(() => {
    if (expanded) return "Close review";
    if (artwork) return options.length > 1 ? "Compare artwork" : "Review artwork";
    if (row.isCollection) return "Review collection";
    return options.length === 1 ? "Review match" : "Compare " + options.length + " matches";
  });
  const selection = $derived(options.find(item => item.id === choice));
  const retry = $derived(row.retryAt && new Date(row.retryAt).getTime() > Date.now()
    ? "Retry scheduled for " + new Date(row.retryAt).toLocaleString(undefined, { dateStyle: "medium", timeStyle: "short" })
    : "Waiting for recheck");

  async function select(optionId: string, revision?: string) {
    if (busy) return;
    error = "";
    busy = true;
    choice = optionId;
    try {
      const response = unwrapGenerated<MetadataPreview>(
        await selectMetadataOption(row.id, { optionId, revision }, { showNsfw }), "Couldn’t verify this match.");
      if (revision) await finish(row.isCollection ? "Added to the collection." : "Metadata added. You can undo it in Changes.");
      else preview = response;
    } catch {
      preview = null;
      error = revision ? "Couldn’t apply this preview. Check the current values and preview again."
        : "No verified additions available. Check the item, plugin and monitoring settings, or try again after Identify finishes.";
    } finally { busy = false; }
  }

  async function dismiss() {
    busy = true;
    error = "";
    try {
      unwrapGenerated(await dismissMetadataReview(row.id, { dismissed: !row.dismissedAt, showNsfw }), "Couldn’t update this review.", [204]);
      await finish(row.dismissedAt ? "Reopened for review." : "Dismissed. You can reopen it in All activity.");
    } catch { error = "This review may have changed. Refresh and try again."; }
    finally { busy = false; }
  }

  async function retryLookup() {
    unwrapGenerated(await recheckMetadataReview(row.id, { showNsfw }),
      "Check the latest review and try again when the worker is idle.", [204]);
    await finish("Recheck requested. The worker waits for scans and Identify jobs to finish.");
  }
</script>

{#if row.stale}
  <span class="text-xs text-text-muted">A newer review or edit is available</span>
{:else if row.dismissedAt}
  <div class="flex items-center gap-2 text-xs text-text-secondary">
    Dismissed
    <Button size="sm" variant="ghost" disabled={busy} onclick={dismiss}>Reopen</Button>
  </div>
{:else}
  <div class="flex flex-wrap items-center gap-2">
    {#if options.length}
      <Button variant="secondary" size="sm" disabled={busy} aria-expanded={expanded}
        onclick={() => { preview = null; error = ""; toggle(); }}>
        {reviewLabel}
      </Button>
      <Button variant="ghost" size="sm" disabled={busy} onclick={dismiss}>Dismiss</Button>
    {:else}
      <span class="text-xs text-text-muted">{row.retryAt ? retry : "No change"}</span>
    {/if}
    {#if enabled && !row.isCollection && (!options.length || expanded) && !preview}
      <Button size="sm" variant="ghost" disabled={busy} onclick={() => recheck = true}>Check again</Button>
    {/if}
  </div>
  {#if expanded && options.length}
    <div class="mt-2 min-w-0 border-l-2 border-border-subtle pl-3 sm:pl-4" aria-busy={busy}>
      {#if preview && selection}
        <div class="grid gap-3">
          <div class="font-medium [overflow-wrap:anywhere]">{preview.match || selection.title}{selection.year ? " (" + selection.year + ")" : ""}</div>
          <div class="flex flex-wrap items-start gap-4">
            {#if preview.artworkPreview}
              <img alt={"Proposed artwork for " + row.title} class="max-h-48 w-28 rounded-sm object-contain"
                src={"data:image/jpeg;base64," + preview.artworkPreview} />
            {/if}
            <dl class="grid min-w-0 flex-1 basis-56 gap-2.5">
              {#each preview.fields as field}
                <div>
                  <dt class="text-xs text-text-muted">{field.label}</dt>
                  <dd class="mt-0.5 max-h-48 overflow-auto whitespace-pre-wrap [overflow-wrap:anywhere]">{field.value}</dd>
                </div>
              {/each}
            </dl>
          </div>
          {#if artwork}<p class="text-xs text-text-secondary">{selection.evidence}</p>{/if}
          <div class="flex flex-wrap gap-2">
            <Button size="sm" disabled={busy || !enabled} onclick={() => select(choice, preview?.revision)}>
              {busy ? "Checking…" : artwork ? "Add artwork" : row.isCollection ? "Add to collection" : "Confirm additions"}
            </Button>
            <Button size="sm" variant="ghost" disabled={busy} onclick={() => preview = null}>Back</Button>
          </div>
        </div>
      {:else}
        {#if !enabled}
          <p class="mb-2 text-xs text-text-secondary">Enable monitoring and the relevant fields in settings to confirm changes.</p>
        {/if}
        {#if artwork}
          <p class="mb-3 text-xs text-text-secondary">Best fit first. Preview checks the image again with the plugin. No extra model call.</p>
          <ol class="grid max-w-3xl gap-4 [grid-template-columns:repeat(auto-fit,minmax(min(9rem,100%),1fr))]">
            {#each options as item, i (item.id)}
              <li class="flex min-w-0 max-w-56 flex-col items-start gap-2">
                <img alt={row.title + ", artwork option " + (i + 1)} class="h-40 w-full rounded-sm bg-surface-3 object-contain"
                  src={"data:image/jpeg;base64," + item.artworkThumbnail} />
                <div class="font-medium">{item.title}</div>
                <p class="mb-auto text-xs leading-relaxed text-text-secondary [overflow-wrap:anywhere]">{item.evidence}</p>
                <Button variant="secondary" size="sm" disabled={!enabled || busy || item.conflict}
                  aria-label={"Preview artwork " + (i + 1)} onclick={() => select(item.id)}>
                  {busy && choice === item.id ? "Checking…" : "Preview"}
                </Button>
              </li>
            {/each}
          </ol>
        {:else}
          <ol class="divide-y divide-border-subtle">
            {#each options as item, i (item.id)}
              <li class="grid min-w-0 items-start gap-2 py-3 first:pt-0 sm:grid-cols-[minmax(0,1fr)_auto] sm:gap-5">
                <div class="min-w-0 space-y-1 [overflow-wrap:anywhere]">
                  <div class="font-medium">
                    {#if options.length > 1}<span class="mr-2 tabular-nums text-xs text-text-muted">{i + 1}</span>{/if}
                    {item.title}{item.year ? " (" + item.year + ")" : ""}
                  </div>
                  <p class="text-xs text-text-secondary">{item.evidence}</p>
                  {#if item.overview}<p class="max-w-prose leading-relaxed text-text-secondary">{item.overview}</p>{/if}
                </div>
                {#if item.conflict}
                  <span class="text-xs text-text-muted">Blocked by conflict</span>
                {:else}
                  <Button variant="secondary" size="sm" class="justify-self-start" disabled={!enabled || busy}
                    aria-label={"Preview " + item.title + (options.length > 1 ? ", option " + (i + 1) : "")}
                    onclick={() => select(item.id)}>{busy && choice === item.id ? "Checking…" : "Preview"}</Button>
                {/if}
              </li>
            {/each}
          </ol>
        {/if}
      {/if}
    </div>
  {/if}
{/if}
{#if error}<p role="alert" class="text-xs text-error-text">{error}</p>{/if}
{#if recheck}
  <ConfirmDialog open title={"Check " + row.title + " again?"}
    message="The worker will request fresh plugin results and may use your background model and any approved Vision checks. Strong matches can fill approved fields automatically. The daily limit still applies."
    confirmLabel="Request recheck" onConfirm={retryLookup} onClose={() => recheck = false} />
{/if}
