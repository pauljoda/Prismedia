<script lang="ts">
  import { page } from "$app/state";
  import MetadataMonitor from "$lib/components/assistant/MetadataMonitor.svelte";
  import { monitorArtwork } from "$lib/components/assistant/monitor-artwork.svelte";
  import MonitorThumbnail from "$lib/components/assistant/MonitorThumbnail.svelte";
  import { onMount } from "svelte";
  import { ArrowLeft, Check, Radar, Settings2, CircleAlert, Pause, ChevronDown } from "@lucide/svelte";
  import { Button, SearchInput, Select, buttonVariants } from "@prismedia/ui-svelte";
  import { listSeriesOptimizations } from "$lib/api/generated/prismedia";
  import type { SeriesOptimizationView } from "$lib/api/generated/model";
  import { ACQUISITION_STATUS } from "$lib/api/generated/codes";
  import { unwrapGenerated } from "$lib/api/generated-response";
  import EpisodeOptimization from "$lib/components/assistant/EpisodeOptimization.svelte";
  import { useSession } from "$lib/stores/session.svelte";
  import { useAppChrome } from "$lib/stores/app-chrome.svelte";
  import { useNsfw } from "$lib/nsfw/store.svelte";

  const session = useSession();
  const metadata = $derived(page.url.searchParams.get("view") === "metadata");
  const chrome = useAppChrome();
  const nsfw = useNsfw();
  const artwork = monitorArtwork(() => shown.map(item => item.seriesId));
  let plans = $state.raw<SeriesOptimizationView[]>([]);
  let selected = $state<string | null>(null);
  let error = $state(false);
  let generation = 0;
  let loading = $state(true);
  let query = $state("");
  const filters = [
    { label: "All series", matches: (_: SeriesOptimizationView) => true },
    { label: "Needs review", matches: held },
    { label: "In progress", matches: (item: SeriesOptimizationView) => item.preferences?.enabled && !item.caughtUp },
    { label: "Caught up", matches: (item: SeriesOptimizationView) => item.caughtUp },
    { label: "Paused", matches: (item: SeriesOptimizationView) => !item.preferences?.enabled },
    { label: "Recoverable", matches: (item: SeriesOptimizationView) => item.changes.some(change => change.restoreUntil) },
  ];
  let filter = $state(filters[0].label);
  const shown = $derived(plans.filter(item => item.title.toLocaleLowerCase().includes(query.trim().toLocaleLowerCase())
    && filters.find(option => option.label === filter)?.matches(item)));
  const caughtUp = $derived(plans.filter(item => item.caughtUp).length);
  const recoverable = $derived(plans.reduce((count, item) => count + item.changes.filter(change => change.restoreUntil).length, 0));
  const heldCount = $derived(plans.filter(held).length);
  const date = (value: string) => new Date(value).toLocaleString(undefined, { month: "short", day: "numeric", hour: "numeric", minute: "2-digit" });
  function held(item: SeriesOptimizationView) {
    return item.changes.some(change => !change.installedAt && change.status === ACQUISITION_STATUS.manualImportRequired);
  }
  async function refresh() {
    if (!session.isAdmin || metadata) return;
    const ticket = ++generation;
    try {
      const data = unwrapGenerated<SeriesOptimizationView[]>(await listSeriesOptimizations({ showNsfw: nsfw.mode !== "off" }), "Couldn’t read plans.");
      if (ticket === generation) { plans = data; error = false; }
    } catch { if (ticket === generation) error = true; }
    finally { if (ticket === generation) loading = false; }
  }
  $effect(() => chrome.setBreadcrumbs([{ label: "Assistant", href: "/assistant" }, { label: "Monitoring" }]));
  $effect(() => {
    nsfw.mode;
    plans = [];
    loading = true;
    selected = null;
    void refresh();
    return () => { generation++; };
  });
  onMount(() => {
    const interval = setInterval(() => { if (!document.hidden) void refresh(); }, 30000);
    return () => clearInterval(interval);
  });
</script>

