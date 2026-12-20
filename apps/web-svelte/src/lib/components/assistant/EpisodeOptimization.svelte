<script lang="ts">
  import { onMount } from "svelte";
  import { ArrowUpRight, CircleCheck, History, Pause, Sparkles, Settings2 } from "@lucide/svelte";
  import { Button, Checkbox, Meter, Panel, Select, Tabs, buttonVariants } from "@prismedia/ui-svelte";
  import type { SeriesOptimizationRequest, SeriesOptimizationView } from "$lib/api/generated/model";
  import { configureSeriesOptimization, getSeriesOptimization } from "$lib/api/generated/prismedia";
  import { unwrapGenerated } from "$lib/api/generated-response";
  import { ENTITY_KIND, resolveEntityHref } from "$lib/entities/entity-codes";
  import { numberValue } from "$lib/utils/format";
  import { episodeCode } from "$lib/entities/episode-playback";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import ConfirmDialog from "$lib/components/entities/ConfirmDialog.svelte";
  import UpgradeChanges from "./UpgradeChanges.svelte";
  import { upgradeTabId } from "$lib/assistant/upgrade-tab";
  import { TextField, TextAreaField } from "$lib/components/forms";

  let { seriesId, dashboard = false, canManage = true }: { seriesId: string; dashboard?: boolean; canManage?: boolean } = $props();
  const nsfw = useNsfw();
  const showNsfw = $derived(nsfw.mode !== "off");
  let view = $state.raw<SeriesOptimizationView | null>(null);
  let tab = $state("review");
  let editing = $state(false);
  const setup = $derived(!dashboard && (editing || (view && !view.preferences)));
  let confirm = $state<SeriesOptimizationRequest | null>(null);
  let missing = $state(false);
  let resolution = $state("1080");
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
  const requestLimit = 2000;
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
    tips = required = excluded = "";
    missing = false;
    resolution = "1080";
    editing = false;
    confirm = null;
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
  }
</script>

