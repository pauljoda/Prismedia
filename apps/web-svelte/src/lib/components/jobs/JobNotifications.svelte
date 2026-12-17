<script lang="ts">
  import { page } from "$app/state";
  import { Bell, CheckCheck, ChevronRight, CircleAlert, CircleCheck, ArrowUpRight } from "@lucide/svelte";
  import { Button, Popover, buttonVariants, cn } from "@prismedia/ui-svelte";
  import { JOB_RUN_STATUS } from "$lib/api/generated/codes";
  import { fetchJobs } from "$lib/api/jobs";
  import { displayJobHeading, displayJobKind } from "$lib/jobs/helpers";
  import { jobRunMoment } from "$lib/jobs/job-activity";
  import { mapJobRun } from "$lib/jobs/jobs-dashboard";
  import type { JobNotices } from "$lib/jobs/job-notices.svelte";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import { formatRelativeTime } from "$lib/utils/format";

  let { notices }: { notices: JobNotices } = $props();
  const visibility = useNsfw();
  let open = $state(false);
  let visible = $state(true);
  let retry = $state(0);
  let limit = $state(8);
  const onJobs = $derived(page.url.pathname === "/jobs");
  const unread = $derived(notices.unreadCount);
  const latest = $derived(notices.recent.slice(0, limit));

  // The Jobs page already observes the queue. Elsewhere start only on demand,
  // following known active work until it finishes or the tab is hidden.
  $effect(() => {
    void retry;
    const hide = visibility.mode === "off";
    if (!visible || onJobs || (!open && !notices.following)) return;
    const controller = new AbortController();
    const { signal } = controller;
    let timer: ReturnType<typeof setTimeout>;
    async function update() {
      try {
        const snapshot = await fetchJobs(hide, { signal });
        if (signal.aborted) return;
        notices.observe(snapshot, hide);
      } catch {
        if (!signal.aborted) notices.reportFailure(hide);
      }
      if (!signal.aborted) timer = setTimeout(update, 30_000);
    }
    if (open) void update();
    else timer = setTimeout(update, 30_000);
    return () => {
      controller.abort();
      clearTimeout(timer);
    };
  });
</script>

<svelte:document bind:visibilityState={null, state => visible = state === "visible"} />

<span class="sr-only" role="status">{unread ? `${unread} unread job notifications` : ""}</span>
<Popover.Root bind:open onOpenChange={next => { if (!next) limit = 8; }}>
  <Popover.Trigger
    aria-label={unread ? `Job notifications, ${unread} unread` : "Job notifications"}
    title="Job notifications"
    class={cn(buttonVariants({ variant: "ghost", size: "icon-sm" }), "relative text-text-muted")}
  >
    <Bell class="size-4" />
    {#if unread}
      <span class="absolute top-1 right-1 size-2 rounded-full bg-text-primary ring-2 ring-surface-1"></span>
    {/if}
  </Popover.Trigger>
  <Popover.Content updatePositionStrategy="always" align="end" aria-label="Job notifications" class="w-96 gap-0 p-0">
    <div class="flex flex-wrap items-center justify-between gap-2 border-b border-border-subtle px-4 py-3">
      <h2 class="font-heading font-semibold">Notifications</h2>
      {#if unread}
        <Button variant="ghost" size="sm" onclick={() => notices.markRead()}>
          <CheckCheck /> Mark all read
        </Button>
      {/if}
    </div>
    {#if notices.unavailable}
      <div class="flex items-center justify-between gap-2 px-4 py-3 text-text-secondary" role="alert">
        Couldn’t refresh jobs.
        {#if !onJobs}
          <Button variant="outline" size="sm" onclick={() => retry++}>Try again</Button>
        {/if}
      </div>
    {:else if !notices.loaded}
      <p class="p-4 text-text-muted">{onJobs ? "Waiting for job activity…" : "Checking jobs…"}</p>
    {:else if !latest.length}
      <p class="p-4 text-text-secondary">No recent failures or major completions.</p>
    {/if}
    {#each latest as run (run.id)}
      {@const view = mapJobRun(run)}
      {@const heading = displayJobHeading(view, visibility.mode)}
      {@const kind = displayJobKind(view, visibility.mode)}
      {@const problem = run.status === JOB_RUN_STATUS.failed}
      <a
        class="flex items-start gap-3 border-b border-border-subtle px-4 py-3 hover:bg-surface-2 focus-visible:bg-surface-2"
        href={`/jobs?runId=${encodeURIComponent(run.id)}`}
        onclick={() => { notices.markRead(run.id); open = false; }}
      >
        {#if problem}
          <CircleAlert class="mt-0.5 size-4 shrink-0 text-warning-text" />
        {:else}
          <CircleCheck class="mt-0.5 size-4 shrink-0 text-text-secondary" />
        {/if}
        <span class="min-w-0 flex-1">
          <span class="flex flex-wrap items-center justify-between gap-x-2 gap-y-1 text-xs">
            <span class="flex items-center gap-2 text-text-secondary">
              {#if notices.isUnread(run.id)}
                <span class="size-1.5 rounded-full bg-text-primary"><span class="sr-only">Unread</span></span>
              {/if}
              {problem ? "Failed" : "Completed"}
            </span>
            <time class="text-text-muted" datetime={jobRunMoment(run)}>{formatRelativeTime(jobRunMoment(run), true)}</time>
          </span>
          <span class="mt-1 block font-medium [overflow-wrap:anywhere]">{heading}</span>
          {#if kind !== heading}
            <span class="block text-xs text-text-muted">{kind}</span>
          {/if}
        </span>
        <ChevronRight class="size-4 shrink-0 self-center text-text-muted" />
      </a>
    {/each}
    {#if notices.recent.length > limit}
      <Button variant="ghost" class="m-2" size="sm" onclick={() => limit += 8}>Show more</Button>
    {/if}
    <a class="flex items-center justify-between gap-3 px-4 py-3 font-medium hover:bg-surface-2"
      href="/jobs" onclick={() => open = false}>View all jobs <ArrowUpRight class="size-4" /></a>
  </Popover.Content>
</Popover.Root>
