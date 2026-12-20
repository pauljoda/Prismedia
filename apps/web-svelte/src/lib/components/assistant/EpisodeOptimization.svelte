<script lang="ts">
  import { onMount } from "svelte";
  import { History } from "@lucide/svelte";
  import { Button, Checkbox, Meter, Panel, Select, Tabs, buttonVariants } from "@prismedia/ui-svelte";
  import SeriesAssessmentList from "./SeriesAssessmentList.svelte";
  import type { SeriesAssessment, SeriesOptimizationRequest, SeriesOptimizationView } from "$lib/api/generated/model";
  import { assessSeriesUpgrade, configureSeriesOptimization, getSeriesOptimization } from "$lib/api/generated/prismedia";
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
  let includeLowBitrate = $state(false);
  let preview = $state.raw<SeriesAssessment | null>(null);
  let failed = $state(false);
  let revision = $state(0);
  let checking = $state(false);
  let expanded = $state(false);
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
  const previewTarget = $derived(setup ? target : numberValue(current?.targetHeight));
  const previewMissing = $derived(setup ? missing : !!current?.requestMissing);
  const previewLow = $derived(setup ? includeLowBitrate : !!current?.includeLowBitrate);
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
    checking = expanded = false;
    tips = required = excluded = "";
    missing = false;
    includeLowBitrate = false;
    resolution = "1080";
    editing = false;
    confirm = null;
    void refresh();
    return () => { request++; };
  });
  $effect(() => {
    revision;
    preview = null;
    failed = false;
    if (!setup && !checking) return;
    const controller = new AbortController();
    const params = { showNsfw, requestMissing: previewMissing, targetHeight: previewTarget ?? undefined,
      includeLowBitrate: !!previewTarget && previewLow };
    void assessSeriesUpgrade(seriesId, params, { signal: controller.signal }).then(result => {
      if (!controller.signal.aborted) preview = unwrapGenerated<SeriesAssessment>(result, "Couldn’t assess this series.");
    }).catch(() => { if (!controller.signal.aborted) failed = true; });
    return () => controller.abort();
  });
  onMount(() => {
    const timer = setInterval(() => { if (!document.hidden) void refresh(); }, 30000);
    return () => clearInterval(timer);
  });
  function edit() {
    checking = false;
    missing = current?.requestMissing ?? false;
    includeLowBitrate = current?.includeLowBitrate ?? false;
    resolution = current?.targetHeight?.toString() ?? "";
    required = current?.requireReleaseText ?? "";
    excluded = current?.excludeReleaseText ?? "";
    tips = current?.tips ?? "";
    editing = true;
  }
  function approve() {
    if (!preview) return;
    confirm = { enabled: true, requestMissing: missing, targetHeight: target, showNsfw, includeLowBitrate: !!target && includeLowBitrate,
      requireReleaseText: target ? required.trim() || null : null, excludeReleaseText: target ? excluded.trim() || null : null,
      tips: target ? tips.trim() || null : null };
  }
  async function save() {
    if (!confirm) return;
    unwrapGenerated(await configureSeriesOptimization(seriesId, confirm), "The plan could not be saved. Refresh and try again.", [204]);
    checking = expanded = false;
    editing = false;
    confirm = null;
    await refresh();
  }
</script>

