<script lang="ts">
  import { onMount } from "svelte";
  import { X } from "@lucide/svelte";
  import { Alert, Button } from "@prismedia/ui-svelte";
  import { goto } from "$app/navigation";
  import { page } from "$app/state";
  import FileDetailPane from "$lib/components/files/FileDetailPane.svelte";
  import FileDownloadStatus from "$lib/components/files/FileDownloadStatus.svelte";
  import FileTreePane from "$lib/components/files/FileTreePane.svelte";
  import ConfirmDialog from "$lib/components/entities/ConfirmDialog.svelte";
  import NameInputDialog from "$lib/components/entities/NameInputDialog.svelte";
  import {
    createFileFolder as apiCreateFileFolder,
    deleteFile as apiDeleteFile,
    excludeFile as apiExcludeFile,
    fetchFileChildren,
    fetchFileDetail,
    fetchFileRoots,
    fileArchiveDownloadUrl,
    fileDownloadUrl,
    moveFile as apiMoveFile,
    prepareFolderArchiveDownload,
    renameFile as apiRenameFile,
    removeFileExclusion as apiRemoveFileExclusion,
    rescanFileRoot as apiRescanFileRoot,
    uploadFiles as apiUploadFiles,
    type FileDetail,
    type FileRoot,
    type FileUploadItem,
  } from "$lib/api/files";
  import { FILE_ENTRY_KIND, PROBLEM_CODE } from "$lib/api/generated/codes";
  import { ApiError } from "$lib/api/orval-fetch";
  import { refreshEntity } from "$lib/api/entities";
  import { collectDroppedFiles } from "$lib/files/dropped-files";
  import { fileContextActions, libraryRescanConfirmation, type FileActionId } from "$lib/files/file-actions";
  import {
    createFileTreeRegistry,
    fileTreeRootPath,
    reconcileFileTreeEntries,
    type FileTreeNodeMeta,
    upsertFileTreeEntries,
  } from "$lib/files/file-tree-state";
  import { useNsfw } from "$lib/nsfw/store.svelte";

  interface PendingNameDialog {
    title: string;
    initialValue?: string;
    confirmLabel: string;
    onConfirm: (value: string) => Promise<void>;
  }

  interface PendingConfirmation {
    title: string;
    message: string;
    confirmLabel: string;
    danger?: boolean;
    onConfirm: () => Promise<void>;
  }

  interface DownloadActivity {
    fileName: string;
    message: string;
    detail: string;
    progressPercent: number | null;
  }

  let roots = $state<FileRoot[]>([]);
  let registry = $state(new Map<string, FileTreeNodeMeta>());
  let treePaths = $state<string[]>([]);
  let loadedKeys = $state(new Set<string>());
  let selectedTreePath = $state<string | null>(null);
  let detail = $state<FileDetail | null>(null);
  let treeSearch = $state("");
  let loadingTree = $state(false);
  let loadingDetail = $state(false);
  let error = $state<string | null>(null);
  let mobileDetail = $state(false);
  let treeWidthPx = $state(320);
  let resizing = $state(false);
  let syncedQueryKey = "";
  let lastNsfwMode = $state<string | null>(null);
  let pendingNameDialog = $state<PendingNameDialog | null>(null);
  let pendingConfirmation = $state<PendingConfirmation | null>(null);
  let downloadActivity = $state<DownloadActivity | null>(null);
  const nsfw = useNsfw();

  const selectedMeta = $derived(selectedTreePath ? registry.get(selectedTreePath) ?? null : null);

  function loadedKey(meta: Pick<FileTreeNodeMeta, "rootId" | "path">): string {
    return `${meta.rootId}:${meta.path}`;
  }

  function parentPath(path: string): string {
    return path.split("/").filter(Boolean).slice(0, -1).join("/");
  }

  function basename(path: string): string {
    return path.split("/").filter(Boolean).at(-1) ?? path;
  }

  function directoryTarget(meta: FileTreeNodeMeta | null): FileTreeNodeMeta | null {
    if (!meta) return roots[0] ? registry.get(`${fileTreeRootPath(roots[0], roots)}/`) ?? null : null;
    if (meta.kind === "directory") return meta;
    const parent = parentPath(meta.path);
    return [...registry.values()].find((candidate) => candidate.rootId === meta.rootId && candidate.path === parent) ?? meta;
  }

  async function loadRoots(): Promise<void> {
    loadingTree = true;
    error = null;
    try {
      const response = await fetchFileRoots();
      roots = response.roots;
      const nextRegistry = createFileTreeRegistry(roots);
      const rootTreePaths = roots.map((r) => `${fileTreeRootPath(r, roots)}/`);
      const allPaths = [...rootTreePaths];
      const nextLoadedKeys = new Set<string>();

      const results = await Promise.allSettled(roots.map(async (root) => {
        const rootTreePath = `${fileTreeRootPath(root, roots)}/`;
        const children = await fetchFileChildren(root.id, "");
        return { rootTreePath, root, children };
      }));

      for (const result of results) {
        if (result.status !== "fulfilled") continue;
        const { rootTreePath, root, children } = result.value;
        const childPaths = upsertFileTreeEntries(nextRegistry, rootTreePath, children.entries);
        allPaths.push(...childPaths);
        nextLoadedKeys.add(`${root.id}:`);
      }

      registry = nextRegistry;
      treePaths = [...new Set(allPaths)];
      loadedKeys = nextLoadedKeys;
    } catch (loadError) {
      error = loadError instanceof Error ? loadError.message : "Failed to load watched roots";
    } finally {
      loadingTree = false;
    }
  }

  async function loadChildren(meta: FileTreeNodeMeta): Promise<void> {
    const key = loadedKey(meta);
    if (loadedKeys.has(key)) return;
    loadingTree = true;
    try {
      const response = await fetchFileChildren(meta.rootId, meta.path);
      const rootTreePath = [...registry.values()].find((candidate) => candidate.rootId === meta.rootId && candidate.path === "")?.treePath;
      if (!rootTreePath) return;
      const nextRegistry = new Map(registry);
      const reconciled = reconcileFileTreeEntries(nextRegistry, treePaths, loadedKeys, rootTreePath, meta, response.entries);
      const childPaths = reconciled.childPaths;
      registry = nextRegistry;
      treePaths = reconciled.treePaths;
      loadedKeys = new Set([...reconciled.loadedKeys, key]);
    } catch (loadError) {
      error = loadError instanceof Error ? loadError.message : "Failed to load folder";
    } finally {
      loadingTree = false;
    }
  }

  // A library root's details list every entity below it and can take several seconds, so a
  // slow, older request can finish after a newer one. Only the latest request may update the pane.
  let detailRequestId = 0;

  async function loadDetail(meta: FileTreeNodeMeta): Promise<void> {
    const requestId = ++detailRequestId;
    loadingDetail = true;
    error = null;
    try {
      const result = await fetchFileDetail(meta.rootId, meta.path);
      if (requestId !== detailRequestId) return;
      detail = result;
    } catch (loadError) {
      if (requestId !== detailRequestId) return;
      detail = null;
      error = loadError instanceof Error ? loadError.message : "Failed to load file details";
    } finally {
      if (requestId === detailRequestId) loadingDetail = false;
    }
  }

  async function selectTreePath(treePath: string, options: { replaceUrl?: boolean; showDetail?: boolean } = {}): Promise<void> {
    const meta = registry.get(treePath);
    if (!meta) return;
    // One click reports the selection twice (the tree's selection event and the row-click
    // bridge). Don't reload a folder that is already selected.
    if (treePath === selectedTreePath) {
      if (meta.kind === "file" && (options.showDetail ?? true)) mobileDetail = true;
      return;
    }
    selectedTreePath = treePath;

    const params = new URLSearchParams({ rootId: meta.rootId });
    if (meta.path) params.set("path", meta.path);
    // This selection already matches the address it is about to set, so the address watcher
    // below doesn't need to select (and reload) the same folder a second time.
    syncedQueryKey = `${meta.rootId}:${meta.path}`;
    await goto(`/files?${params.toString()}`, { replaceState: options.replaceUrl ?? false, noScroll: true, keepFocus: true });

    if (meta.kind === "file" && (options.showDetail ?? true)) mobileDetail = true;
    await loadDetail(meta);
  }

  async function refreshSelected(): Promise<void> {
    const selected = selectedMeta;
    if (!selected) return;
    const target = selected.kind === "directory" ? selected : directoryTarget(selected);
    if (target) {
      const nextLoaded = new Set(loadedKeys);
      nextLoaded.delete(loadedKey(target));
      loadedKeys = nextLoaded;
      await loadChildren(target);
    }
    await loadDetail(selected);
  }

  function createFolder(meta: FileTreeNodeMeta): void {
    pendingNameDialog = {
      title: "New folder",
      confirmLabel: "Create folder",
      onConfirm: async (name) => {
        await apiCreateFileFolder({ rootId: meta.rootId, parentPath: meta.path, name });
        await refreshSelected();
      },
    };
  }

  async function renameFile(meta: FileTreeNodeMeta, proposedName?: string): Promise<void> {
    if (meta.isReadOnly) { error = "This library is read-only."; return; }
    if (!meta.path) {
      error = "Library roots cannot be renamed here.";
      return;
    }

    const applyRename = async (name: string) => {
      if (name === meta.name) return;
      await apiRenameFile({ rootId: meta.rootId, path: meta.path, name });
      const parent = directoryTarget({ ...meta, kind: "file" });
      if (parent) loadedKeys = new Set([...loadedKeys].filter((key) => key !== loadedKey(parent)));
      selectedTreePath = null;
      await loadRoots();
    };

    if (proposedName != null) {
      const trimmed = proposedName.trim();
      if (trimmed) await applyRename(trimmed);
      return;
    }

    pendingNameDialog = {
      title: `Rename ${meta.name}`,
      initialValue: meta.name,
      confirmLabel: "Rename",
      onConfirm: applyRename,
    };
  }

  async function moveFile(meta: FileTreeNodeMeta, targetDirectoryTreePath?: string | null): Promise<void> {
    if (!meta.path) {
      error = "Library roots cannot be moved here.";
      return;
    }
    const targetDirectory = targetDirectoryTreePath ? registry.get(targetDirectoryTreePath) : null;
    if (meta.isReadOnly || targetDirectory?.isReadOnly) { error = "Externally managed library files cannot be moved here."; return; }
    const defaultPath = targetDirectory
      ? [targetDirectory.path, basename(meta.path)].filter(Boolean).join("/")
      : meta.path;
    const applyMove = async (targetPath: string) => {
      if (targetPath === meta.path) return;
      await apiMoveFile({
        sourceRootId: meta.rootId,
        sourcePath: meta.path,
        targetRootId: targetDirectory?.rootId ?? meta.rootId,
        targetPath,
      });
      selectedTreePath = null;
      await loadRoots();
    };

    if (targetDirectory) {
      await applyMove(defaultPath);
      return;
    }

    pendingNameDialog = {
      title: `Move ${meta.name}`,
      initialValue: defaultPath,
      confirmLabel: "Move",
      onConfirm: applyMove,
    };
  }

  async function deleteFile(meta: FileTreeNodeMeta): Promise<void> {
    if (!meta.path) {
      error = "Library roots cannot be deleted here.";
      return;
    }
    const message =
      meta.kind === "directory"
        ? `Permanently delete ${meta.name} and everything inside it?`
        : `Permanently delete ${meta.name}?`;
    pendingConfirmation = {
      title: `Delete ${meta.name}?`,
      message,
      confirmLabel: "Delete permanently",
      danger: true,
      onConfirm: async () => {
        await apiDeleteFile(meta.rootId, meta.path);
        selectedTreePath = null;
        detail = null;
        await loadRoots();
      },
    };
  }

  async function rescan(meta: FileTreeNodeMeta): Promise<void> {
    const linkedEntities = detail?.linkedEntities ?? [];
    await apiRescanFileRoot({ rootId: meta.rootId, path: meta.path || null });
    if (linkedEntities.length) {
      await Promise.allSettled(
        linkedEntities.map((linked) => refreshEntity(linked.entityId)),
      );
    }
    await refreshSelected();
  }

  async function excludePath(meta: FileTreeNodeMeta): Promise<void> {
    if (!meta.path) {
      error = "Library roots cannot be excluded here.";
      return;
    }
    await apiExcludeFile({ rootId: meta.rootId, path: meta.path });
    await refreshSelected();
  }

  async function removeExclusion(meta: FileTreeNodeMeta): Promise<void> {
    if (!meta.path) return;
    await apiRemoveFileExclusion({ rootId: meta.rootId, path: meta.path });
    await refreshSelected();
  }

  async function downloadEntry(meta: FileTreeNodeMeta): Promise<void> {
    if (meta.kind === FILE_ENTRY_KIND.file) {
      startBrowserDownload(fileDownloadUrl(meta.rootId, meta.path));
      return;
    }
    if (downloadActivity) return;

    downloadActivity = {
      fileName: `${meta.name}.zip`,
      message: "Collecting visible files…",
      detail: "The download will begin automatically when the archive is ready.",
      progressPercent: null,
    };

    try {
      const ready = await prepareFolderArchiveDownload(meta.rootId, meta.path, {
        onProgress: (preparation) => {
          const fileLabel = preparation.totalFiles === 1 ? "file" : "files";
          downloadActivity = {
            fileName: preparation.fileName,
            message: preparation.ready ? "Archive ready. Starting download…" : "Compressing folder…",
            detail: `${preparation.processedFiles.toLocaleString()} of ${preparation.totalFiles.toLocaleString()} ${fileLabel}`,
            progressPercent: preparation.progressPercent,
          };
        },
      });
      startBrowserDownload(fileArchiveDownloadUrl(ready.id));
      await new Promise((resolve) => window.setTimeout(resolve, 1_000));
    } finally {
      downloadActivity = null;
    }
  }

  function startBrowserDownload(url: string): void {
    const link = document.createElement("a");
    link.href = url;
    link.download = "";
    link.hidden = true;
    document.body.append(link);
    link.click();
    link.remove();
  }

  async function handleAction(action: FileActionId, treePath = selectedTreePath): Promise<void> {
    const meta = treePath ? registry.get(treePath) : null;
    if (!meta || !fileContextActions(meta.kind, meta.path === "", meta.excluded, meta.isReadOnly).some((choice) => choice.id === action)) return;
    try {
      if (action === "open") await selectTreePath(meta.treePath);
      if (action === "download") await downloadEntry(meta);
      if (action === "new-folder") await createFolder(meta.kind === "directory" ? meta : directoryTarget(meta)!);
      if (action === "upload") requestFolderUpload(meta);
      if (action === "rename") await renameFile(meta);
      if (action === "move") await moveFile(meta);
      if (action === "delete") await deleteFile(meta);
      if (action === "rescan") {
        if (meta.path || meta.isReadOnly) await rescan(meta);
        else pendingConfirmation = libraryRescanConfirmation(meta.name, () => rescan(meta));
      }
      if (action === "exclude") await excludePath(meta);
      if (action === "remove-exclusion") await removeExclusion(meta);
    } catch (operationError) {
      const message = operationError instanceof Error ? operationError.message : "File operation failed";
      error = message.includes("already exists")
        ? `${message} Choose a different name and try again.`
        : message;
    }
  }

  async function uploadItems(
    items: FileUploadItem[],
    target = directoryTarget(selectedMeta),
  ): Promise<void> {
    if (items.length === 0) return;
    error = null;
    if (!target) { error = "Nothing was uploaded because no folder is selected. Select a folder, then try again."; return; }
    if (target.isReadOnly) { error = "This library is managed by the connected application and is read-only."; return; }
    try {
      await apiUploadFiles(target.rootId, target.path, items);
      const nextLoaded = new Set(loadedKeys);
      nextLoaded.delete(loadedKey(target));
      loadedKeys = nextLoaded;
      await loadChildren(target);
      if (selectedMeta?.treePath === target.treePath) await loadDetail(target);
      else if (selectedMeta?.kind === "file") await loadDetail(target);
    } catch (uploadError) {
      // fetch rejects with a TypeError when the request never completed, with no usable message.
      const message = uploadError instanceof TypeError
        ? "The upload was interrupted. Check the connection and that the files are still available, then try again."
        : uploadError instanceof Error ? uploadError.message : "Upload failed";
      error = uploadError instanceof ApiError && uploadError.problemCode === PROBLEM_CODE.fileConflict
        ? `${message} Rename the incoming file or upload into a new folder.`
        : message;
    }
  }

  function uploadFileList(files: FileList | null, target = directoryTarget(selectedMeta)): void {
    if (!files?.length) return;
    void uploadItems(
      Array.from(files).map((file) => ({
        file,
        relativePath: (file as File & { webkitRelativePath?: string }).webkitRelativePath || file.name,
      })),
      target ?? undefined,
    );
  }

  // Hidden picker that backs the tree's "Upload files" action, letting a folder
  // be the upload target without first selecting it — handy on touch where
  // drag-and-drop isn't practical. The chosen folder is held until the picker
  // resolves because the native dialog is asynchronous.
  let folderUploadInput = $state<HTMLInputElement | null>(null);
  let folderUploadTarget: FileTreeNodeMeta | null = null;

  function requestFolderUpload(meta: FileTreeNodeMeta): void {
    const target = directoryTarget(meta);
    if (!target) return;
    folderUploadTarget = target;
    folderUploadInput?.click();
  }

  function onFolderUploadPicked(input: HTMLInputElement): void {
    const target = folderUploadTarget;
    folderUploadTarget = null;
    if (target) uploadFileList(input.files, target);
    // Clearing the input also empties its FileList, so the files must be taken first.
    input.value = "";
  }

  async function handleExternalDrop(dataTransfer: DataTransfer | null): Promise<void> {
    // Reading a large folder takes time, so keep the folder that was selected at the drop.
    const target = directoryTarget(selectedMeta);
    error = null;
    const { items, unreadablePaths } = await collectDroppedFiles(dataTransfer);
    if (unreadablePaths.length > 0) {
      const unreadable = unreadablePaths.length === 1
        ? `“${unreadablePaths[0]}”`
        : `${unreadablePaths.length.toLocaleString()} items, including “${unreadablePaths[0]}”,`;
      error = `Nothing was uploaded because ${unreadable} could not be read. Check file permissions, then drop again.`;
      return;
    }
    if (items.length === 0) {
      error = "Nothing was uploaded because the drop contained no files.";
      return;
    }
    await uploadItems(items, target);
  }

  $effect(() => {
    if (roots.length === 0) return;
    const rootId = page.url.searchParams.get("rootId");
    const path = page.url.searchParams.get("path") ?? "";
    const queryKey = `${rootId}:${path}`;
    if (!rootId || queryKey === syncedQueryKey) return;
    const root = roots.find((candidate) => candidate.id === rootId);
    if (!root) return;
    const rootTreePath = `${fileTreeRootPath(root, roots)}/`;
    // The roots arrive before the directory listings populate the tree.
    const rootMeta = registry.get(rootTreePath);
    if (!rootMeta) return;
    syncedQueryKey = queryKey;
    void (async () => {
      if (path && !registry.has(`${rootTreePath}${path}`)) await loadChildren(rootMeta);
      await selectTreePath(path ? `${rootTreePath}${path}` : rootTreePath, { replaceUrl: true, showDetail: false });
    })();
  });

  function onResizeStart(event: PointerEvent): void {
    event.preventDefault();
    resizing = true;
    const startX = event.clientX;
    const startWidth = treeWidthPx;

    function onMove(moveEvent: PointerEvent): void {
      const delta = moveEvent.clientX - startX;
      treeWidthPx = Math.max(200, Math.min(startWidth + delta, window.innerWidth * 0.6));
    }

    function onUp(): void {
      resizing = false;
      window.removeEventListener("pointermove", onMove);
      window.removeEventListener("pointerup", onUp);
    }

    window.addEventListener("pointermove", onMove);
    window.addEventListener("pointerup", onUp);
  }

  onMount(() => {
    lastNsfwMode = nsfw.mode;
    void loadRoots();
  });

  $effect(() => {
    if (lastNsfwMode === null || nsfw.mode === lastNsfwMode) return;
    lastNsfwMode = nsfw.mode;
    selectedTreePath = null;
    detail = null;
    registry = new Map();
    treePaths = [];
    loadedKeys = new Set();
    syncedQueryKey = "";
    void loadRoots();
  });
