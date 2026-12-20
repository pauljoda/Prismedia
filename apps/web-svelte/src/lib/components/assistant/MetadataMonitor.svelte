<script lang="ts">
  import { onMount } from "svelte";
  import { Button, Checkbox, Toggle } from "@prismedia/ui-svelte";
  import { configureMetadataMonitor, getMetadataMonitor, undoMetadataReview } from "$lib/api/generated/prismedia";
  import type { MetadataCoverage, MetadataMonitorView, MetadataReview } from "$lib/api/generated/model";
  import { assetUrl } from "$lib/api/orval-fetch";
  import { unwrapGenerated } from "$lib/api/generated-response";
  import { resolveEntityHref } from "$lib/entities/entity-codes";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import { useSession } from "$lib/stores/session.svelte";
  import ConfirmDialog from "$lib/components/entities/ConfirmDialog.svelte";

  let { settings = false }: { settings?: boolean } = $props();
  const session = useSession();
  const nsfw = useNsfw();
  let view = $state.raw<MetadataMonitorView | null>(null);
  let changesOnly = $state(false);
  let offset = $state(0);
  let includeNsfw = $state(false);
  const fields = [
    { key: "dates", label: "Release and air dates", help: "Keep the precision supplied by the plugin." },
    { key: "credits", label: "Cast and crew", help: "Link existing people by unique name when credits are empty." },
    { key: "episodeIds", label: "Episode IDs", help: "Require matching season and episode numbers. Keep titles and numbering." },
    { key: "artwork", label: "Posters and covers", help: "Download missing artwork from public HTTPS image hosts." },
  ] as const satisfies readonly { key: keyof MetadataCoverage; label: string; help: string }[];
  let coverage = $state<MetadataCoverage>({});
  const changed = $derived(view && (view.includeNsfw !== includeNsfw
    || fields.some(field => !!coverage[field.key] !== !!view?.coverage?.[field.key])));
  const selected = $derived(["descriptions", "content ratings", ...fields.filter(field => coverage[field.key])
    .map(field => field.label.toLowerCase())].join(", "));
  let approve = $state(false);
  let undo = $state.raw<MetadataReview | null>(null);
  let error = $state(false);
  let busy = $state(false);
  let ticket = 0;
  const date = (value: string) => new Date(value).toLocaleString(undefined, { dateStyle: "medium", timeStyle: "short" });

  async function refresh() {
    const current = ++ticket;
    try {
      const result = unwrapGenerated<MetadataMonitorView>(await getMetadataMonitor({
        showNsfw: nsfw.mode !== "off", offset, changesOnly,
      }), "Couldn’t load metadata monitoring.");
      if (current === ticket) {
        view = result;
        coverage = { ...result.coverage };
        includeNsfw = result.includeNsfw && session.allowNsfw;
        error = false;
      }
    } catch {
      if (current === ticket) error = true;
    }
  }

  $effect(() => {
    nsfw.mode;
    offset;
    changesOnly;
    view = null;
    undo = null;
    void refresh();
    return () => { ticket++; };
  });
  onMount(() => {
    if (settings) return;
    const timer = setInterval(() => {
      if (!document.hidden && !offset && !undo) void refresh();
    }, 30000);
    return () => clearInterval(timer);
  });

  async function configure(enabled: boolean) {
    busy = true;
    try {
      unwrapGenerated(await configureMetadataMonitor({ enabled, includeNsfw: enabled && includeNsfw, coverage: enabled ? { ...coverage } : null }),
        "Couldn’t change monitoring. Check the background model and try again.", [204]);
      await refresh();
    } catch (e) {
      if (enabled) throw e;
      error = true;
    } finally { busy = false; }
  }
  async function revert() {
    if (!undo) return;
    unwrapGenerated(await undoMetadataReview(undo.id, { showNsfw: nsfw.mode !== "off" }),
      "Couldn’t undo this match. Check for later edits or locked fields.", [204]);
    await refresh();
  }
