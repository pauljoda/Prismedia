<script lang="ts">
  import { useBulkEditor } from "$lib/entities/bulk-edit.svelte";
  import type { Component } from "svelte";
  import {
    ArrowRight, ChevronRight, CircleCheck, Copy, Download, FolderOpen, HardDrive, Images, Import, ListChecks,
    RefreshCw, ScanSearch, ShieldAlert, TriangleAlert,
  } from "@lucide/svelte";
  import { Alert, Button, Disclosure, Panel, buttonVariants, cn } from "@prismedia/ui-svelte";
  import type { AttentionQueue, AttentionStorageIssue, AttentionWork } from "$lib/api/generated/model";
  import { PHOTO_REVIEW_LIST } from "$lib/api/generated/codes";
  import {
    fetchAttentionWork, fetchMatchPreviews, fetchStorageIssues, fetchUnorganizedCount, retryStorageScan, unorganizedHref,
  } from "$lib/api/attention";
  import { fetchPhotoReviewCounts, type PhotoReviewCounts } from "$lib/api/photo-review";
  import { photoTrashOf } from "$lib/photos/photo-trash.svelte";
  import { SETTING_SECTION } from "$lib/settings/settings-section-catalog";
  import { useSession } from "$lib/stores/session.svelte";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import StorageIssueBadge from "$lib/components/manage/StorageIssueBadge.svelte";
  import ManagePageHeader from "$lib/components/manage/ManagePageHeader.svelte";
  import StatePlaceholder from "$lib/components/StatePlaceholder.svelte";
  import EntityThumbnail from "$lib/components/thumbnails/EntityThumbnail.svelte";
  import type { EntityThumbnailCard } from "$lib/entities/entity-thumbnail";

  const librariesHref = `/settings/${SETTING_SECTION.libraries}`;
  const session = useSession();
  const nsfw = useNsfw();
  const bulkEditor = useBulkEditor();
  const format = new Intl.NumberFormat();
  const clock = new Intl.DateTimeFormat(undefined, { hour: "numeric", minute: "2-digit" });
  let refresh = $state(0);
  let checked = $state<Date | null>(null);
  let issues = $state.raw<AttentionStorageIssue[]>([]);
  let retries = $state<Record<string, { pending?: boolean; failed?: boolean; message: string }>>({});
  const retrying = $derived(Object.values(retries).some(retry => retry.pending));
  let work = $state.raw<AttentionWork | null>(null);
  let previews = $state.raw<EntityThumbnailCard[]>([]);
  let unorganized = $state(0);
  let photos = $state.raw<PhotoReviewCounts>({});
  let failures = $state<string[]>([]);
  const matches = $derived(Number(work?.matches.count ?? 0));
  const errors = $derived(Number(work?.identifyErrors.count ?? 0));
  const imports = $derived(Number(work?.manualImports.count ?? 0));
  const downloads = $derived(Number(work?.failedDownloads.count ?? 0));
  const duplicates = $derived(photos[PHOTO_REVIEW_LIST.duplicates] ?? 0);
  const untagged = $derived(photos[PHOTO_REVIEW_LIST.untagged] ?? 0);
  const reviewCount = $derived(matches + errors + imports + downloads);
  const affected = $derived(issues.reduce((total, issue) => total + Number(issue.affectedFiles), 0));
  const hasTidy = $derived(unorganized + duplicates + untagged > 0);

  function count(value: number, singular: string, plural = singular + "s") {
    return format.format(value) + " " + (value === 1 ? singular : plural);
  }

  function identifyLink(queue: AttentionQueue) {
    return queue.previewIds.length ? `/identify/${queue.previewIds[0]}` : "/identify";
  }

  function downloadLink(queue: AttentionQueue) {
    return queue.previewIds.length ? `/downloads?acquisitionId=${queue.previewIds[0]}` : "/downloads";
  }

  async function retryScan(rootId: string) {
    if (!session.isAdmin || !issues.some(issue => issue.libraryRootId === rootId && issue.partial && !issue.empty)) return;
    if (retries[rootId] && !retries[rootId].failed) return;
    const current = retries;
    current[rootId] = { pending: true, message: "Requesting a routine scan…" };
    try {
      const queued = await retryStorageScan(rootId, nsfw.mode === "off");
      current[rootId] = {
        message: queued > 0
          ? "Scan queued. Refresh checks after the scan finishes."
          : "No new scan queued. Check Jobs for an active scan, then refresh checks.",
      };
    } catch {
      current[rootId] = { failed: true, message: "Couldn’t confirm the scan. Check Jobs before retrying." };
    }
  }

  $effect(() => {
    if (!session.isAdmin) return;
    void refresh;
    void bulkEditor.version;
    const hideNsfw = nsfw.mode === "off";
    const excludedPhotoIds = photoTrashOf(session.user?.id ?? "").ids;
    const controller = new AbortController();
    const { signal } = controller;
    checked = null;
    issues = [];
    retries = {};
    work = null;
    previews = [];
    unorganized = 0;
    photos = {};
    failures = [];

    // Independent checks: never mistake an unavailable queue for an empty one.
    async function check<T>(label: string, read: Promise<T>, publish: (data: T) => void) {
      try {
        const result = await read;
        if (!signal.aborted) publish(result);
      } catch {
        if (!signal.aborted) failures.push(label);
      }
    }
    const queues = check("Identify and Downloads", fetchAttentionWork(hideNsfw, signal), result => {
      work = result;
      const ids = [...new Set([...result.matches.previewIds, ...result.identifyErrors.previewIds])];
      if (ids.length) {
        void fetchMatchPreviews(ids, hideNsfw, signal)
          .then(cards => { if (!signal.aborted) previews = cards; })
          .catch(() => { /* The complete count and review link remain usable without artwork. */ });
      }
    });
    void Promise.all([
      check("Library folders", fetchStorageIssues(hideNsfw, signal), result => { issues = result; }),
      queues,
      check("Unorganized media", fetchUnorganizedCount(hideNsfw, signal), result => { unorganized = result; }),
      check("Photos", fetchPhotoReviewCounts({ hideNsfw, excludedPhotoIds }, { signal }), result => { photos = result; }),
    ]).then(() => { if (!signal.aborted) checked = new Date(); });
    return () => controller.abort();
  });