</script>

<svelte:head>
  <title>Files · Prismedia</title>
</svelte:head>

<main
  class:show-detail={mobileDetail}
  class:resizing
  class:has-error={error !== null}
  class="files-page"
  style:--tree-width="{treeWidthPx}px"
>
  {#if error}
    <div class="page-error">
      <Alert.Root variant="destructive">
        <Alert.Description class="[overflow-wrap:anywhere]">{error}</Alert.Description>
        <Alert.Action>
          <Button variant="ghost" size="icon-sm" type="button" aria-label="Dismiss error" onclick={() => (error = null)}>
            <X class="h-3.5 w-3.5" />
          </Button>
        </Alert.Action>
      </Alert.Root>
    </div>
  {/if}

  <FileTreePane
    paths={treePaths}
    {registry}
    {loadedKeys}
    selectedPath={selectedTreePath}
    search={treeSearch}
    loading={loadingTree}
    onSearch={(value) => (treeSearch = value)}
    onSelect={(treePath) => void selectTreePath(treePath)}
    onExpand={(meta) => void loadChildren(meta)}
    onMove={(source, target) => void moveFile(registry.get(source)!, target)}
    onRename={(treePath, newName) => void renameFile(registry.get(treePath)!, newName)}
    onAction={(action, treePath) => void handleAction(action, treePath)}
  />

  <!-- svelte-ignore a11y_no_static_element_interactions -->
  <div class="resize-handle" onpointerdown={onResizeStart}>
    <div class="resize-handle-bar"></div>
  </div>

  <FileDetailPane
    {detail}
    isReadOnly={Boolean(selectedMeta?.isReadOnly)}
    loading={loadingDetail}
    mobile={mobileDetail}
    downloadBusy={downloadActivity !== null}
    onBack={() => (mobileDetail = false)}
    onRefresh={() => void refreshSelected()}
    onAction={(action) => void handleAction(action)}
    onUploadFiles={uploadFileList}
    onUploadFolder={uploadFileList}
    onExternalDrop={(dataTransfer) => void handleExternalDrop(dataTransfer)}
  />

  <input
    bind:this={folderUploadInput}
    type="file"
    multiple
    class="hidden-input"
    tabindex="-1"
    aria-hidden="true"
    onchange={(event) => onFolderUploadPicked(event.currentTarget)}
  />
</main>

{#if downloadActivity}
  <FileDownloadStatus
    fileName={downloadActivity.fileName}
    message={downloadActivity.message}
    detail={downloadActivity.detail}
    progressPercent={downloadActivity.progressPercent}
  />
{/if}

<NameInputDialog
  open={pendingNameDialog !== null}
  title={pendingNameDialog?.title ?? "Name"}
  initialValue={pendingNameDialog?.initialValue ?? ""}
  confirmLabel={pendingNameDialog?.confirmLabel ?? "Save"}
  onConfirm={async (value) => {
    await pendingNameDialog?.onConfirm(value);
  }}
  onClose={() => (pendingNameDialog = null)}
/>

<ConfirmDialog
  open={pendingConfirmation !== null}
  title={pendingConfirmation?.title ?? "Confirm"}
  message={pendingConfirmation?.message ?? ""}
  confirmLabel={pendingConfirmation?.confirmLabel ?? "Confirm"}
  danger={pendingConfirmation?.danger ?? false}
  onConfirm={async () => {
    await pendingConfirmation?.onConfirm();
  }}
  onClose={() => (pendingConfirmation = null)}
/>

<style>
  .hidden-input {
    display: none;
  }

  .files-page {
    display: grid;
    width: calc(100% + 2.5rem);
    max-width: calc(100% + 2.5rem);
    min-width: 0;
    min-height: 0;
    overflow: hidden;
    background: var(--color-bg);
    margin: -1.25rem;
    height: calc(100% + 2.5rem);
  }

  .files-page.has-error {
    grid-template-rows: auto minmax(0, 1fr);
  }

  .page-error {
    grid-column: 1 / -1;
    min-width: 0;
    padding: 0.5rem 0.75rem;
  }

  .files-page :global(.detail-pane) {
    display: none;
  }

  .files-page.show-detail :global(.files-tree-pane) {
    display: none;
  }

  .files-page.show-detail :global(.detail-pane) {
    display: grid;
  }

  .resize-handle {
    display: none;
  }

  .files-page.resizing {
    user-select: none;
    cursor: col-resize;
  }

  @media (min-width: 768px) {
    .files-page {
      grid-template-columns: var(--tree-width, 320px) auto minmax(0, 1fr);
    }

    .files-page :global(.detail-pane),
    .files-page.show-detail :global(.detail-pane),
    .files-page.show-detail :global(.files-tree-pane) {
      display: grid;
    }

    .resize-handle {
      display: flex;
      align-items: center;
      justify-content: center;
      width: 5px;
      cursor: col-resize;
      background: var(--color-border-subtle);
      transition: background var(--duration-fast) var(--ease-default);
      touch-action: none;
    }

    .resize-handle:hover,
    .resizing .resize-handle {
      background: var(--color-border-accent);
    }

    .resize-handle-bar {
      width: 1px;
      height: 100%;
      background: transparent;
    }
  }
</style>
