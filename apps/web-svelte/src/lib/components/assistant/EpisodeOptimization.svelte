<script lang="ts">
  import { onMount } from "svelte";
  import { ArrowUpRight, CircleCheck, History, Pause, Radar, RotateCcw, Settings2 } from "@lucide/svelte";
  import { Button, Checkbox, Meter, Panel, Select, Tabs, buttonVariants } from "@prismedia/ui-svelte";
  import type { EpisodeUpgradeView, SeriesOptimizationRequest, SeriesOptimizationView } from "$lib/api/generated/model";
  import { configureSeriesOptimization, getSeriesOptimization, restoreEpisodeUpgrade } from "$lib/api/generated/prismedia";
  import { unwrapGenerated } from "$lib/api/generated-response";
  import { ENTITY_KIND, resolveEntityHref } from "$lib/entities/entity-codes";
  import { numberValue } from "$lib/utils/format";
  import { episodeCode } from "$lib/entities/episode-playback";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import ConfirmDialog from "$lib/components/entities/ConfirmDialog.svelte";
  import { TextField } from "$lib/components/forms";

  let { seriesId, dashboard = false, onchange }: { seriesId: string; dashboard?: boolean; onchange?: () => void } = $props();
  const nsfw = useNsfw();
  const showNsfw = $derived(nsfw.mode !== "off");
  let view = $state.raw<SeriesOptimizationView | null>(null);
  let tab = $state("review");
  let editing = $state(false);
  let confirm = $state<SeriesOptimizationRequest | null>(null);
  let restore = $state<EpisodeUpgradeView | null>(null);
  let missing = $state(true);
  let resolution = $state("");
  let required = $state("");
  let excluded = $state("");
  let tips = $state("");
  let error = $state("");
  let limit = $state(12);
  let request = 0;
  const current = $derived(view?.preferences);
  const latest = $derived(view?.history[0]);
  const report = $derived(view?.history.find(entry => entry.report)?.report);
  const target = $derived(resolution ? Number(resolution) : null);
  const time = (date: string) => new Date(date).toLocaleString(undefined, { dateStyle: "medium", timeStyle: "short" });

  async function refresh() {
    const run = ++request;
    try {
      const result = unwrapGenerated<SeriesOptimizationView>(await getSeriesOptimization(seriesId, { showNsfw }), "Couldn’t read the series plan.");
      if (run === request) { view = result; error = ""; }
    } catch { if (run === request) error = "Couldn’t read the series plan. Check your access and retry."; }
  }
  $effect(() => {
    seriesId;
    showNsfw;
    view = null;
    editing = false;
    confirm = null;
    restore = null;
    void refresh();
    return () => { request++; };
  });
  onMount(() => {
    const timer = setInterval(() => { if (!document.hidden) void refresh(); }, 30000);
    return () => clearInterval(timer);
  });
  function edit() {
    missing = current?.requestMissing ?? true;
    resolution = current?.targetHeight?.toString() ?? "";
    required = current?.requireReleaseText ?? "";
    excluded = current?.excludeReleaseText ?? "";
    tips = current?.tips ?? "";
    editing = true;
  }
  function approve() {
    confirm = { enabled: true, requestMissing: missing, targetHeight: target, showNsfw,
      requireReleaseText: target ? required.trim() || null : null, excludeReleaseText: target ? excluded.trim() || null : null,
      tips: target ? tips.trim() || null : null };
  }
  async function save() {
    if (!confirm) return;
    unwrapGenerated(await configureSeriesOptimization(seriesId, confirm), "The plan could not be saved. Refresh and try again.", [204]);
    editing = false;
    confirm = null;
    await refresh();
    onchange?.();
  }
  async function revert() {
    if (!restore) return;
    unwrapGenerated(await restoreEpisodeUpgrade(seriesId, restore.id, { showNsfw }),
      "Couldn’t verify both copies and exclusive ownership. Check Downloads and the current source.", [204]);
    restore = null;
    await refresh();
    onchange?.();
  }
</script>

