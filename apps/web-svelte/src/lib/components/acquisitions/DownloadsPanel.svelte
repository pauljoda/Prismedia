<script lang="ts">
  import { page } from "$app/state";
  import { onMount, tick } from "svelte";
  import { SvelteMap } from "svelte/reactivity";
  import { ArrowLeft, ExternalLink, GripHorizontal, HardDriveDownload, Trash2 } from "@lucide/svelte";
  import { Badge, Button, Empty } from "@prismedia/ui-svelte";
  import type { DownloadQueueItemView, EntityThumbnail } from "$lib/api/generated/model";
  import { deleteAcquisition, fetchDownloadQueue, reSearchAcquisition } from "$lib/api/acquisitions";
  import { fetchEntityThumbnails } from "$lib/api/entities";
  import ConfirmDialog from "$lib/components/entities/ConfirmDialog.svelte";
  import EntityThumbnailView from "$lib/components/thumbnails/EntityThumbnail.svelte";
  import AcquisitionPanel from "$lib/components/acquisitions/AcquisitionPanel.svelte";
  import DownloadGroupInspector from "$lib/components/acquisitions/DownloadGroupInspector.svelte";
  import DownloadManagerTable from "$lib/components/acquisitions/DownloadManagerTable.svelte";
  import { downloadToListItem } from "$lib/requests/acquisition-list-item";
  import { acquisitionStatusShouldPoll } from "$lib/requests/acquisition-status";
  import { createSerializedRefresh } from "$lib/async/serialized-refresh";
  import { resolveEntityHref } from "$lib/entities/entity-codes";
  import {
    DEFAULT_DOWNLOAD_DETAIL_SHARE,
    clampDownloadDetailShare,
    downloadDetailShareForHeight,
  } from "./download-pane-layout";
  import {
    buildDownloadTree,
    findDownloadTreeNode,
    type DownloadManagerEntry,
  } from "./download-tree";

  /**
   * The global Downloads workbench. Active acquisitions are grouped through their real Entity ancestry
   * in a tree table. Desktop pairs the queue with an inspector; phones open that inspector on its own.
   */
  let rows = $state.raw<DownloadQueueItemView[]>([]);
  let thumbnails = $state.raw<Map<string, EntityThumbnail>>(new Map());
  let loading = $state(true);
  let error = $state<string | null>(null);
  let acting = $state(false);
  let selectedKey = $state<string | null>(null);
  let mobileDetailOpen = $state(false);
  let backButton = $state<HTMLButtonElement | null>(null);
  let queueElement = $state<HTMLElement | null>(null);
  let detailShare = $state(DEFAULT_DOWNLOAD_DETAIL_SHARE);
  let resizingPanes = $state(false);
  let customShare = false;
  let workbenchElement = $state<HTMLElement | null>(null);
  let inspectorElement = $state<HTMLElement | null>(null);
  let resizeStartY = 0;
  let resizeStartDetailHeight = 0;
  let thumbnailEntityKey = "";
  let initialAcquisitionId = page.url.searchParams.get("acquisitionId");

  const ACTIVE_POLL_INTERVAL_MS = 4_000;
  const IDLE_POLL_INTERVAL_MS = 15_000;
  const MAX_ENTITY_TREE_DEPTH = 8;
  const DETAIL_SHARE_STORAGE_KEY = "prismedia.downloads.detail-share";
  const KEYBOARD_RESIZE_PX = 24;

  let pendingRemoveIds = $state<string[]>([]);
  let confirmOpen = $state(false);

  const callbacks = {
    onReSearch: (row: DownloadQueueItemView) => void reSearchOne(row.acquisitionId),
    onRemove: (row: DownloadQueueItemView) => requestRemove([row.acquisitionId]),
  };

  const entries = $derived<DownloadManagerEntry[]>(rows.map((row) => ({
    row,
    item: downloadToListItem(
      row,
      row.entityId ? thumbnails.get(row.entityId) ?? null : null,
      callbacks,
      acting,
    ),
  })));
  const entriesById = $derived(new Map(entries.map((entry) => [entry.item.id, entry])));
  const hierarchy = $derived(buildDownloadTree(entries, thumbnails));
  const selectedEntry = $derived(entriesById.get(selectedKey ?? "") ?? null);
  const selectedNode = $derived(findDownloadTreeNode(hierarchy, selectedKey));
  const selectedNodeEntries = $derived(
    selectedNode?.descendantEntryIds
      .map((id) => entriesById.get(id))
      .filter((entry): entry is DownloadManagerEntry => entry !== undefined) ?? [],
  );
  const selectedNodeHref = $derived.by(() => {
    const thumbnail = selectedNode?.thumbnail;
    if (!selectedNode?.entityId || !thumbnail) return undefined;
    const parent = thumbnail.parentEntityId && thumbnail.parentKind
      ? { id: thumbnail.parentEntityId, kind: thumbnail.parentKind }
      : undefined;
    return resolveEntityHref(thumbnail.kind, selectedNode.entityId, parent);
  });
  const paneTemplate = $derived(
    `minmax(13rem, ${1 - detailShare}fr) 0.75rem minmax(12rem, ${detailShare}fr)`,
  );

  async function inspectDownload(key: string) {
    // Give manual decisions room on entry, while preserving a user-sized split.
    if (!customShare) {
      const tone = entriesById.get(key)?.item.tone;
      detailShare = tone === "attention" || tone === "failed" ? 0.6 : DEFAULT_DOWNLOAD_DETAIL_SHARE;
    }
    selectedKey = key;
    mobileDetailOpen = true;
    await tick();
    inspectorElement?.scrollTo?.({ top: 0 });
    inspectorElement?.querySelector(".inspector-detail")?.scrollTo?.({ top: 0 });
    // The back control is only visible in the phone layout. Desktop keeps row focus.
    if (backButton?.getClientRects().length) backButton.focus();
  }

  async function returnToQueue() {
    mobileDetailOpen = false;
    await tick();
    queueElement?.focus({ preventScroll: true });
  }

  /** Fetches the queue's Entities, then walks parent ids until every available ancestor is resolved. */
  async function fetchThumbnailHierarchy(entityIds: string[]): Promise<Map<string, EntityThumbnail>> {
    const resolved = new SvelteMap<string, EntityThumbnail>();
    let pending = [...new Set(entityIds)];
    for (let depth = 0; depth < MAX_ENTITY_TREE_DEPTH && pending.length > 0; depth += 1) {
      const fetched = await fetchEntityThumbnails(pending);
      fetched.forEach((thumbnail) => resolved.set(thumbnail.id, thumbnail));
      pending = [...new Set(fetched
        .map((thumbnail) => thumbnail.parentEntityId)
        .filter((id): id is string => !!id && !resolved.has(id)))];
    }
    return resolved;
  }

  async function loadOnce() {
    try {
      const nextRows = await fetchDownloadQueue();
      const ids = [...new Set(nextRows.map((row) => row.entityId).filter((id): id is string => !!id))].sort();
      const nextThumbnailEntityKey = ids.join("\u0000");
      let nextThumbnails = thumbnails;
      if (nextThumbnailEntityKey !== thumbnailEntityKey) {
        try {
          nextThumbnails = await fetchThumbnailHierarchy(ids);
          thumbnailEntityKey = nextThumbnailEntityKey;
        } catch {
          // The transfer list remains usable without artwork/hierarchy; the next queue poll retries it.
        }
      }

      // Publish one coherent snapshot. Rendering thousands of queue rows before their hierarchy arrives
      // briefly creates a flat fallback tree, then discards it and builds the grouped tree again.
      thumbnails = nextThumbnails;
      rows = nextRows;
      if (selectedKey && !selectedKey.startsWith("entity:") && !nextRows.some((row) => row.acquisitionId === selectedKey)) {
        selectedKey = null;
      }
      // Consume the link on the first successful snapshot. Polls must respect later user choices.
      if (initialAcquisitionId) {
        const id = initialAcquisitionId;
        initialAcquisitionId = null;
        if (nextRows.some((row) => row.acquisitionId === id)) void inspectDownload(id);
      }
      error = null;
    } catch (err) {
      error = err instanceof Error ? err.message : "Failed to load downloads";
    } finally {
      loading = false;
    }
  }

  // Focus, visibility, queue polling, and detail mutations share one serialized refresh lane.
  const load = createSerializedRefresh(loadOnce);

  async function reSearchOne(id: string) {
    acting = true;
    try {
      await reSearchAcquisition(id);
      await load();
    } catch (err) {
      error = err instanceof Error ? err.message : "Failed to re-search";
    } finally {
      acting = false;
    }
  }

  function requestRemove(ids: string[]) {
    pendingRemoveIds = ids;
    confirmOpen = true;
  }

  async function removeSelected() {
    acting = true;
    const failures: string[] = [];
    try {
      // Each removal may touch a remote download client. Keep the established sequential safety bound.
      for (const id of pendingRemoveIds) {
        try {
          await deleteAcquisition(id);
        } catch (reason) {
          const message = reason instanceof Error ? reason.message : "Failed to remove download";
          failures.push(`${id}: ${message}`);
        }
      }
      await load();
      if (failures.length > 0) {
        error = `Removed ${pendingRemoveIds.length - failures.length} of ${pendingRemoveIds.length} downloads. ${failures.join("; ")}`;
      }
    } catch (err) {
      error = err instanceof Error ? err.message : "Failed to remove downloads";
    } finally {
      acting = false;
      pendingRemoveIds = [];
    }
  }

  const pollIntervalMs = $derived(
    rows.some((row) => acquisitionStatusShouldPoll(row.status))
      ? ACTIVE_POLL_INTERVAL_MS
      : IDLE_POLL_INTERVAL_MS,
  );

  $effect(() => {
    const delay = pollIntervalMs;
    let cancelled = false;
    let timer: ReturnType<typeof setTimeout>;

    function schedule() {
      timer = setTimeout(async () => {
        await load();
        if (!cancelled) schedule();
      }, delay);
    }

    schedule();
    return () => {
      cancelled = true;
      clearTimeout(timer);
    };
  });

  onMount(load);

  onMount(() => {
    try {
      const stored = Number(localStorage.getItem(DETAIL_SHARE_STORAGE_KEY));
      if (Number.isFinite(stored) && stored > 0) {
        customShare = true;
        detailShare = clampDownloadDetailShare(stored, workbenchElement?.clientHeight ?? 0);
      }
    } catch {
      // Keep the balanced default when browser storage is unavailable or malformed.
    }
  });

  function refreshWhenVisible() {
    if (document.visibilityState === "visible") void load();
  }

  function openSelectedEntity() {
    if (selectedEntry?.item.href) window.location.assign(selectedEntry.item.href);
  }

  function persistDetailShare() {
    customShare = true;
    try {
      localStorage.setItem(DETAIL_SHARE_STORAGE_KEY, String(detailShare));
    } catch {
      // Pane resizing remains usable when browser storage is unavailable.
    }
  }

  function startPaneResize(event: PointerEvent) {
    event.preventDefault();
    resizeStartY = event.clientY;
    resizeStartDetailHeight = inspectorElement?.getBoundingClientRect().height ?? 0;
    resizingPanes = true;
  }

  function continuePaneResize(event: PointerEvent) {
    if (!resizingPanes || !workbenchElement) return;
    const nextDetailHeight = resizeStartDetailHeight + resizeStartY - event.clientY;
    detailShare = downloadDetailShareForHeight(nextDetailHeight, workbenchElement.clientHeight);
  }

  function finishPaneResize() {
    if (!resizingPanes) return;
    resizingPanes = false;
    persistDetailShare();
  }

  function nudgePaneResize(event: KeyboardEvent) {
    if (event.key !== "ArrowUp" && event.key !== "ArrowDown") return;
    event.preventDefault();
    const totalHeight = workbenchElement?.clientHeight ?? 0;
    const currentHeight = inspectorElement?.getBoundingClientRect().height ?? 0;
    if (totalHeight > 0 && currentHeight > 0) {
      const delta = event.key === "ArrowUp" ? KEYBOARD_RESIZE_PX : -KEYBOARD_RESIZE_PX;
      detailShare = downloadDetailShareForHeight(currentHeight + delta, totalHeight);
    } else {
      detailShare = clampDownloadDetailShare(
        detailShare + (event.key === "ArrowUp" ? 0.05 : -0.05),
        0,
      );
    }
    persistDetailShare();
  }

  function resetPaneResize() {
    detailShare = DEFAULT_DOWNLOAD_DETAIL_SHARE;
    persistDetailShare();
  }

  const removeCount = $derived(pendingRemoveIds.length);
