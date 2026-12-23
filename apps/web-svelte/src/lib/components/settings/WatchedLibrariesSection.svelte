<script lang="ts">
  import { page } from "$app/state";
  import { invalidateAll } from "$app/navigation";
  import { ChevronLeft, FolderOpen, ListChecks, Loader2, Plus } from "@lucide/svelte";
  import { TextInput, Button, Panel, SearchInput, buttonVariants } from "@prismedia/ui-svelte";
  import {
    browseLibraryPath,
    createLibraryRoot,
    deleteLibraryRoot,
    updateLibraryRoot,
    type LibraryBrowse,
    type LibraryRoot,
  } from "$lib/api/settings";
  import { fetchStorageIssues } from "$lib/api/attention";
  import type { AttentionStorageIssue } from "$lib/api/generated/model";
  import { createJob } from "$lib/api/jobs";
  import { JOB_TYPE } from "$lib/api/generated/codes";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import { useSession } from "$lib/stores/session.svelte";
  import { rescanFileRoot } from "$lib/api/files";
  import LibraryRescanDialog from "$lib/components/files/LibraryRescanDialog.svelte";
  import ConfirmDialog from "$lib/components/entities/ConfirmDialog.svelte";
  import StatePlaceholder from "$lib/components/StatePlaceholder.svelte";
  import LibraryAccessDialog from "./LibraryAccessDialog.svelte";
  import LibraryCard, { type LibraryFlag } from "./LibraryCard.svelte";
  import { entityTerms } from "$lib/terminology";
  import ToggleCard from "./ToggleCard.svelte";
  import ProviderLibraryDialog from "./ProviderLibraryDialog.svelte";

  interface Props {
    roots: LibraryRoot[];
    onRootsChanged: () => void | Promise<void>;
    onError: (msg: string) => void;
    onMessage: (msg: string) => void;
  }

  let { roots = $bindable(), onRootsChanged, onError, onMessage }: Props = $props();

  const session = useSession();
  let accessDialogRoot = $state<LibraryRoot | null>(null);
  let removeDialogRoot = $state<LibraryRoot | null>(null);
  let scanRoot = $state.raw<LibraryRoot | null>(null);
  let scanningRootId = $state<string | null>(null);

  const nsfw = useNsfw();

  let search = $state("");
  let issues = $state.raw<Map<string, AttentionStorageIssue>>(new Map());
  let storageFailed = $state(false);
  let storageRefresh = $state(0);
  let loading = $state(false);
  let browser = $state<LibraryBrowse | null>(null);
  let browserVisible = $state(false);
  let addingRoot = $state(false);
  let newRootPath = $state("");
  let newRootLabel = $state("");
  let newRootRecursive = $state(true);
  let newRootScanVideos = $state(true);
  let newRootScanImages = $state(true);
  let newRootScanAudio = $state(true);
  let newRootScanBooks = $state(false);
  let newRootIsNsfw = $state(false);
  let newRootAutoIdentify = $state(true);

  const rootsVisible = $derived.by(() => {
    if (nsfw.mode === "off") return roots.filter((r) => !r.isNsfw);
    return roots;
  });

  const canCheckStorage = $derived(session.isAdmin && rootsVisible.some(root => root.enabled));
  const query = $derived(search.trim().toLocaleLowerCase());
  const filtered = $derived(!query ? rootsVisible : rootsVisible.filter(root =>
    [root.label, root.path, root.externalOrigin?.connectionName, root.externalOrigin?.remotePath]
      .some(value => value?.toLocaleLowerCase().includes(query))));

  $effect(() => {
    // A fresh link from Needs attention should always reveal its folder.
    if (page.url.hash.startsWith("#library-")) search = "";
  });

  $effect(() => {
    issues = new Map();
    storageFailed = false;
    if (!canCheckStorage) return;
    void storageRefresh;
    const controller = new AbortController();
    const { signal } = controller;
    void fetchStorageIssues(nsfw.mode === "off", signal).then(result => {
      if (!signal.aborted) issues = new Map(result.map(issue => [issue.libraryRootId, issue]));
    }).catch(() => {
      if (!signal.aborted) storageFailed = true;
    });
    return () => controller.abort();
  });

  $effect(() => {
    if (scanRoot && (!session.isAdmin || !rootsVisible.some(root => root.id === scanRoot?.id))) {
      scanRoot = null;
    }
  });

  async function openBrowser(targetPath?: string) {
    try {
      const response = await browseLibraryPath(targetPath);
      browser = response;
      browserVisible = true;
      newRootPath = response.path;
    } catch (err) {
      onError(err instanceof Error ? err.message : "Failed to browse folders");
    }
  }

  async function reloadFolders() {
    search = "";
    await onRootsChanged();
    storageRefresh++;
  }

  async function handleAddRoot() {
    if (!newRootPath.trim()) {
      onError("Choose a folder before adding a library root.");
      return;
    }
    addingRoot = true;
    try {
      await createLibraryRoot({
        path: newRootPath,
        label: newRootLabel || undefined,
        recursive: newRootRecursive,
        scanVideos: newRootScanVideos,
        scanImages: newRootScanImages,
        scanAudio: newRootScanAudio,
        scanBooks: newRootScanBooks,
        isNsfw: newRootIsNsfw,
        autoIdentify: newRootAutoIdentify,
      });
      onMessage("Library root added.");
      newRootPath = "";
      newRootLabel = "";
      newRootIsNsfw = false;
      newRootAutoIdentify = true;
      browserVisible = false;
      await reloadFolders();
      await invalidateAll();
      await createJob(JOB_TYPE.scanLibrary);
    } catch (err) {
      onError(err instanceof Error ? err.message : "Failed to add library root");
    } finally {
      addingRoot = false;
    }
  }

  /** Flips one library switch optimistically, restoring it when the server refuses. */
  async function handleToggle(root: LibraryRoot, flag: LibraryFlag) {
    const next = !root[flag];
    const apply = (value: boolean) =>
      (roots = roots.map((entry) => (entry.id === root.id ? { ...entry, [flag]: value } : entry)));
    apply(next);
    try {
      await updateLibraryRoot(root.id, { [flag]: next });
      if (flag === "enabled" || flag === "isNsfw") storageRefresh++;
      await invalidateAll();
    } catch (err) {
      apply(!next);
      onError(err instanceof Error ? err.message : "Failed to update library");
    }
  }

  function requestScan(root: LibraryRoot) {
    if (root.isReadOnly) void handleScanRoot(root);
    else scanRoot = root;
  }

  async function handleScanRoot(root: LibraryRoot) {
    scanningRootId = root.id;
    try {
      await rescanFileRoot({ rootId: root.id, path: null });
      onMessage(`Scanning ${root.label}.`);
    } catch (err) {
      onError(err instanceof Error ? err.message : "Failed to start the scan");
    } finally {
      scanningRootId = null;
    }
  }

  async function handleDeleteRoot(root: LibraryRoot) {
    try {
      await deleteLibraryRoot(root.id);
      onMessage(`Removed ${root.label}.`);
      await onRootsChanged();
      await invalidateAll();
    } catch (err) {
      onError(err instanceof Error ? err.message : "Failed to remove root");
    } finally {
      removeDialogRoot = null;
    }
  }