<svelte:head><title>Monitoring · Prismedia</title></svelte:head>
<div class="mx-auto flex w-full max-w-5xl flex-col gap-6 pb-14 pt-2 sm:px-4 sm:pt-5">
  <nav aria-label="Assistant navigation" class="flex items-center justify-between">
    <a href="/assistant" class={buttonVariants({ variant: "ghost", size: "sm" })}><ArrowLeft class="size-4" /> Assistant</a>
    {#if session.isAdmin}<a href="/settings/assistant" class={buttonVariants({ variant: "ghost", size: "sm" })}><Settings2 class="size-4" /> AI settings</a>{/if}
  </nav>
  <div class="flex flex-wrap items-center justify-between gap-3">
    <h1 class="font-heading text-xl font-semibold text-text-primary">Monitoring</h1>
    {#if session.isAdmin}
      <nav aria-label="Monitoring views" class="flex gap-1">
        <a href="/assistant/monitoring" aria-current={!metadata ? "page" : undefined}
          class={buttonVariants({ variant: metadata ? "ghost" : "secondary", size: "sm" })}>Series upgrades</a>
        <a href="/assistant/monitoring?view=metadata" aria-current={metadata ? "page" : undefined}
          class={buttonVariants({ variant: metadata ? "secondary" : "ghost", size: "sm" })}>Library metadata</a>
      </nav>
    {/if}
  </div>
  {#if !session.isAdmin}
    <p>Only administrators can review AI monitoring.</p>
  {:else if metadata}
    <MetadataMonitor />
  {:else if loading}
    <p role="status" class="text-sm text-text-secondary">Reading series activity…</p>
  {:else}
    {#if error}<p role="alert">Couldn’t refresh series activity. <Button size="sm" onclick={refresh}>Retry</Button></p>{/if}
    {#if !session.ai?.upgradeReady}
      <p class="border-l-2 border-border-subtle pl-4 text-sm text-text-secondary">Choose a background model with metadata access in <a href="/settings/assistant" class="underline">AI settings</a> to use AI Upgrade on series pages.</p>
    {/if}
    {#if plans.length}
      <dl class="grid grid-cols-2 gap-y-4 border-y border-border-subtle py-5 sm:grid-cols-4">
        {#each ([["Series", plans.length], ["Caught up", caughtUp], ["Needs review", heldCount], ["In trash", recoverable]] as const) as [label, value]}
          <div class="pl-3 sm:pl-5 sm:not-first:border-l sm:not-first:border-border-subtle">
            <dt class="text-xs text-text-secondary">{label}</dt>
            <dd class="mt-1 font-heading text-2xl font-semibold tabular-nums">{value}</dd>
          </div>
        {/each}
      </dl>
      <section aria-label="Monitored series">
        <div class="mb-4 grid gap-2 sm:grid-cols-[minmax(0,1fr)_12rem]">
          <SearchInput bind:value={query} ariaLabel="Filter monitored series" placeholder="Filter monitored series…" />
          <Select ariaLabel="Filter by activity" value={filter} onchange={value => filter = value}
            options={filters.map(({ label }) => ({ value: label, label }))} />
        </div>
        <div class="divide-y divide-border-subtle">
          {#each shown as item (item.seriesId)}
            {@const expanded = selected === item.seriesId}
            {@const attention = held(item)}
            {@const paused = !item.preferences?.enabled}
            {@const Icon = attention ? CircleAlert : paused ? Pause : item.caughtUp ? Check : Radar}
            {@const change = item.changes[0]}
            <div class="min-w-0 py-1">
              <div class="flex min-w-0 items-center gap-3 py-1">
                <MonitorThumbnail card={artwork(item.seriesId)} poster />
                <Button variant="ghost" aria-expanded={expanded}
                  class="grid h-auto min-w-0 flex-1 grid-cols-[minmax(0,1fr)_auto] items-center gap-x-3 gap-y-1 whitespace-normal px-2 py-2 text-left sm:grid-cols-[minmax(0,1fr)_auto_auto]"
                  onclick={() => selected = expanded ? null : item.seriesId}>
                  <span class="grid min-w-0 gap-1 font-normal">
                    <span class="truncate text-sm text-text-primary">{item.title}</span>
                    <span class="text-xs text-text-secondary">
                      {item.preferences?.automatic ? "Automatic" : item.preferences?.targetHeight ? item.preferences.targetHeight + "p target" : "Keep existing copies"}
                      {item.preferences?.requestMissing ? " · Fill gaps" : ""}
                      {#if change} · {item.changes.length} {item.changes.length === 1 ? "change" : "changes"}{/if}
                    </span>
                  </span>
                  <span class="col-start-1 flex items-center gap-1.5 text-xs font-normal text-text-secondary sm:col-start-2" title={item.nextCheck ? "Next " + date(item.nextCheck) : undefined}>
                    <Icon class="size-4" />
                    {attention ? "Needs review" : paused ? "Paused" : item.running ? "Checking" : item.caughtUp ? "Caught up" : "Monitoring"}
                  </span>
                  <ChevronDown class={`col-start-2 row-span-2 row-start-1 size-4 text-text-muted transition-transform sm:col-start-3 sm:row-span-1 ${expanded ? "rotate-180" : ""}`} />
                </Button>
              </div>
              {#if expanded}
                <div class="mb-4 mt-1"><EpisodeOptimization seriesId={item.seriesId} dashboard canManage={session.ai?.upgradeReady === true} /></div>
              {/if}
            </div>
          {:else}
            <p class="py-10 text-center text-sm text-text-secondary">No monitored series match this filter.</p>
          {/each}
        </div>
      </section>
    {:else if !error}
      <section class="grid justify-items-center gap-3 border-t border-border-subtle py-16 text-center">
        <h2 class="font-heading text-lg font-medium">No series to review yet</h2>
        <p class="max-w-sm text-sm leading-relaxed text-text-secondary">Open a series and choose AI Upgrade, or <a class="underline" href="/assistant">ask Assistant</a> to improve it. Your first review will appear here.</p>
      </section>
    {/if}
  {/if}
</div>
