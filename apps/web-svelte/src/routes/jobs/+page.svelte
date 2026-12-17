<script lang="ts">
  import { onDestroy, onMount } from "svelte";
  import { goto } from "$app/navigation";
  import { page } from "$app/state";
  import { Activity, AlertTriangle, Ban, ChartColumn, CircleCheck, Eye, GitBranch, List, Loader2, RefreshCw, X } from "@lucide/svelte";
  import { Alert, Button, StatusLed, Tabs, cn } from "@prismedia/ui-svelte";
  import {
    cancelJobGraph,
    cancelJobRun,
    clearJobFailures,
    createJob,
    fetchJobActivity,
    fetchJobGraph,
    fetchJobGraphs,
    fetchJobs,
    fetchWorkerHealth,
  } from "$lib/api/jobs";
  import type { JobActivityBucket, JobGraphDetailResponse, JobGraphSummary, JobQueueCountDto, JobRun } from "$lib/api/generated/model";
  import { JOB_RUN_STATUS } from "$lib/api/generated/codes";
  import { fetchSettingsValues } from "$lib/api/settings";
  import { settingKeys, valuesToLibrarySettings } from "$lib/settings/app-settings";
  import type { JobsDashboard } from "$lib/jobs/models";
  import { buildJobsDashboard, groupJobGraphsByActivity, jobLabelForType, type ScheduleInfo } from "$lib/jobs/jobs-dashboard";
  import { jobRunMoment } from "$lib/jobs/job-activity";
  import { JOB_LANE_SECTIONS, SCAN_JOB_TYPES, buildJobLanes, isQuietLane, totalLaneCounts } from "$lib/jobs/job-lanes";
  import ConfirmDialog from "$lib/components/entities/ConfirmDialog.svelte";
  import JobRunList from "$lib/components/jobs/JobRunList.svelte";
  import { canCancelRun, type PresentedJobRun } from "$lib/jobs/job-run-presentation";
  import { jobNotices } from "$lib/jobs/job-notices.svelte";
  import { catalogJob } from "$lib/jobs/run-catalog";
  import { formatRelativeTime, groupFailedJobs, maintenanceJobLogRedacted } from "$lib/jobs/helpers";
  import { describeWorkerHealth, type WorkerHealthBadge } from "$lib/jobs/worker-health";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import { dismissedErrors } from "$lib/stores/dismissed-errors.svelte";
  import StatePlaceholder from "$lib/components/StatePlaceholder.svelte";
  import ManagePageHeader from "$lib/components/manage/ManagePageHeader.svelte";
  import FailedJobCard from "$lib/components/jobs/FailedJobCard.svelte";
  import GraphLaneCard from "$lib/components/jobs/GraphLaneCard.svelte";
  import JobCommandBar from "$lib/components/jobs/JobCommandBar.svelte";
  import JobLaneRow from "$lib/components/jobs/JobLaneRow.svelte";
  import QuietLaneList from "$lib/components/jobs/QuietLaneList.svelte";

  const POLL_MS = 5_000;
  /** Failure groups listed before the rest fold behind a button. */
  const FAILURE_PREVIEW = 4;
  const nsfw = useNsfw();
  const notices = jobNotices();
  const views = { runs: "runs", graphs: "workflows", errors: "failures", activity: "activity" } as const;
  let view = $state<string>(views.runs);
  const selectedId = $derived(page.url.searchParams.get("runId"));
  let confirmation = $state.raw<{
    title: string;
    message: string;
    confirmLabel: string;
    danger?: boolean;
    onConfirm: () => Promise<void>;
  } | null>(null);
  let loadVersion = 0;
  let graphVersion = 0;
  let polling = false;

  let runs = $state.raw<JobRun[]>([]);
  let counts = $state.raw<JobQueueCountDto[]>([]);
  let activity = $state.raw<JobActivityBucket[]>([]);
  let graphs = $state.raw<JobGraphSummary[]>([]);
  let graphDetails = $state.raw<Record<string, JobGraphDetailResponse>>({});
  let dashboard = $state.raw<JobsDashboard | null>(null);
  let scheduleInfo = $state<ScheduleInfo | undefined>(undefined);
  let workerHealth = $state<WorkerHealthBadge>(describeWorkerHealth(null));
  let loading = $state(true);
  /** Only a refresh the user asked for spins; background polling stays still. */
  let refreshing = $state(false);
  let now = $state(Date.now());
  let expandedGraphId = $state<string | null>(null);
  let loadingGraphId = $state<string | null>(null);
  let cancellingGraphId = $state<string | null>(null);
  let runningJobType = $state<string | null>(null);
  let clearingFailures = $state(false);
  let error = $state<string | null>(null);
  let loadError = $state<string | null>(null);
  let message = $state<string | null>(null);
  let pollTimer: ReturnType<typeof setInterval> | null = null;
  let lastNsfwMode = $state(nsfw.mode);
  let showAllFailures = $state(false);

  const graphGroups = $derived(groupJobGraphsByActivity(graphs));
  const liveGraphs = $derived([...graphGroups.active, ...graphGroups.waiting]);
  const shownGraphs = $derived([...liveGraphs, ...graphGroups.recent]);
  const waitingCount = $derived(graphGroups.waiting.length);
  const lanes = $derived(buildJobLanes(runs, counts, activity, now));
  const totals = $derived(totalLaneCounts(lanes));
  const sections = $derived(
    JOB_LANE_SECTIONS.map((section) => {
      const sectionLanes = lanes.filter((lane) => lane.section === section.id);
      return {
        ...section,
        total: sectionLanes.length,
        live: sectionLanes.filter((lane) => !isQuietLane(lane)),
        quiet: sectionLanes.filter(isQuietLane),
      };
    }).filter((section) => section.total > 0),
  );
  // Suppression fingerprints are persisted locally. Never derive one from a hidden log.
  const failedGroups = $derived(groupFailedJobs((dashboard?.failedJobs ?? []).map(job =>
    maintenanceJobLogRedacted(job, nsfw.mode) ? { ...job, error: "Details are hidden." } : job)));
  const visibleFailedGroups = $derived(
    failedGroups.filter((group) => !dismissedErrors.isDismissed(group.fingerprint)),
  );
  const shownFailedGroups = $derived(
    showAllFailures ? visibleFailedGroups : visibleFailedGroups.slice(0, FAILURE_PREVIEW),
  );
  /** The most recent finished scan of any kind among the retained runs, when there is one. */
  const lastScanAt = $derived.by(() => {
    let latest: string | null = null;
    for (const candidate of runs) {
      if (!SCAN_JOB_TYPES.has(candidate.type) || candidate.status !== JOB_RUN_STATUS.completed) continue;
      const moment = jobRunMoment(candidate);
      if (!latest || Date.parse(moment) > Date.parse(latest)) latest = moment;
    }
    return latest;
  });
  const compact = new Intl.NumberFormat(undefined, { notation: "compact", maximumFractionDigits: 1 });

  $effect(() => {
    if (selectedId) view = views.runs;
  });

  function selectRun(id: string | null) {
    view = views.runs;
    const url = new URL(page.url);
    if (id) url.searchParams.set("runId", id);
    else url.searchParams.delete("runId");
    void goto(url.pathname + url.search, { replaceState: true, keepFocus: true, noScroll: !id });
  }

  function chooseView(value: string) {
    if (selectedId && value !== views.runs) selectRun(null);
    view = value;
  }

  $effect(() => {
    if (nsfw.mode === lastNsfwMode) return;
    lastNsfwMode = nsfw.mode;
    graphVersion++;
    graphDetails = {};
    expandedGraphId = loadingGraphId = null;
    runs = [];
    graphs = [];
    counts = [];
    activity = [];
    confirmation = null;
    dashboard = null;
    error = loadError = message = null;
    loading = true;
    void loadDashboard();
  });

  async function refreshNow() {
    refreshing = true;
    await Promise.all([loadDashboard(), loadWorkerHealth()]);
    refreshing = false;
  }

  async function loadDashboard() {
    const version = ++loadVersion;
    polling = true;
    const hideNsfw = nsfw.mode === "off";
    try {
      const [jobResponse, graphResponse, activityResponse] = await Promise.allSettled([
        fetchJobs(hideNsfw),
        fetchJobGraphs(hideNsfw),
        fetchJobActivity(hideNsfw),
      ]);
      if (version !== loadVersion || hideNsfw !== (nsfw.mode === "off")) return;
      const missing = [];
      if (jobResponse.status === "fulfilled") {
        runs = jobResponse.value.items;
        counts = jobResponse.value.counts;
        dashboard = buildJobsDashboard(runs, scheduleInfo, counts);
        notices?.observe(jobResponse.value, hideNsfw);
      } else {
        notices?.reportFailure(hideNsfw);
        missing.push("job runs");
      }
      if (graphResponse.status === "fulfilled") graphs = graphResponse.value.items;
      else missing.push("workflows");
      if (activityResponse.status === "fulfilled") {
        activity = activityResponse.value.buckets;
        now = Date.parse(activityResponse.value.now) || Date.now();
      } else {
        now = Date.now();
        missing.push("hourly activity");
      }
      loadError = missing.length ? `Couldn’t refresh ${missing.join(", ")}. Retrying automatically.` : null;
      if (expandedGraphId && view === views.graphs && !loadingGraphId) void loadGraph(expandedGraphId);
    } finally {
      if (version === loadVersion) {
        loading = false;
        polling = false;
      }
    }
  }

  async function loadSchedule() {
    try {
      const config = await fetchSettingsValues([settingKeys.scanAutoScanEnabled, settingKeys.scanIntervalMinutes]);
      const settings = valuesToLibrarySettings(config.values);
      scheduleInfo = { enabled: settings.autoScanEnabled, intervalMinutes: settings.scanIntervalMinutes };
    } catch {
      // The schedule is informational; job state remains authoritative.
    }
  }

  async function loadWorkerHealth() {
    try {
      workerHealth = describeWorkerHealth(await fetchWorkerHealth());
    } catch {
      workerHealth = describeWorkerHealth({ status: "offline", workerId: null, lastSeenAt: null, staleAfterSeconds: 45 });
    }
  }

  onMount(() => {
    dismissedErrors.init();
    void loadSchedule();
    void loadWorkerHealth();
    void loadDashboard();
    pollTimer = setInterval(() => {
      if (!polling) void loadDashboard();
      void loadWorkerHealth();
    }, POLL_MS);
  });

  onDestroy(() => {
    loadVersion++;
    graphVersion++;
    if (pollTimer) clearInterval(pollTimer);
  });

  function requestRun(jobType: string) {
    const entry = catalogJob(jobType);
    if (!entry) return;
    confirmation = {
      title: `Start ${jobLabelForType(jobType)}?`,
      message: `${entry.description} This starts new work across the configured libraries.`,
      confirmLabel: "Run job",
      onConfirm: async () => {
        runningJobType = jobType;
        try {
          await createJob(jobType);
          message = `Queued ${jobLabelForType(jobType)}`;
          error = null;
          await loadDashboard();
        } finally { runningJobType = null; }
      },
    };
  }

  async function loadGraph(id: string) {
    const version = ++graphVersion;
    const hidden = nsfw.mode === "off";
    loadingGraphId = id;
    try {
      const detail = await fetchJobGraph(id, hidden);
      if (version !== graphVersion || hidden !== (nsfw.mode === "off")) return;
      graphDetails = { ...graphDetails, [id]: detail };
    } catch {
      if (version === graphVersion) error = "Couldn’t refresh the workflow details.";
    } finally {
      if (version === graphVersion) loadingGraphId = null;
    }
  }

  function handleToggleGraph(graph: JobGraphSummary) {
    if (expandedGraphId === graph.id) {
      expandedGraphId = null;
      return;
    }
    expandedGraphId = graph.id;
    void loadGraph(graph.id);
  }

  function requestCancelRun(job: PresentedJobRun) {
    confirmation = {
      title: "Cancel this job?",
      message: `Stop ${job.heading}${job.heading === job.label ? "" : ` (${job.label})`}. Cancelling a single job may interrupt dependent work. Completed changes stay in place.`,
      confirmLabel: "Cancel job",
      danger: true,
      onConfirm: async () => {
        const live = runs.find(run => run.id === job.run.id);
        const result = live && canCancelRun(live) ? await cancelJobRun(live.id) : null;
        message = result?.cancelled ? "Job cancelled" : "This job is no longer active.";
        error = null;
        await loadDashboard();
      },
    };
  }

  function requestCancelGraph(graph: JobGraphSummary) {
    confirmation = {
      title: "Cancel this workflow?",
      message: `Stop all active jobs and pending steps in “${graph.displayName}”. This also cancels any linked acquisition.`,
      confirmLabel: "Cancel workflow",
      danger: true,
      onConfirm: async () => {
        cancellingGraphId = graph.id;
        try {
          const result = await cancelJobGraph(graph.id);
          message = result.cancelled ? "Workflow cancelled" : "Workflow already finished";
          error = null;
          await loadDashboard();
        } finally { cancellingGraphId = null; }
      },
    };
  }

  function requestClearFailures() {
    confirmation = {
      title: "Clear all failures?",
      message: "This marks every failed job on the server as cancelled and replaces its error message. It includes failures outside this view. No jobs will restart.",
      confirmLabel: "Clear failures",
      danger: true,
      onConfirm: async () => {
        clearingFailures = true;
        try {
          const result = await clearJobFailures();
          dismissedErrors.clearAll();
          message = `Cleared ${result.cleared} failed job${result.cleared === 1 ? "" : "s"}`;
          error = null;
          await loadDashboard();
        } finally { clearingFailures = false; }
      },
    };
  }