</script>

<svelte:head><title>Needs attention · Prismedia</title></svelte:head>

{#snippet review(Icon: Component, title: string, description: string, action: string, href: string, queue?: AttentionQueue)}
  <div class="min-w-0 space-y-3 p-4 @xl:p-5">
    <div class="flex flex-wrap items-center gap-x-5 gap-y-3">
      <div class="flex min-w-0 flex-[1_1_18rem] gap-3">
        <Icon class="mt-0.5 size-5 shrink-0 text-text-secondary" aria-hidden="true" />
        <div>
          <h3 class="font-heading font-medium text-text-primary">{title}</h3>
          <p class="mt-1 text-sm text-text-muted">{description}</p>
        </div>
      </div>
      <a {href} class={cn(buttonVariants({ variant: "outline", size: "sm" }), "ml-auto")}>
        {action}<ArrowRight aria-hidden="true" />
      </a>
    </div>
    {#if queue}
      {@const cards = previews.filter(card => queue.previewIds.includes(card.entity.id))}
      {#if cards.length}
        <div class="grid grid-cols-[repeat(auto-fit,minmax(min(100%,12rem),1fr))] gap-2">
          {#each cards as card (card.entity.id)}
            <EntityThumbnail {card} layout="list" density="compact" artworkReactive={false} hoverPreviewsEnabled={false} showBadges={false} />
          {/each}
        </div>
      {/if}
    {/if}
  </div>
{/snippet}

{#snippet cleanup(Icon: Component, title: string, action: string, href: string)}
  <a {href} class="group flex min-w-0 items-center gap-3 p-4 hover:bg-surface-2 focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-ring @xl:p-5">
    <Icon class="size-5 shrink-0 text-text-muted" aria-hidden="true" />
    <span class="min-w-0 flex-1">
      <span class="block text-sm font-medium text-text-primary">{title}</span>
      <span class="mt-1 block text-caption text-text-muted group-hover:text-text-secondary">{action}</span>
    </span>
    <ChevronRight class="size-4 shrink-0 text-text-muted" aria-hidden="true" />
  </a>
{/snippet}

{#if !session.isAdmin}
  <StatePlaceholder icon={ShieldAlert} title="Administrator access required" />
{:else}
  <div class="@container flex min-w-0 flex-col gap-6 pb-12">
    <ManagePageHeader icon={ListChecks} title="Needs attention">
      {#snippet actions()}
        <span class="mr-2 font-mono text-xs text-text-muted" role="status">
          {checked ? `Checked ${clock.format(checked)}` : "Checking…"}
        </span>
        <a href={librariesHref} class={buttonVariants({ variant: "ghost", size: "sm" })}>
          <FolderOpen aria-hidden="true" />Libraries
        </a>
        <Button variant="outline" size="sm" disabled={!checked || retrying} onclick={() => { refresh++; }} aria-label="Refresh checks">
          <RefreshCw class={cn(!checked && "animate-spin motion-reduce:animate-none")} aria-hidden="true" />
          <span class="hidden @xl:inline">Refresh</span>
        </Button>
      {/snippet}
    </ManagePageHeader>

    {#if failures.length}
      <Alert.Root class="p-4">
        <TriangleAlert aria-hidden="true" />
        <Alert.Title>Some checks didn’t finish</Alert.Title>
        <Alert.Description>{failures.join(" · ")}</Alert.Description>
        <Alert.Action>
          <Button variant="outline" size="sm" disabled={retrying} onclick={() => { refresh++; }}>Try again</Button>
        </Alert.Action>
      </Alert.Root>
    {/if}

    {#if issues.length}
      <section aria-label="Storage" class="space-y-3">
        <div class="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1">
          <h2 class="font-heading text-lg font-semibold">Storage</h2>
          <span class="text-sm tabular-nums text-text-secondary">{count(issues.length, "folder")} · {count(affected, "file")} affected</span>
        </div>
        <Panel class="divide-y divide-border-subtle">
          {#each issues as issue (issue.libraryRootId)}
            {@const rootId = issue.libraryRootId}
            {@const indexed = count(Number(issue.affectedFiles), "file")}
            {@const paused = issue.partial && !issue.empty}
            {@const retry = retries[rootId]}
            <article class="flex min-w-0 flex-wrap items-center gap-x-6 gap-y-3 p-4 @xl:p-5">
              <div class="flex min-w-0 flex-[1_1_25rem] items-start gap-3">
                <HardDrive class="mt-0.5 size-5 shrink-0 text-text-secondary" aria-hidden="true" />
                <div class="min-w-0">
                  <div class="flex flex-wrap items-center gap-x-3 gap-y-1">
                    <h3 id={`issue-${rootId}`} class="min-w-0 font-heading font-semibold [overflow-wrap:anywhere]">{issue.label}</h3>
                    <StorageIssueBadge {issue} />
                  </div>
                  <p class="mt-1 text-sm leading-relaxed text-text-secondary">
                    {#if paused}
                      The last scan couldn’t find {indexed}. Prismedia kept the catalog intact. Reconnect the storage, then retry.
                    {:else}
                      {indexed} indexed. Check the folder and its connection before scanning again.
                    {/if}
                  </p>
                  {#if retry}
                    <p class="mt-2 text-sm text-text-primary" role={retry.failed ? "alert" : "status"}>
                      {retry.message}
                      {#if !retry.pending}
                        <a href="/jobs" class="inline-flex items-center gap-1 font-medium underline underline-offset-4">Open Jobs</a>
                      {/if}
                    </p>
                  {/if}
                </div>
              </div>
              <div class="ml-auto flex flex-wrap justify-end gap-2">
                <a href={`${librariesHref}#library-${rootId}`} aria-describedby={`issue-${rootId}`} class={cn(buttonVariants({ variant: "outline", size: "sm" }))}>
                  Inspect library<ArrowRight aria-hidden="true" />
                </a>
                {#if paused}
                  <Button variant="primary" size="sm" aria-describedby={`issue-${rootId}`} disabled={!!retry && !retry.failed} onclick={() => void retryScan(rootId)}>
                    <RefreshCw class={cn(retry?.pending && "animate-spin motion-reduce:animate-none")} aria-hidden="true" />
                    Retry scan
                  </Button>
                {/if}
              </div>
            </article>
          {/each}
          <Disclosure title="What happens when I rescan?" icon={ShieldAlert} class="rounded-t-none border-0 text-text-secondary">
            <div class="grid gap-3 text-sm leading-relaxed text-text-secondary @2xl:grid-cols-2 @2xl:gap-6">
              <p><strong class="text-text-primary">Retry scan</strong> checks the folder again after you reconnect it. A routine scan keeps missing entries in the catalog.</p>
              <p><strong class="text-text-primary">Full rescan</strong> in Libraries removes entries for files that are still missing. An empty folder can clear the entire library. Check the connection first.</p>
            </div>
          </Disclosure>
        </Panel>
      </section>
    {/if}

    {#if reviewCount || hasTidy}
      <div class="flex min-w-0 flex-wrap items-start gap-6">
        {#if work && reviewCount}
          <section aria-label="Pending reviews" class="@container min-w-0 flex-[2_1_35rem] space-y-3">
            <h2 class="flex items-baseline gap-2 font-heading text-lg font-semibold">
              Pending reviews <span class="font-mono text-sm font-normal text-text-muted">{format.format(reviewCount)}</span>
            </h2>
            <Panel class="divide-y divide-border-subtle">
              {#if matches}
                {@render review(ScanSearch, count(matches, "metadata match", "metadata matches") + " to review",
                  "Compare suggested details with your files.", "Review next", identifyLink(work.matches), work.matches)}
              {/if}
              {#if errors}
                {@render review(TriangleAlert, count(errors, "failed identification"),
                  "Check the provider and search details in Identify.", "Inspect error", identifyLink(work.identifyErrors), work.identifyErrors)}
              {/if}
              {#if imports}
                {@render review(Import, count(imports, "import") + " awaiting review",
                  "Choose which downloaded files to bring into your library.", "Review import", downloadLink(work.manualImports))}
              {/if}
              {#if downloads}
                {@render review(Download, count(downloads, "failed download"),
                  "Check why the transfer stopped before retrying.", "Open download", downloadLink(work.failedDownloads))}
              {/if}
            </Panel>
          </section>
        {/if}
        {#if hasTidy}
          <section aria-label="Organization" class="@container min-w-0 flex-[1_1_18rem] space-y-3">
            <h2 class="flex items-baseline gap-2 font-heading text-lg font-semibold">
              Organization <span class="text-sm font-normal text-text-muted">Optional</span>
            </h2>
            <Panel class="divide-y divide-border-subtle">
              {#if unorganized}
                {@render cleanup(FolderOpen, count(unorganized, "unorganized item"), "Open in Search", unorganizedHref)}
              {/if}
              {#if duplicates}
                {@render cleanup(Copy, count(duplicates, "possible duplicate group"), "Compare photos", `/photos/review?list=${PHOTO_REVIEW_LIST.duplicates}`)}
              {/if}
              {#if untagged}
                {@render cleanup(Images, count(untagged, "untagged photo"), "Review photos", `/photos/review?list=${PHOTO_REVIEW_LIST.untagged}`)}
              {/if}
            </Panel>
          </section>
        {/if}
      </div>
    {/if}
    {#if !checked}
      <StatePlaceholder icon={ListChecks} title="Checking your library" busy />
    {:else if !failures.length && !issues.length && !reviewCount && !hasTidy}
      <StatePlaceholder icon={CircleCheck} title="Nothing needs attention" description="No issues found in the current library view." />
    {/if}
  </div>
{/if}
