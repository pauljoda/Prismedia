<script lang="ts">
  import { Activity, ArrowUpRight, ChevronRight, Clock3, RotateCw, SearchX, Square, X } from "@lucide/svelte";
  import { Badge, Button, ChoiceGroup, Meter, SearchInput, Select, buttonVariants, cn } from "@prismedia/ui-svelte";
  import { JOB_RUN_STATUS } from "$lib/api/generated/codes";
  import type { JobRun } from "$lib/api/generated/model";
  import { entityKindIcon } from "$lib/entities/entity-kind-icons";
  import { entityAccentForKind } from "$lib/entities/entity-accent";
  import { formatStamp, getQueueIcon } from "$lib/jobs/helpers";
  import { jobRunMoment } from "$lib/jobs/job-activity";
  import { canCancelRun, jobRunDuration, matchingJobRuns, presentJobRun, runStatusLabels, type PresentedJobRun } from "$lib/jobs/job-run-presentation";
  import { formatRelativeTime } from "$lib/utils/format";
  import StatePlaceholder from "$lib/components/StatePlaceholder.svelte";

  let { runs, selectedId, nsfwMode, now, onSelect, onCancel, onRun }: {
    runs: JobRun[];
    selectedId: string | null;
    nsfwMode: string;
    now: number;
    onSelect: (id: string | null) => void;
    onCancel: (job: PresentedJobRun) => void;
    onRun: (type: string) => void;
  } = $props();

  const batchSize = 30;
  let limit = $state(batchSize);
  let query = $state("");
  let status = $state("all");
  const rows = $derived(runs.map(run => presentJobRun(run, nsfwMode)));
  const selected = $derived(rows.find(row => row.run.id === selectedId));
  const matching = $derived(matchingJobRuns(rows, query));
  const options = $derived([
    { value: "all", label: "All", count: matching.length },
    ...Object.entries(runStatusLabels).map(([value, label]) => ({
      value, label, count: matching.filter(row => row.run.status === value).length,
    })).filter(option => option.value !== JOB_RUN_STATUS.cancelled || option.count > 0 || status === option.value),
  ]);
  const filtered = $derived(status === "all" ? matching : matching.filter(row => row.run.status === status));
  const shown = $derived(filtered.slice(0, limit));
</script>

