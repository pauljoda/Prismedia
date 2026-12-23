<script lang="ts">
  import { onMount } from "svelte";
  import { ChevronDown } from "@lucide/svelte";
  import { Badge, Button, Checkbox, SearchInput, Toggle } from "@prismedia/ui-svelte";
  import SettingsRow from "$lib/components/settings/SettingsRow.svelte";
  import CheckNow from "./CheckNow.svelte";
  import { checkMetadataMonitor, configureMetadataMonitor, getMetadataMonitor, undoMetadataReview } from "$lib/api/generated/prismedia";
  import type { MetadataCoverage, MetadataMonitorView, MetadataReview } from "$lib/api/generated/model";
  import { assetUrl } from "$lib/api/orval-fetch";
  import { unwrapGenerated } from "$lib/api/generated-response";
  import { resolveEntityHref } from "$lib/entities/entity-codes";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import { useSession } from "$lib/stores/session.svelte";
  import MetadataVideoEvidence from "./MetadataVideoEvidence.svelte";
  import MetadataDecision from "./MetadataDecision.svelte";
  import ConfirmDialog from "$lib/components/entities/ConfirmDialog.svelte";

  let { settings = false, visionLabel = null, frameLabel = null }: { settings?: boolean; visionLabel?: string | null; frameLabel?: string | null } = $props();
  const session = useSession();
  const nsfw = useNsfw();
  let view = $state.raw<MetadataMonitorView | null>(null);
  let changesOnly = $state(false);
  let pendingOnly = $state(false);
  let expanded = $state<string | null>(null);
  let query = $state("");
  let search = $state("");
  let notice = $state("");
  let loading = $state(false);
  let previousMode: string | undefined;
  let offset = $state(0);
  let includeNsfw = $state(false);
  const fields = [
    { key: "dates", label: "Release and air dates", help: "Keep the precision supplied by the plugin." },
    { key: "credits", label: "Cast and crew", help: "Link existing people by unique name when credits are empty." },
    { key: "episodeIds", label: "Episode IDs", help: "Require matching season and episode numbers. Keep titles and numbering." },
    { key: "genres", label: "Genres and tags", help: "Link unique existing tags when the list is empty." },
    { key: "studios", label: "Studios", help: "Link one existing studio with a matching name." },
    { key: "artwork", label: "Posters and covers", help: "Compare up to three images for shape, resolution and contrast." },
    { key: "collections", label: "Suggest collections", help: "Review matches to your private manual collections before adding anything." },
  ] as const satisfies readonly { key: keyof MetadataCoverage; label: string; help: string }[];
  let coverage = $state<MetadataCoverage>({});
  const changed = $derived(view && (view.includeNsfw !== includeNsfw
    || !!coverage.frames !== !!view.coverage?.frames
    || !!coverage.vision !== !!view.coverage?.vision
    || fields.some(field => !!coverage[field.key] !== !!view?.coverage?.[field.key])));
  const selected = $derived(["descriptions", "content ratings", ...fields.filter(field => field.key !== "collections" && coverage[field.key])
    .map(field => field.label.toLowerCase())].join(", "));
  const missingVision = $derived((!!coverage.vision && !visionLabel) || (!!coverage.frames && !frameLabel));
  const frameDisclosure = $derived(coverage.frames
    ? "Vision (" + frameLabel + ") will receive up to five stills per uncertain video in one additional call. Stills can include faces and burned-in subtitles. Observations and timestamps are saved in activity. " : "");
  const visionDisclosure = $derived(coverage.vision
    ? "Vision (" + visionLabel + ") will receive title details and up to three plugin thumbnails in one additional call per artwork check. Uncertain images go to review. " : "");
  let approve = $state(false);
  let customize = $state(false);
  let undo = $state.raw<MetadataReview | null>(null);
  let error = $state(false);
  let busy = $state(false);
  let ticket = 0;
  const date = (value: string) => new Date(value).toLocaleString(undefined, { dateStyle: "medium", timeStyle: "short" });

  async function refresh() {
    const current = ++ticket;
    loading = true;
    try {
      const result = unwrapGenerated<MetadataMonitorView>(await getMetadataMonitor({
        showNsfw: nsfw.mode !== "off", offset, changesOnly, pendingOnly, search: search || undefined,
      }), "Couldn’t load metadata monitoring.");
      if (current === ticket) {
        if (offset && !result.reviews.length) { offset = Math.max(0, offset - 20); return; }
        view = result;
        coverage = { ...result.coverage };
        includeNsfw = result.includeNsfw && session.allowNsfw;
        error = false;
      }
    } catch {
      if (current === ticket) error = true;
    } finally {
      if (current === ticket) loading = false;
    }
  }

  function filter(pending: boolean, changes: boolean) {
    pendingOnly = pending;
    changesOnly = changes;
    offset = 0;
    notice = "";
  }

  async function finish(message: string) {
    expanded = null;
    notice = message;
    await refresh();
  }

  $effect(() => {
    const term = query.trim().slice(0, 180);
    const timer = setTimeout(() => { search = term; offset = 0; }, 250);
    return () => clearTimeout(timer);
  });
  $effect(() => {
    if (nsfw.mode !== previousMode) {
      previousMode = nsfw.mode;
      view = null;
      notice = "";
    }
    expanded = null;
    undo = null;
    void refresh();
    return () => { ticket++; };
  });
  onMount(() => {
    if (settings) return;
    const timer = setInterval(() => {
      if (!document.hidden && !offset && !undo && !expanded && !loading) void refresh();
    }, 30000);
    return () => clearInterval(timer);
  });

  async function checkNow() {
    unwrapGenerated(await checkMetadataMonitor({ showNsfw: nsfw.mode !== "off" }), "Couldn’t queue the check.", [204]);
    await refresh();
    return "Check queued after scans and Identify jobs.";
  }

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