</script>

{#if error}
  <p class="text-sm text-error-text" role="alert">Couldn’t update metadata monitoring. <Button size="sm" onclick={refresh}>Retry</Button></p>
{:else if !view}
  <p class="text-sm text-text-secondary" role="status">Reading metadata activity…</p>
{:else if settings}
  <div id="metadata-monitor" class="mt-3 grid gap-2 border-t border-border-subtle pt-4 text-sm">
    <div class="flex items-center justify-between gap-4">
      <label for="fill-metadata" class="font-medium">Fill missing library metadata</label>
      <Toggle id="fill-metadata" ariaLabel="Fill missing library metadata" checked={view.enabled}
        disabled={busy || (!session.ai?.upgradeReady && !view.enabled)}
        onchange={enabled => { if (enabled) approve = true; else void configure(false); }} />
    </div>
    <p class="max-w-prose text-text-secondary">After Identify finishes, use the AI Upgrade model to check plugin matches and add missing descriptions and content ratings. Works even when Auto Identify is off.</p>
    {#if !session.ai?.upgradeReady}
      <p class="text-xs text-text-secondary">Choose an AI Upgrade model with “Titles and descriptions” access first.</p>
    {:else}
      <fieldset disabled={busy} class="my-1 grid gap-x-6 gap-y-3 sm:grid-cols-2">
        <legend class="mb-2 font-medium">Also fill</legend>
        {#each fields as field}
          <div class="flex items-start gap-2">
            <Checkbox id={"fill-" + field.key} aria-describedby={"help-" + field.key} class="mt-1 shrink-0"
              checked={!!coverage[field.key]} onchange={value => coverage[field.key] = value} />
            <div>
              <label class="cursor-pointer" for={"fill-" + field.key}>{field.label}</label>
              <p id={"help-" + field.key} class="mt-0.5 text-xs leading-relaxed text-text-secondary">{field.help}</p>
            </div>
          </div>
        {/each}
      </fieldset>
      {#if session.allowNsfw}
        <label class="flex items-center gap-2"><Checkbox checked={includeNsfw} onchange={value => includeNsfw = value} />Include adult content</label>
      {/if}
      {#if view.enabled && changed}
        <div class="flex flex-wrap gap-2">
          <Button size="sm" disabled={busy} onclick={() => approve = true}>Review changes</Button>
          <Button size="sm" variant="ghost" disabled={busy} onclick={refresh}>Cancel</Button>
        </div>
      {/if}
    {/if}
    <div class="flex flex-wrap justify-between gap-2 text-xs text-text-secondary">
      <span>{view.enabled ? view.status : "Off"}{view.enabled && view.includeNsfw ? " · Includes adult content" : ""}</span>
      <a href="/assistant/monitoring?view=metadata" class="underline underline-offset-4">Review activity and undo</a>
    </div>
  </div>
  {#if approve}
    <ConfirmDialog open title={view.enabled ? "Update library monitoring?" : "Fill missing metadata across the library?"}
      message={`Automatically fill missing ${selected} on strong Identify matches. ${coverage.artwork ? "Image hosts will receive artwork requests. " : ""}Your model may receive titles, candidate descriptions, media details and permitted dialogue excerpts. Up to ${view.dailyLimit} model calls per UTC day. Provider charges may apply. ${includeNsfw ? "Adult content is included." : "Adult content is excluded."} Review and undo matches in Monitoring.`}
      confirmLabel={view.enabled ? "Save changes" : "Enable monitoring"} onConfirm={() => configure(true)} onClose={() => approve = false} />
  {/if}
{:else}
  <div class="grid min-w-0 gap-4 text-sm">
    <div class="flex flex-wrap items-center justify-between gap-2">
      <span>{view.enabled ? view.status : "Metadata monitoring is off."}</span>
      <a href="/settings/assistant#metadata-monitor" class="underline underline-offset-4">Manage in settings</a>
    </div>
    <div class="flex flex-wrap items-center justify-between gap-3 text-xs text-text-secondary">
      <label class="flex items-center gap-2"><Checkbox checked={changesOnly} onchange={value => { changesOnly = value; offset = 0; }} />Changes only</label>
      <span class="font-mono">{view.calls} / {view.dailyLimit} model calls today · UTC</span>
    </div>
    <div class="divide-y divide-border-subtle border-y border-border-subtle">
      {#each view.reviews as row (row.id)}
        {@const added = [row.description && "Description", row.classification && "Content rating",
          ...(row.additions ?? []).map(field => field.label)].filter(Boolean)}
        <article class="grid min-w-0 gap-1.5 py-4">
          <div class="flex flex-wrap items-baseline justify-between gap-x-3 gap-y-1">
            <a class="min-w-0 [overflow-wrap:anywhere] font-medium hover:underline" href={resolveEntityHref(row.kind, row.entityId)}>{row.title}</a>
            <time class="shrink-0 text-xs text-text-muted" datetime={row.at}>{date(row.at)}</time>
          </div>
          <p class="break-words text-text-secondary">{row.match && row.match !== row.title ? row.match + " · " : ""}{row.reason}</p>
          <p class="break-words text-xs text-text-muted">{[row.provider, row.model, row.sentExcerpts && "Subtitle excerpts shared"].filter(Boolean).join(" · ")}</p>
          {#if added.length}
            <div class="flex items-start justify-between gap-3">
              <details class="min-w-0 flex-1">
                <summary class="cursor-pointer text-text-primary">{row.undoneAt ? "Undone" : "Added"} · {added.join(", ")}</summary>
                {#if row.artworkPath}
                  <a href={resolveEntityHref(row.kind, row.entityId)} class="mt-2 block w-fit">
                    <img src={assetUrl(row.artworkPath) || undefined} loading="lazy" class="max-h-48 max-w-36 rounded-sm object-contain" alt={"Artwork added for " + row.title} />
                  </a>
                {/if}
                {#if row.description}<p class="mt-2 whitespace-pre-wrap [overflow-wrap:anywhere] text-text-secondary">{row.description}</p>{/if}
                {#if row.classification}<p class="mt-2">Content rating · {row.classification}</p>{/if}
                {#each row.additions ?? [] as field}
                  <p class="mt-2 [overflow-wrap:anywhere]"><span class="text-text-secondary">{field.label}</span> · {field.value}</p>
                {/each}
                {#if row.undoneAt}<p class="mt-2 text-xs text-text-muted">Undone {date(row.undoneAt)}</p>{/if}
              </details>
              {#if !row.undoneAt}<Button variant="secondary" size="sm" onclick={() => undo = row}>Undo</Button>{/if}
            </div>
          {:else}
            <span class="text-xs text-text-muted">No change</span>
          {/if}
        </article>
      {:else}
        <p class="py-6 text-text-secondary">{changesOnly ? "No metadata changes yet." : "No reviews yet."}</p>
      {/each}
    </div>
    {#if offset || view.hasMore}
      <div class="flex justify-between">
        <Button variant="ghost" size="sm" disabled={!offset} onclick={() => offset = Math.max(0, offset - 20)}>Newer</Button>
        <Button variant="ghost" size="sm" disabled={!view.hasMore} onclick={() => offset += view?.reviews.length ?? 0}>Older</Button>
      </div>
    {/if}
  </div>
  {#if undo}
    <ConfirmDialog open title={"Undo metadata for " + undo.title + "?"}
      message="Remove everything added by this match and exclude the item from future automatic fills. Changes to these fields or artwork will prevent undo. Linked people stay in your library."
      confirmLabel="Undo match" onConfirm={revert} onClose={() => undo = null} />
  {/if}
{/if}