</script>

<svelte:head>
  <title>Jobs · Prismedia</title>
</svelte:head>

<div class="jobs flex min-w-0 flex-col gap-4">
  <ManagePageHeader icon={Activity} title="Jobs" class="gap-3 pb-4">
    {#snippet actions()}
      <Button variant="secondary" size="icon-sm" aria-label="Refresh jobs" title="Refresh jobs" onclick={refreshNow} disabled={refreshing}>
        <RefreshCw class={cn(refreshing && "animate-spin motion-reduce:animate-none")} />
      </Button>
      <JobCommandBar onRun={requestRun} pendingType={runningJobType} />
    {/snippet}
    {#snippet status()}
      <span class={cn("flex items-center gap-2 text-xs text-text-secondary", workerHealth.status === "offline" && "text-error-text")} title={workerHealth.tooltip}>
        <StatusLed status={workerHealth.led} size="sm" />{workerHealth.label}
      </span>
      {#if !loading}
        <span class="flex flex-wrap items-center gap-x-4 gap-y-1 text-xs text-text-muted">
          {#if lastScanAt}<span>Last scan {formatRelativeTime(lastScanAt)}</span>{/if}
          {#if scheduleInfo?.enabled}<span>Every {scheduleInfo.intervalMinutes} min</span>{/if}
          {#if waitingCount > 0}<span class="text-warning-text">{waitingCount} {waitingCount === 1 ? "workflow" : "workflows"} waiting</span>{/if}
        </span>
      {/if}
    {/snippet}
  </ManagePageHeader>

  {#if loadError}
    <Alert.Root variant="destructive"><AlertTriangle /><Alert.Description>{loadError}</Alert.Description></Alert.Root>
  {/if}
  {#if error || message}
    <Alert.Root variant={error ? "destructive" : "default"} role={error ? "alert" : "status"}>
      <Alert.Description>{error ?? message}</Alert.Description>
      <Alert.Action><Button variant="ghost" size="icon-sm" aria-label="Dismiss message" onclick={() => { error = message = null; }}><X /></Button></Alert.Action>
    </Alert.Root>
  {/if}

  {#if loading}
    <StatePlaceholder icon={Activity} title="Loading jobs" busy />
  {:else}
    <Tabs.Root value={view} onValueChange={chooseView} class="min-w-0 gap-4">
      <Tabs.List variant="line" aria-label="Jobs views">
        <Tabs.Trigger value={views.runs}><List />Recent runs</Tabs.Trigger>
        <Tabs.Trigger value={views.graphs}><GitBranch />Workflows{#if liveGraphs.length}<span class="font-mono text-xs">{liveGraphs.length}</span>{/if}</Tabs.Trigger>
        <Tabs.Trigger value={views.errors}><AlertTriangle />Failures{#if visibleFailedGroups.length}<span class="font-mono text-xs text-error-text">{visibleFailedGroups.length}</span>{/if}</Tabs.Trigger>
        <Tabs.Trigger value={views.activity}><ChartColumn />Activity</Tabs.Trigger>
      </Tabs.List>
      <Tabs.Content value={views.runs} class="min-w-0">
        {#if !dashboard && loadError}
          <StatePlaceholder icon={AlertTriangle} title="Job runs unavailable">
            <Button variant="secondary" size="sm" disabled={refreshing} onclick={refreshNow}>Try again</Button>
          </StatePlaceholder>
        {:else}
          <JobRunList {runs} {selectedId} {now} nsfwMode={nsfw.mode}
            onSelect={selectRun} onCancel={requestCancelRun} onRun={requestRun} />
        {/if}
      </Tabs.Content>

      <Tabs.Content value={views.graphs} class="min-w-0">
        {#if shownGraphs.length}
          <div class="flex flex-col gap-2">
            {#each shownGraphs as graph, index (graph.id)}
              {#if index === liveGraphs.length}
                <h2 class="py-2 font-heading text-base font-semibold">Recent workflows</h2>
              {/if}
              <GraphLaneCard
                {graph}
                nsfwMode={nsfw.mode}
                detail={graphDetails[graph.id]}
                expanded={expandedGraphId === graph.id}
                loadingDetail={loadingGraphId === graph.id && !graphDetails[graph.id]}
                cancelling={cancellingGraphId === graph.id}
                onToggle={handleToggleGraph}
                onCancel={requestCancelGraph}
              />
            {/each}
          </div>
        {:else}
          <StatePlaceholder icon={GitBranch} title="No recent workflows" />
        {/if}
      </Tabs.Content>

      <Tabs.Content value={views.errors} class="min-w-0">
        <section class="flex flex-col gap-2" aria-labelledby="jobs-failures">
          <div class="flex flex-wrap items-center justify-between gap-3">
            <h2 id="jobs-failures" class="font-heading text-base font-semibold text-text-primary">
              Failures <span class="ml-1 font-mono text-caption font-normal text-error-text">{visibleFailedGroups.length}</span>
            </h2>
            <div class="flex flex-wrap items-center gap-2">
              {#if dismissedErrors.count}
                <Button variant="secondary" size="sm" onclick={() => dismissedErrors.clearAll()}><Eye />Restore suppressed</Button>
              {/if}
              <Button variant="ghost" size="sm" disabled={clearingFailures || totals.failed === 0} onclick={requestClearFailures}>
                {#if clearingFailures}<Loader2 class="animate-spin" aria-hidden="true" />{:else}<Ban aria-hidden="true" />{/if}
                Clear failures
              </Button>
            </div>
          </div>
          {#if !shownFailedGroups.length}
            <StatePlaceholder icon={CircleCheck} title="No visible recent failures" />
          {/if}
          <div class="flex flex-col gap-2">
            {#each shownFailedGroups as group (group.fingerprint)}
              <FailedJobCard
                job={group.representative}
                nsfwMode={nsfw.mode}
                occurrenceCount={group.count}
                fingerprint={group.fingerprint}
                onDismiss={(fingerprint) => dismissedErrors.dismiss(fingerprint)}
                onInspect={selectRun}
              />
            {/each}
          </div>
          {#if visibleFailedGroups.length > FAILURE_PREVIEW}
            <div>
              <Button variant="ghost" size="sm" onclick={() => (showAllFailures = !showAllFailures)}>
                {showAllFailures ? "Show fewer" : `Show ${visibleFailedGroups.length - FAILURE_PREVIEW} more`}
              </Button>
            </div>
          {/if}
        </section>
      </Tabs.Content>
      <Tabs.Content value={views.activity} class="flex min-w-0 flex-col gap-4">
        {#if lanes.length === 0}
          <StatePlaceholder icon={Activity} title="No background work" />
        {:else}
          <div class="flex flex-wrap items-center gap-x-4 gap-y-2 text-caption text-text-muted">
            <span class="mr-auto flex flex-wrap gap-x-3 gap-y-1">
              <span>{totals.running} running</span><span>{totals.queued} queued</span>
              <span>{compact.format(totals.failed)} failed</span><span>{compact.format(totals.completed)} completed</span>
            </span>
            <span class="font-mono text-[0.68rem] text-text-disabled">24h · per hour</span>
            <ul class="flex flex-wrap gap-x-4 gap-y-1">
              <li class="flex items-center gap-1.5">
                <span class="h-2.5 w-1.5 rounded-[1px] bg-[color-mix(in_oklab,var(--color-text-muted)_62%,transparent)]"></span>
                Runs
              </li>
              <li class="flex items-center gap-1.5">
                <span class="h-2.5 w-1.5 rounded-[1px] bg-[var(--color-text-primary)]"></span>
                Running
              </li>
              <li class="flex items-center gap-1.5">
                <span class="h-2.5 w-1.5 rounded-[1px] bg-[var(--color-error)]"></span>
                Failed
              </li>
            </ul>
          </div>

          {#each sections as section (section.id)}
            <section class="flex flex-col gap-2" aria-labelledby="lane-section-{section.id}">
              <h2 id="lane-section-{section.id}" class="font-heading text-base font-semibold text-text-primary">
                {section.title}
                <span class="ml-1 font-mono text-caption font-normal text-text-muted">{section.total}</span>
              </h2>
              <div class="flex flex-col gap-2">
                {#each section.live as lane (lane.type)}
                  <JobLaneRow {lane} nsfwMode={nsfw.mode} onInspect={selectRun} />
                {/each}
                {#if section.quiet.length > 0}
                  <QuietLaneList lanes={section.quiet} />
                {/if}
              </div>
            </section>
          {/each}
        {/if}
      </Tabs.Content>
    </Tabs.Root>
  {/if}
</div>

{#if confirmation}
  <ConfirmDialog open {...confirmation} onClose={() => confirmation = null} />
{/if}

<style>
  .jobs { container-type: inline-size; }
  @container (max-width: 38rem) {
    .jobs :global([data-slot="tabs-list"]) {
      display: grid;
      grid-template-columns: repeat(2, minmax(0, 1fr));
      gap: 0;
      padding: 0;
    }
    .jobs :global([data-slot="tabs-trigger"]) {
      gap: 0.375rem;
      padding-inline: 0.25rem;
      min-height: 2.625rem;
      font-size: 0.8125rem;
    }
  }
</style>