{#snippet assessment()}
  {#if preview}
    <SeriesAssessmentList assessment={preview} bind:expanded refresh={() => revision++} />
    <p class="mt-2 text-sm text-text-secondary" role="status">{preview.recommendation}</p>
  {:else if failed}
    <p role="alert">Couldn’t assess the episodes. <Button variant="ghost" size="sm" onclick={() => revision++}>Retry</Button></p>
  {:else}
    <p role="status" class="text-text-secondary">Checking local episode records…</p>
  {/if}
{/snippet}

{#if error}
  <div role="alert" class="text-sm text-error-text">{error} <Button variant="ghost" size="sm" onclick={refresh}>Retry</Button></div>
{:else if view}
  <Panel class="flex min-w-0 flex-col gap-5 p-4 sm:p-5">
    {#if !setup}
      <div class="flex flex-wrap items-center gap-2">
        <span class="mr-auto text-sm text-text-secondary" aria-live="polite">
          {view.running ? "Checking episodes" : !current?.enabled ? "Paused" : view.caughtUp ? "Caught up · Waiting for new episodes" : "Watching for upgrades"}
          {#if view.nextCheck && !view.running} · Next check {time(view.nextCheck)}{/if}
        </span>
        {#if dashboard}
          <a class={buttonVariants({ variant: "ghost", size: "sm" })} href={resolveEntityHref(ENTITY_KIND.videoSeries, seriesId) + (canManage ? "?tab=" + upgradeTabId : "")}>{canManage ? "Manage on series" : "View series"}</a>
        {:else if current}
          <a class={buttonVariants({ variant: "ghost", size: "sm" })} href="/assistant/monitoring">All series</a>
          {#if current.enabled}
            <Button variant="ghost" size="sm" onclick={() => { if (current) confirm = { ...current, enabled: false }; }}>Pause</Button>
          {/if}
          <Button size="sm" variant="secondary" onclick={edit}>{current.enabled ? "Edit plan" : "Resume"}</Button>
        {/if}
      </div>
    {/if}

    {#if setup}
      <div class="grid min-w-0 gap-5 text-sm">
        <div class="border-b border-border-subtle pb-4">
          {@render assessment()}
        </div>
        <div class="grid gap-2">
          <TextAreaField label="What would you like improved?" rows={4} value={tips} onChange={v => tips = v}
            placeholder="Prefer the original broadcast cut with English dialogue. Keep the early seasons in 4:3 and avoid watermarks or upscales."
            helper="Optional. The model uses these instructions when comparing releases." />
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
              <span class="font-medium">Upgrade target</span>
            </div>
            <Select ariaLabel="Upgrade target" value={resolution} onchange={value => { resolution = value; includeLowBitrate = false; }}
              options={[...[720, 1080, 2160].map(value => ({ value: String(value), label: value + "p or better" })), { value: "", label: "Keep existing files" }]} />
          </div>
          {#if target}
            <label class="flex items-start gap-2"><Checkbox checked={includeLowBitrate} onchange={value => includeLowBitrate = value} />
              <span>Also check unusually low-bitrate copies at {target}p
                <span class="mt-1 block text-xs leading-relaxed text-text-muted">Compared with similar episodes in the same season. Replacements must pass local picture and sound checks.</span>
              </span>
            </label>
          {/if}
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
          <a class="mr-auto text-sm text-text-secondary hover:underline" href="/assistant/monitoring">All series</a>
          {#if editing}<Button variant="ghost" onclick={() => editing = false}>Cancel</Button>{/if}
          <Button disabled={!preview || (!missing && !target) || (!target && !!tips.trim()) || (!!target && (required.length > 80 || excluded.length > 80)) || tips.length > requestLimit} onclick={approve}>Review plan</Button>
        </div>
        {#if tips.length > requestLimit || (target && (required.length > 80 || excluded.length > 80))}
          <p role="alert" class="text-error-text">Use up to {requestLimit} characters for your request and 80 per release filter.</p>
        {/if}
      </div>
    {:else if current}
      <div class="grid gap-2 text-sm text-text-secondary">
        <p>{current.requestMissing ? "Fill wanted gaps" : "Existing copies only"} · {current.targetHeight ? "Upgrade to " + current.targetHeight + "p or better" : "Keep existing files"}</p>
        {#if current.includeLowBitrate}<p>Includes unusually low-bitrate copies at {current.targetHeight}p</p>{/if}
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
          <div class="flex flex-wrap items-center justify-between gap-2">
            {#if latest}<p>{latest.description}</p>{/if}
            {#if current}
              <Button size="sm" variant="secondary" onclick={() => { checking = !checking; expanded = checking; }}>
                {checking ? "Show last review" : "Assess series"}
              </Button>
            {/if}
          </div>
          {#if checking}
            {@render assessment()}
          {:else if report}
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
        preview && `Current estimate · ${preview.episodes.filter(row => row.episode.canSearch).length} upgrade searches · ${preview.episodes.filter(row => row.episode.canRequest).length} missing requests. Regular seasons only.`,
        confirm.requestMissing ? "Start downloads for eligible wanted gaps." : "Leave missing episodes alone.",
        confirm.targetHeight ? `Search configured indexers and automatically download and replace below-target files at ${confirm.targetHeight}p or better without further approval. Originals are recoverable for 30 days.` : "Keep existing copies.",
        confirm.includeLowBitrate && `Also allow automatic downloads and replacements for unusually low-bitrate copies already at ${confirm.targetHeight}p, including future episodes.`,
        confirm.requireReleaseText && "Require " + confirm.requireReleaseText, confirm.excludeReleaseText && "Avoid " + confirm.excludeReleaseText,
        confirm.tips && "Your request: " + confirm.tips, "Keep checking until caught up and wake for new catalog episodes."
      ].filter(Boolean).join("\n\n") : "Stop new searches and automatic installations. Existing downloads stay in Downloads."}
      confirmLabel={confirm.enabled ? "Approve and start" : "Pause AI Upgrade"} onConfirm={save} onClose={() => confirm = null} />
  {/if}
{:else}
  <p class="text-sm text-text-muted" role="status">Reading the series plan…</p>
{/if}