{#if error}
  <div role="alert" class="text-sm text-error-text">{error} <Button variant="ghost" size="sm" onclick={refresh}>Retry</Button></div>
{:else if view}
  <Panel class="flex min-w-0 flex-col gap-5 p-4 sm:p-5">
    <header class="flex flex-wrap items-center gap-3">
      {#if view.caughtUp}<CircleCheck class="size-5" />{:else}<Radar class="size-5" />{/if}
      <div class="min-w-0 flex-1">
        <h2 class="font-heading font-semibold text-text-primary">{dashboard ? view.title : "Optimize episodes"}</h2>
        <p class="text-xs text-text-muted" aria-live="polite">
          {view.running ? "Checking episodes" : !current ? "Not monitored" : !current.enabled ? "Paused" : view.caughtUp ? "Caught up · Waiting for new episodes" : "Monitoring"}
          {#if view.nextCheck && !view.running} · Next check {time(view.nextCheck)}{/if}
        </p>
      </div>
      {#if dashboard}
        <a class={buttonVariants({ variant: "ghost", size: "sm" })} href={resolveEntityHref(ENTITY_KIND.videoSeries, seriesId)}>Series <ArrowUpRight class="size-4" /></a>
      {:else}
        <a class={buttonVariants({ variant: "ghost", size: "sm" })} href="/assistant/monitoring">All series <ArrowUpRight class="size-4" /></a>
      {/if}
      {#if current?.enabled && !editing}
        <Button variant="ghost" size="sm" onclick={() => { if (current) confirm = { ...current, enabled: false }; }}><Pause class="size-4" /> Pause</Button>
      {/if}
      {#if !editing}
        <Button size="sm" variant="secondary" onclick={edit}><Settings2 class="size-4" />{!current ? "Set up" : current.enabled ? "Edit plan" : "Resume"}</Button>
      {/if}
    </header>

    {#if editing}
      <div class="grid gap-4 border-t border-border-subtle pt-4 text-sm">
        <h3 class="font-heading font-semibold">What should I look after?</h3>
        <label class="flex items-center gap-2"><Checkbox checked={missing} onchange={value => missing = value} />Request missing, aired episodes already marked wanted</label>
        <div class="grid gap-2 sm:grid-cols-[1fr_15rem] sm:items-center">
          <span>Automatically replace episodes below</span>
          <Select ariaLabel="Upgrade target" value={resolution} onchange={value => resolution = value}
            options={[{ value: "", label: "No replacements" }, ...[720, 1080, 2160].map(value => ({ value: String(value), label: value + "p" }))]} />
        </div>
        {#if target}
          <div class="grid gap-3 sm:grid-cols-2">
            <TextField label="Require this release text" placeholder="Optional, e.g. Dual Audio" value={required} onChange={v => required = v} />
            <TextField label="Avoid this release text" placeholder="Optional, e.g. Upscale" value={excluded} onChange={v => excluded = v} />
          </div>
          <TextField label="Anything important about this show?" placeholder="Prefer the original framing and broadcast cut" value={tips} onChange={v => tips = v}
            helper="Tips guide the model’s choice. Only release text filters and file checks are enforced." />
          <p class="text-text-secondary">The <a class="underline" href="/settings/assistant">background model</a> needs metadata access. It receives titles, numbering, stream details, tips and up to five qualifying releases. Provider charges may apply.</p>
        {/if}
        <p class="text-text-muted">Regular seasons only. One acquisition per pass. When the goal is met, searches stop until new episodes appear in the catalog.</p>
        {#if required.length > 80 || excluded.length > 80 || tips.length > 600}
          <p role="alert" class="text-error-text">Keep release filters under 81 characters and tips under 601.</p>
        {/if}
        <div class="flex justify-end gap-2">
          <Button variant="ghost" onclick={() => editing = false}>Cancel</Button>
          <Button disabled={(!missing && !target) || required.length > 80 || excluded.length > 80 || tips.length > 600} onclick={approve}>Review plan</Button>
        </div>
      </div>
    {:else if !current}
      <p class="max-w-prose text-sm text-text-secondary">Choose which gaps to fill and the quality to aim for. The worker can keep looking over several days, then go quiet when the series is caught up.</p>
    {:else}
      <p class="text-sm text-text-secondary">{current.requestMissing ? "Fill wanted gaps" : "Existing copies only"} · {current.targetHeight ? "Upgrade to " + current.targetHeight + "p or better" : "Keep existing files"}</p>
    {/if}

    {#if !editing && (current || view.changes.length)}
      <Tabs.Root bind:value={tab}>
        <Tabs.List variant="line" class="max-w-full justify-start overflow-x-auto" aria-label="Monitoring details">
          <Tabs.Trigger value="review">Review</Tabs.Trigger>
          <Tabs.Trigger value="changes">Changes & trash ({view.changes.length})</Tabs.Trigger>
          <Tabs.Trigger value="history">Activity</Tabs.Trigger>
        </Tabs.List>
        <Tabs.Content value="review" class="grid gap-3 pt-3 text-sm">
          {#if latest}<p>{latest.description}</p>{/if}
          {#if report}
            <p class="font-mono text-xs text-text-muted">{report.attached} of {report.total} attached · {report.findings.length} outstanding</p>
            {#if Number(report.total)}<Meter value={100 * Number(report.attached) / Number(report.total)} label="Episodes with an attached source" />{/if}
            {#if report.searchNote}<p>{report.searchNote}</p>{/if}
            {#if report.model}<p class="text-text-secondary">{report.model} · {report.summary ?? "No selection"}</p>{/if}
            {#each report.leads as lead, index}
              <p class="break-all text-xs text-text-muted">{index + 1}. {lead.title} · {lead.indexer}</p>
            {/each}
            {#each report.findings.slice(0, limit) as item (item.episodeId)}
              <div class="flex flex-wrap items-baseline gap-x-3 gap-y-1 border-t border-border-subtle pt-3">
                <span class="font-mono text-xs text-text-muted">{episodeCode(numberValue(item.season), numberValue(item.episode))}</span>
                <a class="font-medium hover:underline" href={resolveEntityHref(ENTITY_KIND.videoEpisode, item.episodeId)}>{item.title}</a>
                {#if item.source}<span class="text-xs text-text-muted">{item.source}</span>{/if}
                <span class="ml-auto text-xs text-text-secondary">{item.reasons.join(" · ")}</span>
              </div>
            {/each}
            {#if report.findings.length > limit}<Button variant="ghost" size="sm" onclick={() => limit += 24}>Show more episodes</Button>{/if}
          {/if}
        </Tabs.Content>
        <Tabs.Content value="changes" class="grid gap-3 pt-3 text-sm">
          <p class="text-text-muted">Originals stay in episode trash for 30 days. Restoring one excludes it from future automatic upgrades.</p>
          {#each view.changes as item (item.id)}
            <div class="flex flex-wrap items-center gap-3 border-t border-border-subtle pt-3">
              <div class="min-w-0 flex-1">
                <a class="font-medium hover:underline" href={resolveEntityHref(ENTITY_KIND.videoEpisode, item.episodeId)}>{item.title}</a>
                <p class="break-all text-xs text-text-secondary">{item.previousQuality ? item.previousQuality + " → " : ""}{item.release}</p>
                <p class="mt-1 text-xs text-text-muted">{item.restoredAt ? "Restored " + time(item.restoredAt) : item.restoreUntil ? "Installed · Restore by " + time(item.restoreUntil) : item.installedAt ? "Recovery expired" : item.status ?? "Awaiting transfer"}</p>
              </div>
              {#if item.restoreUntil}<Button size="sm" variant="secondary" onclick={() => restore = item}><RotateCcw class="size-4" /> Restore</Button>{/if}
            </div>
          {:else}<p>No episode replacements yet.</p>{/each}
        </Tabs.Content>
        <Tabs.Content value="history" class="grid gap-3 pt-3 text-sm">
          {#each view.history as event (event.id)}
            <div class="flex items-start gap-3"><History class="mt-0.5 size-4 shrink-0 text-text-muted" /><div>{event.description}<p class="text-xs text-text-muted">{time(event.at)}</p></div></div>
          {/each}
        </Tabs.Content>
      </Tabs.Root>
    {/if}
  </Panel>
  {#if confirm}
    <ConfirmDialog open title={confirm.enabled ? "Approve monitoring for " + view.title + "?" : "Pause " + view.title + "?"}
      message={confirm.enabled ? [
        confirm.requestMissing ? "Start downloads for eligible wanted gaps." : "Leave missing episodes alone.",
        confirm.targetHeight ? `Search configured indexers and automatically download and replace below-target files at ${confirm.targetHeight}p or better without further approval. Originals are recoverable for 30 days.` : "Keep existing copies.",
        confirm.requireReleaseText && "Require " + confirm.requireReleaseText, confirm.excludeReleaseText && "Avoid " + confirm.excludeReleaseText,
        confirm.tips, "Keep checking until caught up and wake for new catalog episodes."
      ].filter(Boolean).join(" ") : "Stop new searches and automatic installations. Existing downloads stay in Downloads."}
      confirmLabel={confirm.enabled ? "Approve and start" : "Pause monitoring"} onConfirm={save} onClose={() => confirm = null} />
  {/if}
  {#if restore}
    <ConfirmDialog open title={"Restore " + restore.title + "?"} message="Replace the current file with the verified original. This episode will be excluded from automatic upgrades."
      confirmLabel="Restore original" onConfirm={revert} onClose={() => restore = null} />
  {/if}
{:else}
  <p class="text-sm text-text-muted" role="status">Reading the series plan…</p>
{/if}
