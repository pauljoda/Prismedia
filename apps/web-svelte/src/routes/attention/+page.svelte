<script lang="ts">
  import { useBulkEditor } from "$lib/entities/bulk-edit.svelte";
  import type { Component } from "svelte";
  import {
    ArrowRight, CircleCheck, Download, FolderOpen, HardDrive, Images, Import, ListChecks,
    RefreshCw, ScanSearch, ShieldAlert, TriangleAlert,
  } from "@lucide/svelte";
  import { Button, Panel, buttonVariants, cn } from "@prismedia/ui-svelte";
  import type { AttentionQueue, AttentionStorageIssue, AttentionWork } from "$lib/api/generated/model";
  import { PHOTO_REVIEW_LIST } from "$lib/api/generated/codes";
  import {
    fetchAttentionWork, fetchMatchPreviews, fetchStorageIssues, fetchUnorganizedCount, retryStorageScan, unorganizedHref,
  } from "$lib/api/attention";
  import { fetchPhotoReviewCounts, type PhotoReviewCounts } from "$lib/api/photo-review";
  import { photoTrashOf } from "$lib/photos/photo-trash.svelte";
  import { useSession } from "$lib/stores/session.svelte";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import ManagePageHeader from "$lib/components/manage/ManagePageHeader.svelte";
  import StatePlaceholder from "$lib/components/StatePlaceholder.svelte";
  import EntityThumbnail from "$lib/components/thumbnails/EntityThumbnail.svelte";
  import type { EntityThumbnailCard } from "$lib/entities/entity-thumbnail";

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
  const hasWork = $derived(matches + errors + imports + downloads > 0);
  const hasTidy = $derived(unorganized + duplicates + untagged > 0);

  function count(value: number, singular: string, plural = singular + "s") {
    return format.format(value) + " " + (value === 1 ? singular : plural);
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
      if (result.matches.previewIds.length) {
        void fetchMatchPreviews(result.matches.previewIds, hideNsfw, signal)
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

{#snippet task(Icon: Component, title: string, description: string, action: string, href: string, primary = false, retryRootId?: string)}
  {@const retry = retryRootId ? retries[retryRootId] : undefined}
  <div class="flex min-w-0 items-start gap-3 p-4 sm:items-center sm:gap-4 sm:p-5">
    <Icon class="mt-0.5 size-5 shrink-0 text-text-secondary sm:mt-0" aria-hidden="true" />
    <div class="flex min-w-0 flex-1 flex-col items-start gap-3 sm:flex-row sm:items-center sm:justify-between sm:gap-6">
      <div class="min-w-0">
        <h3 class="break-words font-heading text-base font-medium text-text-primary">{title}</h3>
        <p class="mt-1 text-sm leading-relaxed text-text-muted">{description}</p>
        {#if retry}
          <p class="mt-2 text-sm text-text-secondary" role={retry.failed ? "alert" : "status"}>{retry.message}</p>
        {/if}
      </div>
      <div class="flex flex-wrap gap-2 sm:shrink-0">
        {#if retryRootId}
          <Button variant="primary" size="sm" disabled={!!retry && !retry.failed} onclick={() => void retryScan(retryRootId)}>
            <RefreshCw class={cn(retry?.pending && "animate-spin motion-reduce:animate-none")} aria-hidden="true" />
            Retry scan
          </Button>
        {/if}
        <a {href} class={cn(buttonVariants({ variant: primary ? "primary" : "outline", size: "sm" }), "shrink-0")}>
          {action}<ArrowRight aria-hidden="true" />
        </a>
      </div>
    </div>
  </div>
{/snippet}

{#if !session.isAdmin}
  <StatePlaceholder icon={ShieldAlert} title="Administrator access required" />
{:else}
  <div class="flex min-w-0 flex-col gap-6 pb-12 sm:gap-8">
    <ManagePageHeader icon={ListChecks} title="Needs attention">
      {#snippet actions()}
        <span class="hidden font-mono text-xs text-text-muted sm:inline" role="status">
          {checked ? `Checked ${clock.format(checked)}` : "Checking…"}
        </span>
        <Button variant="outline" size="sm" disabled={!checked || retrying} onclick={() => { refresh++; }} aria-label="Refresh checks">
          <RefreshCw class={cn(!checked && "animate-spin motion-reduce:animate-none")} aria-hidden="true" />
          <span class="hidden sm:inline">Refresh</span>
        </Button>
      {/snippet}
    </ManagePageHeader>
    {#if failures.length}
      <StatePlaceholder icon={TriangleAlert} title="Some checks didn’t finish" description={failures.join(" · ")}>
        <Button variant="outline" size="sm" disabled={retrying} onclick={() => { refresh++; }}>Try again</Button>
      </StatePlaceholder>
    {/if}
    {#if issues.length}
      <section aria-label="Storage" class="space-y-3">
        <h2 class="font-heading text-lg font-semibold">Storage</h2>
        <Panel class="divide-y divide-border">
          {#each issues as issue (issue.libraryRootId)}
            {@const indexed = count(Number(issue.affectedFiles), "file")}
            {@const href = `/settings/libraries#library-${issue.libraryRootId}`}
            {#if issue.partial && !issue.empty}
              {@render task(HardDrive, `${issue.label} · Scan paused`,
                `The last scan couldn’t find ${indexed}. Prismedia kept the catalog intact. Reconnect the storage, then retry a routine scan.`,
                "Inspect library", href, false, issue.libraryRootId)}
            {:else}
              {@render task(HardDrive, issue.label + (issue.empty ? " appears empty" : " is unavailable"),
                `${indexed} indexed. Check the folder and its connection before scanning again.`,
                "Inspect library", href)}
            {/if}
          {/each}
        </Panel>
      </section>
    {/if}
    {#if work && hasWork}
      <section aria-label="Pending reviews" class="space-y-3">
        <h2 class="font-heading text-lg font-semibold">Pending reviews</h2>
        <Panel class="divide-y divide-border">
          {#if imports}
            {@render task(Import, count(imports, "import") + " awaiting review", "Check the downloaded files and choose what to import.", "Review import", downloadLink(work.manualImports))}
          {/if}
          {#if downloads}
            {@render task(Download, count(downloads, "failed download"), "Inspect the failure in Downloads before retrying.", "Open download", downloadLink(work.failedDownloads))}
          {/if}
          {#if matches}
            <div>
              {@render task(ScanSearch, count(matches, "metadata match", "metadata matches") + " to review",
                "Compare the suggested details with your files in Identify.", "Review next", `/identify/${work.matches.previewIds[0]}`, true)}
              {#if previews.length}
                <div class="grid grid-cols-1 gap-2 px-4 pb-4 sm:grid-cols-3 sm:gap-3 sm:px-5 sm:pb-5">
                  {#each previews as card (card.entity.id)}
                    <EntityThumbnail {card} layout="list" artworkReactive={false} hoverPreviewsEnabled={false} showBadges={false} />
                  {/each}
                </div>
              {/if}
            </div>
          {/if}
          {#if errors}
            {@render task(TriangleAlert, count(errors, "failed identification"), "Check the provider and search details in Identify.", "Inspect error", `/identify/${work.identifyErrors.previewIds[0]}`)}
          {/if}
        </Panel>
      </section>
    {/if}
    {#if hasTidy}
      <section aria-label="Organization" class="space-y-3">
        <h2 class="font-heading text-lg font-semibold">Organization</h2>
        <Panel class="divide-y divide-border">
          {#if unorganized}
            {@render task(FolderOpen, count(unorganized, "unorganized item"), "Browse items on disk that haven’t been marked organized.", "Open in Search", unorganizedHref)}
          {/if}
          {#if duplicates}
            {@render task(Images, count(duplicates, "possible duplicate group"), "Compare photos side by side before deciding which to keep.", "Compare photos", `/photos/review?list=${PHOTO_REVIEW_LIST.duplicates}`)}
          {/if}
          {#if untagged}
            {@render task(Images, count(untagged, "untagged photo"), "Review photos with no tags in Photos.", "Review photos", `/photos/review?list=${PHOTO_REVIEW_LIST.untagged}`)}
          {/if}
        </Panel>
      </section>
    {/if}
    {#if !checked}
      <StatePlaceholder icon={ListChecks} title="Checking your library" busy />
    {:else if !failures.length && !issues.length && !hasWork && !hasTidy}
      <StatePlaceholder icon={CircleCheck} title="Nothing needs attention" description="No issues found in the current library view." />
    {/if}
  </div>
{/if}