{#snippet marker(row: PresentedJobRun)}
  {@const Icon = row.target ? entityKindIcon(row.target) : getQueueIcon(row.queue)}
  <span class="marker grid size-9 shrink-0 place-items-center rounded-sm border border-border-subtle bg-surface-2 text-text-secondary"
    style:color={row.target ? entityAccentForKind(row.target).primary : undefined}>
    <Icon class="size-4" aria-hidden="true" />
  </span>
{/snippet}

{#snippet state(row: PresentedJobRun)}
  <Badge variant={row.run.status === JOB_RUN_STATUS.failed ? "error" :
    row.run.status === JOB_RUN_STATUS.running ? "accent" : "default"}>{row.status}</Badge>
{/snippet}

{#snippet progress(row: PresentedJobRun)}
  <span class="flex min-w-0 items-center gap-2">
    <Meter value={row.progress} class="min-w-0 flex-1" />
    <span class="font-mono text-xs tabular-nums text-text-secondary">{row.progress}%</span>
  </span>
{/snippet}

<section class="runs flex min-w-0 flex-col gap-3" aria-label="Recent job runs">
  {#if selected}
    {@const job = selected}
    {@const run = job.run}
    <article class="flex min-w-0 flex-col gap-3 rounded-md border border-border-accent bg-surface-1 p-4" aria-label="Selected job">
      <div class="flex items-start gap-3">
        {@render marker(job)}
        <div class="min-w-0 flex-1">
          <div class="flex flex-wrap items-center gap-2">
            <h2 class="min-w-0 font-heading text-base font-semibold [overflow-wrap:anywhere]">{job.heading}</h2>
            {@render state(job)}
          </div>
          <p class="mt-1 text-xs leading-relaxed text-text-muted [overflow-wrap:anywhere]">
            {job.heading === job.label ? job.description : job.label}
          </p>
        </div>
        <Button variant="ghost" size="icon-sm" aria-label="Close job details" onclick={() => onSelect(null)}><X /></Button>
      </div>
      {#if job.message}
        <p class={cn("whitespace-pre-wrap rounded-sm bg-surface-2 px-3 py-2 text-sm [overflow-wrap:anywhere]",
          run.status === JOB_RUN_STATUS.failed ? "text-error-text" : "text-text-secondary")}>{job.message}</p>
      {/if}
      {#if run.status === JOB_RUN_STATUS.running}{@render progress(job)}{/if}
      <div class="flex min-w-0 flex-wrap items-center justify-between gap-3">
        <dl class="flex min-w-0 flex-wrap gap-x-6 gap-y-2 text-xs text-text-secondary">
          {#each [{ label: "Queued", stamp: run.createdAt }, { label: "Started", stamp: run.startedAt }, { label: "Finished", stamp: run.finishedAt }] as item}
            {#if item.stamp}<div><dt class="mb-1 text-text-muted">{item.label}</dt><dd>{formatStamp(item.stamp)}</dd></div>{/if}
          {/each}
          <div>
            <dt class="mb-1 text-text-muted">{run.status === JOB_RUN_STATUS.queued ? "In queue" : "Duration"}</dt>
            <dd class="font-mono">{jobRunDuration(run, now)}</dd>
          </div>
        </dl>
        <div class="flex flex-wrap items-center gap-2">
          {#if job.href}
            <a href={job.href} class={buttonVariants({ variant: "secondary", size: "sm" })}><ArrowUpRight />Open item</a>
          {/if}
          {#if canCancelRun(run)}
            <Button variant="danger" size="sm" onclick={() => onCancel(job)}><Square />Cancel job</Button>
          {:else if job.rerun}
            <Button variant="primary" size="sm" onclick={() => onRun(run.type)}><RotateCw />Run again</Button>
          {/if}
        </div>
      </div>
    </article>
  {:else if selectedId}
    <div class="flex flex-wrap items-center justify-between gap-2 rounded-md border border-border-subtle bg-surface-1 p-3 text-sm text-text-muted" role="status">
      This job is no longer in the visible recent runs.
      <Button variant="secondary" size="sm" onclick={() => onSelect(null)}>Dismiss</Button>
    </div>
  {/if}

  <div class="flex min-w-0 flex-wrap items-center gap-3">
    <div class="min-w-0 flex-[1_1_11rem]">
      <SearchInput ariaLabel="Search recent jobs" placeholder="Search recent jobs" bind:value={query} />
    </div>
    <div class="wide-filters">
      <ChoiceGroup ariaLabel="Filter jobs by status" type="single" {options} size="sm" value={status}
        onValueChange={value => status = value} />
    </div>
    <div class="compact-filter min-w-0 flex-[1_1_8rem]">
      <Select ariaLabel="Job status" value={status} onchange={value => status = value}
        options={options.map(option => ({ ...option, label: `${option.label} (${option.count})` }))} />
    </div>
  </div>
  {#if !shown.length}
    {#if query.trim() || status !== "all"}
      <StatePlaceholder icon={SearchX} title="No matching recent jobs">
        <Button variant="secondary" size="sm" onclick={() => { query = ""; status = "all"; }}>Clear filters</Button>
      </StatePlaceholder>
    {:else}
      <StatePlaceholder icon={Activity} title="No recent jobs" description="New background work will appear here automatically." />
    {/if}
  {:else}
    <ol class="min-w-0 divide-y divide-border-subtle rounded-md border border-border-subtle bg-surface-1">
      {#each shown as row (row.run.id)}
        {@const active = canCancelRun(row.run)}
        {@const selectedRow = row.run.id === selectedId}
        <li>
          <Button type="button" variant="ghost" aria-pressed={selectedRow} aria-label={`${row.heading}, ${row.status}`}
            class={cn("h-auto w-full justify-start gap-3 whitespace-normal rounded-none px-3 py-3 text-left font-normal",
              selectedRow && "bg-surface-2 shadow-[inset_2px_0_0_var(--color-text-primary)]")}
            onclick={() => onSelect(selectedRow ? null : row.run.id)}>
            {@render marker(row)}
            <span class="run-info min-w-0 grow">
              <span class="summary min-w-0 [overflow-wrap:anywhere]">
                <span class="block font-medium text-text-primary">{row.heading}</span>
                <span class="mt-0.5 block text-xs leading-relaxed text-text-muted">
                  {#if row.label !== row.heading}{row.label}{/if}
                  {#if row.message}
                    {row.label !== row.heading ? " · " : ""}
                    <span class={row.run.status === JOB_RUN_STATUS.failed ? "text-error-text" : undefined}>{row.message.split("\n")[0]}</span>
                  {:else if row.label === row.heading}
                    {row.description}
                  {/if}
                </span>
              </span>
              <span class="status">{@render state(row)}</span>
              {#if row.run.status === JOB_RUN_STATUS.running}
                <span class="progress min-w-0">{@render progress(row)}</span>
              {/if}
              <span class="time flex items-center gap-1.5 text-xs text-text-muted" title={formatStamp(jobRunMoment(row.run))}>
                <Clock3 class="size-3" />
                {active ? jobRunDuration(row.run, now) : formatRelativeTime(jobRunMoment(row.run))}
              </span>
            </span>
            <ChevronRight class="size-3.5 text-text-muted" />
          </Button>
        </li>
      {/each}
    </ol>
    {#if filtered.length > shown.length}
      <Button variant="secondary" size="sm" class="self-center" onclick={() => limit += batchSize}>
        Show {Math.min(batchSize, filtered.length - shown.length)} more
      </Button>
    {/if}
  {/if}
</section>

<style>
  .runs { container-type: inline-size; }
  .run-info { display: grid; grid-template-columns: auto 1fr; align-items: center; gap: 0.5rem 0.75rem; }
  .summary, .progress { grid-column: 1 / -1; }
  .time { grid-column: 2; grid-row: 2; justify-self: end; }
  @container (max-width: 43.999rem) {
    li .marker { align-self: flex-start; }
    .run-info { row-gap: 0.375rem; }
  }
  .wide-filters { display: none; }
  @container (min-width: 34rem) {
    .compact-filter { display: none; }
    .wide-filters { display: flex; }
  }
  @container (min-width: 44rem) {
    .run-info { grid-template-columns: minmax(0, 1fr) minmax(7rem, 19%) 6rem 6rem; }
    .summary { grid-column: 1; }
    .status { grid-column: 3; justify-self: end; }
    .progress { grid-column: 2; grid-row: 1; }
    .time { grid-column: 4; grid-row: 1; }
  }
</style>