{#snippet checkAction()}
  {#if view?.enabled && session.ai?.upgradeReady}
    <CheckNow schedule={checkNow} disabled={busy || loading || (settings && !!changed) || Number(view.calls) >= Number(view.dailyLimit)}
      failure="Couldn’t queue a check. Check the monitoring account, current activity and daily limit." />
  {/if}
{/snippet}

{#if error}
  <p class={["text-sm text-error-text", settings && "py-4"]} role="alert">Couldn’t update metadata monitoring. <Button size="sm" variant="secondary" onclick={refresh}>Retry</Button></p>
{:else if !view}
  <p class={["text-sm text-text-secondary", settings && "py-4"]} role="status">Reading metadata activity…</p>
{:else if settings}
  <SettingsRow id="metadata-monitor" label="Fill missing library metadata" for="fill-metadata" descriptionId="fill-metadata-help"
    description="After Identify, the Background model checks plugin matches and adds missing descriptions and content ratings. Series with a verified provider ID and matching title can be marked organized. Works with Auto Identify off.">
    {#snippet badge()}
      {#if view?.enabled && view.includeNsfw}<Badge>Includes adult content</Badge>{/if}
    {/snippet}
    <Toggle id="fill-metadata" ariaLabel="Fill missing library metadata" ariaDescribedby="fill-metadata-help" checked={view.enabled}
      disabled={busy || ((!session.ai?.upgradeReady || missingVision) && !view.enabled)}
      onchange={enabled => { if (enabled) approve = true; else void configure(false); }} />
    {#snippet detail()}
      <div class="flex flex-col gap-3 text-sm">
        {#if !session.ai?.upgradeReady}
          <p class="text-xs text-text-secondary">Choose a Background model with “Titles and descriptions” access first.</p>
        {:else}
          <div class="flex flex-wrap items-center gap-x-3 gap-y-2">
            <Button variant="ghost" size="sm" class="-ml-2" aria-expanded={customize} aria-controls="metadata-coverage"
              onclick={() => (customize = !customize)}>
              <ChevronDown class={["size-4 transition-transform duration-fast", customize && "rotate-180"]} />Fields and Vision
            </Button>
            <span class="min-w-0 flex-1 text-xs text-text-muted [overflow-wrap:anywhere]">Fills {selected}{coverage.frames || coverage.vision ? " · Vision checks on" : ""}{view?.enabled && changed ? " · Unsaved changes" : ""}</span>
          </div>
          {#if customize}
            <div id="metadata-coverage" class="flex flex-col gap-4 rounded-sm border border-border-subtle bg-surface-1 p-3 sm:p-4">
              <div class="flex items-start gap-2">
                <Checkbox id="check-frames" aria-describedby="frame-help" class="mt-1 shrink-0"
                  checked={!!coverage.frames} disabled={busy || (!frameLabel && !coverage.frames)} onchange={value => coverage.frames = value} />
                <div class="min-w-0">
                  <label class="cursor-pointer" for="check-frames">Identify uncertain videos with Vision</label>
                  <p id="frame-help" class="mt-0.5 max-w-prose text-xs leading-relaxed text-text-secondary [overflow-wrap:anywhere]">
                    {#if frameLabel}
                      {frameLabel} receives up to five stills to read title cards, credits and scene details. Check the timestamps in activity.
                    {:else}
                      Choose a <a class="underline underline-offset-4" href="#assistant-models">Vision model</a> and allow “Titles and descriptions” and “Video frames” in <a class="underline underline-offset-4" href="#assistant-connections">Connections</a>.
                      {#if coverage.frames}Frame checks are unavailable until then.{/if}
                    {/if}
                  </p>
                </div>
              </div>
              <fieldset disabled={busy} class="grid gap-x-6 gap-y-3 border-t border-border-subtle pt-4 sm:grid-cols-2">
                <legend class="sr-only">Optional fields and suggestions</legend>
                {#each fields as field}
                  <div class="flex items-start gap-2">
                    <Checkbox id={"fill-" + field.key} aria-describedby={"help-" + field.key} class="mt-1 shrink-0"
                      checked={!!coverage[field.key]} onchange={value => {
                        coverage[field.key] = value;
                        if (field.key === "artwork" && !value) coverage.vision = false;
                      }} />
                    <div>
                      <label class="cursor-pointer" for={"fill-" + field.key}>{field.label}</label>
                      <p id={"help-" + field.key} class="mt-0.5 text-xs leading-relaxed text-text-secondary">{field.help}</p>
                      {#if field.key === "artwork" && coverage.artwork}
                        <div class="mt-2 flex items-start gap-2">
                          <Checkbox id="check-artwork" aria-describedby="vision-help" class="mt-1 shrink-0"
                            checked={!!coverage.vision} disabled={!visionLabel && !coverage.vision} onchange={value => coverage.vision = value} />
                          <div class="min-w-0">
                            <label class="cursor-pointer" for="check-artwork">Check artwork with Vision</label>
                            <p id="vision-help" class="mt-0.5 text-xs leading-relaxed text-text-secondary [overflow-wrap:anywhere]">
                              {#if visionLabel}
                                {visionLabel} checks titles, editions, logos and cropping before automatic fills. Review uncertain images yourself.
                              {:else}
                                Choose a <a class="underline underline-offset-4" href="#assistant-models">Vision model</a> and allow “Titles and descriptions” and “Artwork thumbnails” in <a class="underline underline-offset-4" href="#assistant-connections">Connections</a>.
                                {#if coverage.vision}Until then, artwork goes to review.{/if}
                              {/if}
                            </p>
                          </div>
                        </div>
                      {/if}
                    </div>
                  </div>
                {/each}
              </fieldset>
              {#if session.allowNsfw}
                <label class="flex items-center gap-2 border-t border-border-subtle pt-4"><Checkbox checked={includeNsfw} onchange={value => includeNsfw = value} />Include adult content</label>
              {/if}
              {#if view?.enabled && changed}
                <div class="flex flex-wrap gap-2">
                  <Button size="sm" disabled={busy || missingVision} onclick={() => approve = true}>Review changes</Button>
                  <Button size="sm" variant="ghost" disabled={busy} onclick={refresh}>Cancel</Button>
                </div>
              {/if}
            </div>
          {/if}
        {/if}
        <div class="flex flex-wrap justify-between gap-2 text-xs text-text-secondary">
          <span class="tabular-nums text-mono-sm">{view?.enabled ? view.status : "Off"}</span>
          {@render checkAction()}
          <a href="/assistant/monitoring?view=metadata" class="underline underline-offset-4">Review activity and undo</a>
        </div>
      </div>
    {/snippet}
  </SettingsRow>
  {#if approve}
    <ConfirmDialog open title={view.enabled ? "Update library monitoring?" : "Fill missing metadata across the library?"}
      message={`Automatically fill missing ${selected} on strong Identify matches. ${coverage.collections ? "Private collection suggestions always require your approval. " : ""}${coverage.artwork ? "Image hosts will receive artwork requests. " : ""}${frameDisclosure}${visionDisclosure}Your model may receive titles, candidate descriptions, media details and permitted dialogue excerpts. Up to ${view.dailyLimit} model calls per UTC day. Provider charges may apply. ${includeNsfw ? "Adult content is included." : "Adult content is excluded."} Review and undo matches in Monitoring.`}
      confirmLabel={view.enabled ? "Save changes" : "Enable monitoring"} onConfirm={() => configure(true)} onClose={() => approve = false} />
  {/if}
{:else}
  <div class="grid min-w-0 gap-4 text-sm">
    <div class="flex flex-wrap items-center justify-between gap-2">
      <span>{view.enabled ? view.status : "Metadata monitoring is off."}</span>
      {@render checkAction()}
      <a href="/settings/assistant#metadata-monitor" class="underline underline-offset-4">Manage in settings</a>
    </div>
    <div class="flex flex-wrap items-center justify-between gap-3">
      <div class="flex flex-wrap gap-1" role="group" aria-label="Metadata activity">
        <Button size="sm" variant={!pendingOnly && !changesOnly ? "secondary" : "ghost"} aria-pressed={!pendingOnly && !changesOnly}
          onclick={() => filter(false, false)}>All activity</Button>
        <Button size="sm" variant={pendingOnly ? "secondary" : "ghost"} aria-pressed={pendingOnly}
          onclick={() => filter(true, false)}>Needs review · {view.pendingCount ?? 0}</Button>
        <Button size="sm" variant={changesOnly ? "secondary" : "ghost"} aria-pressed={changesOnly}
          onclick={() => filter(false, true)}>Changes</Button>
      </div>
      <SearchInput bind:value={query} ariaLabel="Search metadata activity" placeholder="Title or provider…" class="w-full sm:max-w-64" />
    </div>
    <div class="flex flex-wrap items-center justify-between gap-2 text-xs text-text-secondary">
      <span role="status">{notice || (loading ? "Updating…" : "")}</span>
      <span class="tabular-nums">{view.calls} / {view.dailyLimit} model calls today · UTC</span>
    </div>
    <div class="divide-y divide-border-subtle border-y border-border-subtle" aria-busy={loading}>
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
          {#if row.frameCheck}
            <MetadataVideoEvidence {row} check={row.frameCheck} />
          {/if}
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
            <MetadataDecision {row} enabled={view.enabled && !!session.ai?.upgradeReady && (!row.isCollection || !!view.coverage?.collections)
              && (!row.options?.some(option => option.artworkThumbnail) || !!view.coverage?.artwork)}
              showNsfw={nsfw.mode !== "off"} expanded={expanded === row.id}
              toggle={() => expanded = expanded === row.id ? null : row.id} {finish} />
          {/if}
        </article>
      {:else}
        <p class="py-6 text-text-secondary">{search ? "No matching activity." : pendingOnly ? "Nothing needs review." : changesOnly ? "No metadata changes yet." : "No reviews yet."}</p>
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
      message={undo.isCollection ? "Remove this item from the collection if its membership is unchanged. Other items stay in place."
        : "Remove everything added by this match and exclude the item from future automatic fills. Changes to these fields or artwork will prevent undo. Linked people, studios and tags stay in your library."}
      confirmLabel="Undo match" onConfirm={revert} onClose={() => undo = null} />
  {/if}
{/if}