{#if error}
  <div role="alert" class="text-sm text-error-text">{error} <Button variant="ghost" size="sm" onclick={refresh}>Retry</Button></div>
{:else if view}
  <Panel class="flex min-w-0 flex-col gap-5 p-4 sm:p-5">
    <header class="flex flex-wrap items-center gap-3">
      {#if view.caughtUp}<CircleCheck class="size-5" />{:else}<Sparkles class="size-5" />{/if}
      <div class="min-w-0 flex-1">
        <h2 class="font-heading font-semibold text-text-primary">{dashboard ? "Plan details" : "AI Upgrade"}</h2>
        <p class="text-xs text-text-muted" aria-live="polite">
          {view.running ? "Checking episodes" : !current ? "Set a goal for this series" : !current.enabled ? "Paused" : view.caughtUp ? "Caught up · Waiting for new episodes" : "Watching for upgrades"}
          {#if view.nextCheck && !view.running} · Next check {time(view.nextCheck)}{/if}
        </p>
      </div>
      {#if dashboard}
        <a class={buttonVariants({ variant: "ghost", size: "sm" })} href={resolveEntityHref(ENTITY_KIND.videoSeries, seriesId) + (canManage ? "?tab=" + upgradeTabId : "")}>{canManage ? "Manage on series" : "View series"} <ArrowUpRight class="size-4" /></a>
      {:else}
        <a class={buttonVariants({ variant: "ghost", size: "sm" })} href="/assistant/monitoring">All series <ArrowUpRight class="size-4" /></a>
      {/if}
      {#if !dashboard && current?.enabled && !editing}
        <Button variant="ghost" size="sm" onclick={() => { if (current) confirm = { ...current, enabled: false }; }}><Pause class="size-4" /> Pause</Button>
      {/if}
      {#if !dashboard && current && !editing}
        <Button size="sm" variant="secondary" onclick={edit}><Settings2 class="size-4" />{current.enabled ? "Edit plan" : "Resume"}</Button>
      {/if}
    </header>

    {#if setup}
      <div class="grid gap-5 border-t border-border-subtle pt-4 text-sm">
        <div class="grid gap-2">
          <TextAreaField label="What would you like improved?" rows={4} value={tips} onChange={v => tips = v}
            placeholder="Prefer the original broadcast cut with English dialogue. Keep the early seasons in 4:3 and avoid watermarks or upscales."
            helper="Optional. The background model reads your request each time it compares releases. Existing acquisition rules and local file checks still apply." />
          <div class="flex flex-wrap items-center gap-2">
            {#each [
              ["Original framing", "Preserve the original framing for each season. Avoid cropped releases."],
              ["English audio", "Prefer English dialogue over subtitles alone."],
              ["Real detail", "Skip upscales and heavily smoothed transfers. Prefer a natural image."]
            ] as suggestion}
              <Button variant="outline" size="sm" disabled={tips.includes(suggestion[1])}
                onclick={() => tips = [tips.trim(), suggestion[1]].filter(Boolean).join("\n\n")}>{suggestion[0]}</Button>
            {/each}
            <span class="ml-auto font-mono text-xs text-text-muted">{tips.length}/{requestLimit}</span>
          </div>
        </div>
        <div class="grid gap-3">
          <div class="grid gap-2 sm:grid-cols-[1fr_14rem] sm:items-center">
            <div>
              <h3 class="font-medium">When should upgrades stop?</h3>
              <p class="mt-1 text-xs text-text-muted">Only episodes below this target are eligible.</p>
            </div>
            <Select ariaLabel="Upgrade target" value={resolution} onchange={value => resolution = value}
              options={[...[720, 1080, 2160].map(value => ({ value: String(value), label: value + "p or better" })), { value: "", label: "Keep existing files" }]} />
          </div>
          <label class="flex items-center gap-2"><Checkbox checked={missing} onchange={value => missing = value} />Also request missing, aired episodes marked wanted</label>
          {#if target}
            <details class="rounded-md border border-border-subtle px-3 py-2.5">
              <summary class="cursor-pointer text-text-secondary">Release title filters{required || excluded ? " · Active" : " · Optional"}</summary>
              <div class="mt-3 grid gap-3 sm:grid-cols-2">
                <TextField label="Must include" placeholder="e.g. Dual Audio" value={required} onChange={v => required = v} />
                <TextField label="Must exclude" placeholder="e.g. Upscale" value={excluded} onChange={v => excluded = v} />
              </div>
            </details>
            <p class="text-xs leading-relaxed text-text-secondary">Your request guides selection. It cannot guarantee language or cut. The <a class="underline" href="/settings/assistant">background model</a> receives your prompt and release metadata. Video and audio checks stay local. Provider charges may apply.</p>
          {:else if tips.trim()}
            <p role="alert" class="text-text-secondary">Choose an upgrade target to use your prompt. Missing requests follow acquisition rules alone.</p>
          {/if}
        </div>
        <div class="flex flex-wrap items-center justify-end gap-2 border-t border-border-subtle pt-4">
          <p class="mr-auto max-w-sm text-xs text-text-muted">Regular seasons only. Searches stop when caught up and resume for new catalog episodes.</p>
          {#if editing}<Button variant="ghost" onclick={() => editing = false}>Cancel</Button>{/if}
          <Button disabled={(!missing && !target) || (!target && !!tips.trim()) || (!!target && (required.length > 80 || excluded.length > 80)) || tips.length > requestLimit} onclick={approve}>Review plan</Button>
        </div>
        {#if tips.length > requestLimit || (target && (required.length > 80 || excluded.length > 80))}
          <p role="alert" class="text-error-text">Use up to {requestLimit} characters for your request and 80 per release filter.</p>
        {/if}
      </div>
    {:else if current}
      <div class="grid gap-2 text-sm text-text-secondary">
        <p>{current.requestMissing ? "Fill wanted gaps" : "Existing copies only"} · {current.targetHeight ? "Upgrade to " + current.targetHeight + "p or better" : "Keep existing files"}</p>
        {#if current.tips}<blockquote class="whitespace-pre-wrap break-words border-l-2 border-border-subtle pl-3 text-text-primary">{current.tips}</blockquote>{/if}
        {#if current.requireReleaseText || current.excludeReleaseText}
          <p class="text-xs">Required text · {current.requireReleaseText || "Any"} &nbsp; Excluded · {current.excludeReleaseText || "None"}</p>
        {/if}
      </div>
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
          <p class="text-text-muted">Originals stay in episode trash for 30 days. {dashboard ? (canManage ? "Restore individual originals from the series AI Upgrade tab." : "Restore originals in Assistant settings.") : "Restoring one excludes it from future automatic upgrades."}</p>
          <UpgradeChanges {seriesId} changes={view.changes} onrestore={dashboard ? undefined : refresh} />
        </Tabs.Content>
        <Tabs.Content value="history" class="grid gap-3 pt-3 text-sm">
          {#each view.history as event (event.id)}
            <div class="flex items-start gap-3"><History class="mt-0.5 size-4 shrink-0 text-text-muted" /><div>{event.description}<p class="text-xs text-text-muted">{time(event.at)}</p></div></div>
          {/each}
        </Tabs.Content>
      </Tabs.Root>
    {/if}
  </Panel>
  {#if confirm && !dashboard}
    <ConfirmDialog open title={confirm.enabled ? "Approve AI Upgrade for " + view.title + "?" : "Pause " + view.title + "?"}
      message={confirm.enabled ? [
        confirm.requestMissing ? "Start downloads for eligible wanted gaps." : "Leave missing episodes alone.",
        confirm.targetHeight ? `Search configured indexers and automatically download and replace below-target files at ${confirm.targetHeight}p or better without further approval. Originals are recoverable for 30 days.` : "Keep existing copies.",
        confirm.requireReleaseText && "Require " + confirm.requireReleaseText, confirm.excludeReleaseText && "Avoid " + confirm.excludeReleaseText,
        confirm.tips && "Your request: " + confirm.tips, "Keep checking until caught up and wake for new catalog episodes."
      ].filter(Boolean).join("\n\n") : "Stop new searches and automatic installations. Existing downloads stay in Downloads."}
      confirmLabel={confirm.enabled ? "Approve and start" : "Pause AI Upgrade"} onConfirm={save} onClose={() => confirm = null} />
  {/if}
{:else}
  <p class="text-sm text-text-muted" role="status">Reading the series plan…</p>
{/if}