</script>

<svelte:window
  onfocus={() => void load()}
  onpointermove={continuePaneResize}
  onpointerup={finishPaneResize}
  onpointercancel={finishPaneResize}
/>
<svelte:document onvisibilitychange={refreshWhenVisible} />

<div
  bind:this={workbenchElement}
  class={["downloads-workbench", resizingPanes && "is-resizing", mobileDetailOpen && "is-inspecting"]}
  style:--download-pane-rows={paneTemplate}
>
  <div class="queue-pane" bind:this={queueElement} tabindex="-1">
    <DownloadManagerTable
      {entries}
      {thumbnails}
      {loading}
      {error}
      {acting}
      {selectedKey}
      onRefresh={load}
      onSelect={inspectDownload}
      onRemove={requestRemove}
    />
  </div>

  <Button
    type="button"
    variant="ghost"
    class="pane-splitter"
    role="separator"
    aria-label="Resize transfer details"
    aria-orientation="horizontal"
    aria-valuemin={15}
    aria-valuemax={85}
    aria-valuenow={Math.round(detailShare * 100)}
    title="Drag to resize details; double-click to reset"
    onpointerdown={startPaneResize}
    onkeydown={nudgePaneResize}
    ondblclick={resetPaneResize}
  >
    <span class="splitter-grip" aria-hidden="true"><GripHorizontal class="h-3.5 w-3.5" /></span>
  </Button>

  <section bind:this={inspectorElement} class="download-inspector" aria-label="Selected download details">
    <div class="mobile-inspector-navigation">
      <Button bind:ref={backButton} variant="ghost" onclick={returnToQueue}>
        <ArrowLeft data-icon="inline-start" /> Back to downloads
      </Button>
    </div>
    {#if selectedNode}
      <DownloadGroupInspector
        node={selectedNode}
        entries={selectedNodeEntries}
        href={selectedNodeHref}
        onSelectItem={inspectDownload}
      />
    {:else if selectedEntry}
      <header class="inspector-header">
        <div class="inspector-identity">
          <span class="inspector-artwork">
            <EntityThumbnailView
              card={{ ...selectedEntry.item.thumbnail, aspectRatio: "square" }}
              mediaOnly
              interactive={false}
              hoverPreviewsEnabled={false}
              showWantedBadge={false}
              showBadges={false}
              artworkReactive
              imageFetchPriority="high"
            />
          </span>
          <span class="inspector-copy">
            <span class="inspector-kicker">Selected transfer</span>
            <strong>{selectedEntry.item.title}</strong>
            {#if selectedEntry.item.subtitle}<span>{selectedEntry.item.subtitle}</span>{/if}
          </span>
          <Badge variant={selectedEntry.item.tone === "failed" ? "error" : selectedEntry.item.tone === "attention" ? "warning" : "accent"}>
            {selectedEntry.item.statusLabel}
          </Badge>
        </div>
        <div class="inspector-actions">
          {#if selectedEntry.item.href}
            <Button variant="secondary" size="sm" onclick={openSelectedEntity}>
              <ExternalLink class="h-3.5 w-3.5" /> Open entity
            </Button>
          {/if}
          {#if selectedEntry.item.selectable !== false}
            <Button variant="danger" size="sm" disabled={acting} onclick={() => requestRemove([selectedEntry.item.id])}>
              <Trash2 class="h-3.5 w-3.5" /> Remove
            </Button>
          {/if}
        </div>
      </header>

      <div class="inspector-detail">
        {#key selectedEntry.item.id}
          <AcquisitionPanel
            embedded
            acquisitionId={selectedEntry.item.id}
            onCancelled={() => load()}
            onImported={() => load()}
            onReset={() => load()}
          />
        {/key}
      </div>
    {:else if loading}
      <Empty.Root class="min-h-0 flex-1 rounded-none border-0 p-6" aria-busy="true">
        <Empty.Header>
          <Empty.Media variant="icon"><HardDriveDownload /></Empty.Media>
          <Empty.Title>Loading transfer details…</Empty.Title>
        </Empty.Header>
      </Empty.Root>
    {:else}
      <Empty.Root class="min-h-0 flex-1 rounded-none border-0 p-6">
        <Empty.Header>
          <Empty.Media variant="icon"><HardDriveDownload /></Empty.Media>
          <Empty.Title>No transfer selected</Empty.Title>
          <Empty.Description>Select a download to inspect its controls, files, peers, and history.</Empty.Description>
        </Empty.Header>
      </Empty.Root>
    {/if}
  </section>
</div>

<ConfirmDialog
  open={confirmOpen}
  title={`Remove ${removeCount} download${removeCount === 1 ? "" : "s"}?`}
  message={`This removes the selected ${removeCount === 1 ? "download" : "downloads"}, deletes associated transfer data when reachable, and clears any interrupted import state and partial files. Monitored items stay Wanted and start again with a clean search; use Unmonitor or Remove wanted when you mean to stop tracking them.`}
  confirmLabel="Remove"
  danger
  onConfirm={removeSelected}
  onClose={() => {
    confirmOpen = false;
    pendingRemoveIds = [];
  }}
/>

<style>
  .downloads-workbench {
    display: grid;
    grid-template-rows: var(--download-pane-rows);
    width: 100%;
    height: 100%;
    min-width: 0;
    min-height: 0;
  }
  .queue-pane { container: download-list / inline-size; display: grid; min-width: 0; min-height: 0; }
  .queue-pane:focus { outline: none; }
  .mobile-inspector-navigation { display: none; }
  .downloads-workbench.is-resizing { cursor: row-resize; user-select: none; }
  :global(.pane-splitter) {
    position: relative;
    z-index: 6;
    display: grid;
    width: 100%;
    height: 0.75rem;
    min-height: 0;
    place-items: center;
    padding: 0;
    border: 0;
    border-inline: 1px solid var(--color-border-subtle);
    border-radius: 0;
    background: rgb(10 10 11 / 0.98);
    color: var(--color-text-disabled);
    cursor: row-resize;
    touch-action: none;
  }
  :global(.pane-splitter)::before {
    position: absolute;
    inset-inline: 0;
    top: 50%;
    height: 1px;
    background: var(--color-border-default);
    content: "";
  }
  :global(.pane-splitter:hover),
  :global(.pane-splitter:focus-visible),
  .downloads-workbench.is-resizing :global(.pane-splitter) {
    color: var(--color-text-secondary);
    background: color-mix(in srgb, var(--color-accent-500) 7%, rgb(10 10 11));
  }
  .splitter-grip {
    position: relative;
    z-index: 1;
    display: grid;
    width: 2rem;
    height: 0.75rem;
    place-items: center;
    background: rgb(10 10 11 / 0.98);
  }
  .download-inspector {
    display: flex;
    min-height: 0;
    flex-direction: column;
    overflow: hidden;
    border: 1px solid var(--color-border-subtle);
    border-top-color: var(--color-border-default);
    border-radius: 0 0 var(--radius-md, 8px) var(--radius-md, 8px);
    background:
      radial-gradient(circle at 0 0, rgb(255 255 255 / 0.025), transparent 26rem),
      rgb(8 8 9 / 0.94);
    box-shadow: 0 18px 40px rgb(0 0 0 / 0.22);
  }
  .inspector-header { display: flex; flex-shrink: 0; min-height: 4.4rem; align-items: center; justify-content: space-between; gap: 1rem; padding: 0.7rem 0.9rem; border-bottom: 1px solid var(--color-border-subtle); background: rgb(255 255 255 / 0.012); }
  .inspector-identity { display: flex; min-width: 0; align-items: center; gap: 0.7rem; }
  .inspector-artwork { flex: 0 0 2.8rem; width: 2.8rem; overflow: hidden; border-radius: var(--radius-xs, 4px); box-shadow: 0 0 0 1px var(--color-border-default), 0 7px 18px rgb(0 0 0 / 0.32); }
  .inspector-artwork :global(.media) { border: 0; border-radius: var(--radius-xs, 4px); box-shadow: none; }
  .inspector-copy { display: flex; min-width: 0; flex-direction: column; gap: 0.08rem; }
  .inspector-copy strong { overflow-wrap: anywhere; color: var(--color-text-primary); font-family: var(--font-heading, "Geist", sans-serif); font-size: 1rem; font-weight: 600; }
  .inspector-copy > span:last-child { overflow: hidden; color: var(--color-text-muted); font-size: 0.7rem; text-overflow: ellipsis; white-space: nowrap; }
  .inspector-kicker { color: var(--color-text-muted); font-family: var(--font-mono, "JetBrains Mono", monospace); font-size: 0.58rem !important; letter-spacing: 0.1em; text-transform: uppercase; }
  .inspector-actions { display: flex; flex: 0 0 auto; align-items: center; gap: 0.45rem; }
  .inspector-detail { min-width: 0; min-height: 0; flex: 1 1 auto; overflow: auto; padding: 1rem; }
  @media (max-width: 640px), (max-height: 42rem) {
    .downloads-workbench { grid-template-rows: minmax(0, 1fr); }
    :global(.pane-splitter), .download-inspector { display: none; }
    .is-inspecting .queue-pane { display: none; }
    .is-inspecting .download-inspector { display: flex; overflow: auto; border-radius: var(--radius-md); }
    .mobile-inspector-navigation { display: flex; flex: none; padding: calc(var(--spacing) * 2); border-bottom: 1px solid var(--color-border-subtle); }
    .inspector-header { flex: none; align-items: stretch; flex-direction: column; padding: calc(var(--spacing) * 3); gap: calc(var(--spacing) * 3); }
    .inspector-identity { display: grid; grid-template-columns: auto minmax(0, 1fr); }
    .inspector-identity > :global([data-slot="badge"]) { grid-column: 2; justify-self: start; }
    .inspector-artwork { grid-row: span 2; }
    .inspector-copy strong { white-space: normal; overflow-wrap: anywhere; }
    .inspector-actions { width: 100%; flex-wrap: wrap; gap: var(--spacing-control-gap); }
    .inspector-actions :global(button) { flex: 1; }
    .inspector-detail { flex: none; overflow: visible; padding: calc(var(--spacing) * 3); }
  }
</style>