</script>

<Panel>
  <div class="space-y-4 p-3 sm:p-4">
  <div class="flex flex-wrap items-center justify-end gap-3">
    {#if rootsVisible.length}
      <div class="min-w-0 flex-[1_1_16rem]">
        <SearchInput bind:value={search} ariaLabel="Filter libraries" placeholder="Filter by name, path or provider" />
      </div>
    {/if}
    <div class="flex flex-wrap items-center gap-2">
      {#if session.isAdmin}<ProviderLibraryDialog {roots} onComplete={reloadFolders} {onError} {onMessage} />{/if}
      <Button
        type="button"
        variant="primary"
        size="sm"
        onclick={() => void openBrowser(browser?.path)}
      >
        <Plus class="h-3.5 w-3.5" />
        Browse Folder
      </Button>
    </div>
  </div>

  {#if rootsVisible.length}
    <div class="flex flex-wrap items-center justify-between gap-x-4 gap-y-1">
      <span class="text-sm text-text-secondary" role="status">
        {filtered.length} {filtered.length === 1 ? "folder" : "folders"} · {filtered.filter(root => root.enabled).length} enabled
      </span>
      {#if session.isAdmin}
        <a class={buttonVariants({ variant: "ghost", size: "sm" })} href="/attention">
          <ListChecks aria-hidden="true" />Needs attention
        </a>
      {/if}
    </div>
    {#if storageFailed}
      <p role="status" class="text-sm text-text-secondary">Couldn’t check folder access. Open Needs attention to try again.</p>
    {/if}
  {/if}
  {#if browserVisible}
    <div class="surface-card no-lift space-y-4 border-border-accent/30 p-4">
      <div class="surface-well p-3 border border-border-subtle">
        <div class="mb-3 flex items-center gap-2">
          <Button variant="outline" size="sm"
            type="button"
            onclick={() => void openBrowser(browser?.parentPath ?? browser?.path)}
            disabled={!browser?.parentPath}
            class="flex items-center gap-1 flex-shrink-0 px-2.5 py-1.5 text-xs font-medium disabled:opacity-40 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent-500/25"
          >
            <ChevronLeft class="h-3.5 w-3.5" />
            Up
          </Button>
          <div
            class="flex-1 overflow-x-auto scrollbar-hidden rounded-xs border border-border-subtle bg-surface-1 px-3 py-1.5 shadow-well"
          >
            <span class="whitespace-nowrap text-mono-sm text-text-accent">
              {browser?.path ?? "Loading..."}
            </span>
          </div>
        </div>
        <div
          class="scrollbar-hidden grid max-h-[260px] gap-1.5 overflow-y-auto md:grid-cols-2"
        >
          {#if browser}
            {#each browser.directories as directory (directory.path)}
              <Button variant="outline" size="sm"
                type="button"
                class="surface-card px-3 py-2 text-left flex items-center gap-3 group hover:border-border-accent/50 transition-colors h-auto whitespace-normal"
                onclick={() => void openBrowser(directory.path)}
              >
                <FolderOpen
                  class="h-4 w-4 text-text-disabled group-hover:text-text-accent transition-colors flex-shrink-0"
                />
                <div class="min-w-0 flex-1">
                  <p
                    class="truncate text-[0.75rem] font-medium group-hover:text-text-primary transition-colors"
                  >
                    {directory.name}
                  </p>
                </div>
              </Button>
            {/each}
            {#if browser.directories.length === 0}
              <p
                class="empty-rack-slot col-span-full py-6 text-center text-xs text-text-disabled"
              >
                No child directories found.
              </p>
            {/if}
          {/if}
        </div>
      </div>

      <div class="space-y-3">
        <div class="flex flex-col gap-1.5">
          <label class="control-label" for="new-root-label">Label (optional)</label>
          <TextInput
            id="new-root-label"
            class="w-full max-w-md py-1.5 text-sm"
            bind:value={newRootLabel}
            placeholder={`Primary ${entityTerms.videos.toLowerCase()}`}
          />
        </div>

        <div class="space-y-2" role="group" aria-labelledby="library-options-heading">
          <div id="library-options-heading" class="control-label">Library Options</div>
          <div class="grid gap-2 md:grid-cols-2 lg:grid-cols-3">
            <ToggleCard
              label="Recursive"
              description="Scan all subfolders"
              checked={newRootRecursive}
              onChange={(v) => (newRootRecursive = v)}
            />
            <ToggleCard
              label="Videos"
              description="Scan video files"
              checked={newRootScanVideos}
              onChange={(v) => (newRootScanVideos = v)}
            />
            <ToggleCard
              label="Images"
              description="Scan image files"
              checked={newRootScanImages}
              onChange={(v) => (newRootScanImages = v)}
            />
            <ToggleCard
              label="Audio"
              description="Scan audio files"
              checked={newRootScanAudio}
              onChange={(v) => (newRootScanAudio = v)}
            />
            <ToggleCard
              label="Books & comics"
              description="Scan ebooks, audiobooks, comic archives and loose comic pages"
              checked={newRootScanBooks}
              onChange={(v) => (newRootScanBooks = v)}
            />
            {#if session.allowNsfw}
              <ToggleCard
                label="NSFW"
                description="Mark content as adult"
                checked={newRootIsNsfw}
                onChange={(v) => (newRootIsNsfw = v)}
              />
            {/if}
            <ToggleCard
              label="Auto Identify"
              description="Include in automatic identification"
              checked={newRootAutoIdentify}
              onChange={(v) => (newRootAutoIdentify = v)}
            />
          </div>
        </div>

        <div class="flex items-center gap-3 pt-2">
          <Button
            type="button"
            variant="primary"
            size="sm"
            onclick={() => void handleAddRoot()}
            disabled={addingRoot || !newRootPath}
            class="gap-1.5 px-4 py-2 text-xs"
          >
            {#if addingRoot}
              <Loader2 class="h-3.5 w-3.5 shrink-0 animate-spin" />
            {:else}
              <Plus class="h-3.5 w-3.5" />
            {/if}
            {addingRoot ? "Adding..." : "Add Library"}
          </Button>
          <Button
            type="button"
            variant="ghost"
            size="sm"
            onclick={() => {
              browserVisible = false;
              newRootPath = "";
              newRootLabel = "";
            }}
            class="px-3 py-2 text-xs"
          >
            Cancel
          </Button>
        </div>
      </div>
    </div>
  {/if}

  {#if loading}
    <StatePlaceholder icon={FolderOpen} title="Loading libraries" busy />
  {:else if roots.length === 0}
    <StatePlaceholder icon={FolderOpen} title="No libraries yet" />
  {:else if rootsVisible.length === 0}
    <StatePlaceholder icon={FolderOpen} title="No libraries to show" />
  {:else if !filtered.length}
    <StatePlaceholder icon={FolderOpen} title="No matching folders">
      <Button variant="outline" size="sm" onclick={() => { search = ""; }}>Show all libraries</Button>
    </StatePlaceholder>
  {:else}
    <div class="grid gap-3 grid-cols-[repeat(auto-fit,minmax(min(100%,19rem),1fr))]">
      {#each filtered as root (root.id)}
        <LibraryCard
          {root}
          issue={issues.get(root.id)}
          scanning={scanningRootId === root.id}
          canManageAccess={session.isAdmin}
          showNsfw={session.allowNsfw}
          onToggle={(target, flag) => void handleToggle(target, flag)}
          onScan={session.isAdmin ? requestScan : undefined}
          onAccess={(target) => (accessDialogRoot = target)}
          onRemove={(target) => (removeDialogRoot = target)}
        />
      {/each}
    </div>
  {/if}
  </div>
</Panel>

{#if accessDialogRoot}
  <LibraryAccessDialog
    open={accessDialogRoot !== null}
    rootId={accessDialogRoot.id}
    rootLabel={accessDialogRoot.label}
    onSaved={() => {
      onMessage("Library access saved.");
      accessDialogRoot = null;
    }}
    onClose={() => (accessDialogRoot = null)}
  />
{/if}

{#if scanRoot}
  {@const root = scanRoot}
  <LibraryRescanDialog rootId={root.id} label={root.label}
    onConfirm={() => handleScanRoot(root)} onClose={() => (scanRoot = null)} />
{/if}

<ConfirmDialog
  open={removeDialogRoot !== null}
  title="Remove {removeDialogRoot?.label ?? 'library'}"
  message="Its items leave Prismedia. Files on disk stay where they are."
  confirmLabel="Remove"
  danger
  onConfirm={() => (removeDialogRoot ? handleDeleteRoot(removeDialogRoot) : undefined)}
  onClose={() => (removeDialogRoot = null)}
/>
