<script lang="ts">
  import { onMount, untrack } from "svelte";
  import { X } from "@lucide/svelte";
  import { Alert, Button } from "@prismedia/ui-svelte";
  import { goto } from "$app/navigation";
  import { page } from "$app/state";
  import FolderDestination from "$lib/components/files/FolderDestination.svelte";
  import FileDetailPane from "$lib/components/files/FileDetailPane.svelte";
  import FileDownloadStatus from "$lib/components/files/FileDownloadStatus.svelte";
  import FileTreePane from "$lib/components/files/FileTreePane.svelte";
  import LibraryRescanDialog from "$lib/components/files/LibraryRescanDialog.svelte";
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
    type FileDetail,
    type FileRoot,
    type FileUploadItem,
  } from "$lib/api/files";
  import { FILE_ENTRY_KIND } from "$lib/api/generated/codes";
  import UploadQueue from "$lib/components/files/UploadQueue.svelte";
  import { FolderUpload } from "$lib/files/upload-queue.svelte";
  import { refreshEntity } from "$lib/api/entities";
  import { collectDroppedFiles } from "$lib/files/dropped-files";
  import { fileContextActions, type FileActionId } from "$lib/files/file-actions";
  import {
    createFileTreeRegistry,
    fileTreeRootPath,
    parentPath,
    reconcileFileTreeEntries,
    type FileTreeNodeMeta,
    upsertFileTreeEntries,
  } from "$lib/files/file-tree-state";
  import { useNsfw } from "$lib/nsfw/store.svelte";

  interface PendingNameDialog {
    title: string;
    initialValue?: string;
    placeholder?: string;
    destination?: { rootId: string; startFolder: string; blocked: string[]; fileName?: string };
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
  let treeRevision = $state(0);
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
  let scanRoot = $state.raw<FileTreeNodeMeta | null>(null);
  let downloadActivity = $state<DownloadActivity | null>(null);
  const nsfw = useNsfw();
  let generation = 0;
  let navigation = 0;
  let detailSequence = 0;
  let uploads = $state<FolderUpload[]>([]);
  let processing = false;
  const loadingFolders = new Map<string, Promise<void>>();

  const selectedMeta = $derived(selectedTreePath ? registry.get(selectedTreePath) ?? null : null);

  function loadedKey(meta: Pick<FileTreeNodeMeta, "rootId" | "path">): string {
    return `${meta.rootId}:${meta.path}`;
  }

  const entries = $derived.by(() => {
    const folder = selectedMeta;
    return [...registry.values()].filter(item => !folder ? !item.path :
      folder.kind === FILE_ENTRY_KIND.directory && item.rootId === folder.rootId &&
      !!item.path && parentPath(item.path) === folder.path);
  });

  const ancestors = $derived.by(() => {
    const result: FileTreeNodeMeta[] = [];
    let current = selectedMeta;
    while (current?.path) {
      current = directoryTarget({ ...current, kind: FILE_ENTRY_KIND.file });
      if (current) result.unshift(current);
    }
    return result;
  });

  function basename(path: string): string {
    return path.split("/").filter(Boolean).at(-1) ?? path;
  }

  function directoryTarget(meta: FileTreeNodeMeta | null): FileTreeNodeMeta | null {
    if (!meta) return null;
    if (meta.kind === FILE_ENTRY_KIND.directory) return meta;
    const path = meta.treePath.replace(/\/$/, "");
    return registry.get(path.slice(0, path.lastIndexOf("/") + 1)) ?? null;
  }

  async function loadRoots(): Promise<void> {
    const request = ++generation;
    loadingFolders.clear();
    loadingTree = true;
    error = null;
    try {
      const response = await fetchFileRoots();
      if (generation !== request) return;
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

      if (generation !== request) return;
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
      if (request === generation) error = loadError instanceof Error ? loadError.message : "Failed to load watched roots";
    } finally {
      if (request === generation) loadingTree = false;
    }
  }

  function loadChildren(meta: FileTreeNodeMeta): Promise<void> {
    const key = loadedKey(meta);
    if (loadedKeys.has(key)) return Promise.resolve();
    const pending = loadingFolders.get(key);
    if (pending) return pending;
    const request = readFolder(meta, key, generation);
    loadingFolders.set(key, request);
    return request;
  }

  async function readFolder(meta: FileTreeNodeMeta, key: string, request: number) {
    loadingTree = true;
    try {
      const response = await fetchFileChildren(meta.rootId, meta.path);
      if (request !== generation || !registry.has(meta.treePath)) return;
      const rootTreePath = [...registry.values()].find((candidate) => candidate.rootId === meta.rootId && candidate.path === "")?.treePath;
      if (!rootTreePath) return;
      const nextRegistry = new Map(registry);
      const reconciled = reconcileFileTreeEntries(nextRegistry, treePaths, loadedKeys, rootTreePath, meta, response.entries);
      registry = nextRegistry;
      treePaths = reconciled.treePaths;
      loadedKeys = new Set([...reconciled.loadedKeys, key]);
    } catch (loadError) {
      if (generation === request) error = loadError instanceof Error ? loadError.message : "Failed to load folder";
    } finally {
      if (generation === request) {
        loadingFolders.delete(key);
        loadingTree = loadingFolders.size > 0;
      }
    }
  }

  async function loadDetail(meta: FileTreeNodeMeta): Promise<void> {
    const request = ++detailSequence;
    loadingDetail = true;
    try {
      const result = await fetchFileDetail(meta.rootId, meta.path);
      if (request === detailSequence && selectedTreePath === meta.treePath) detail = result;
    } catch (loadError) {
      if (request !== detailSequence) return;
      detail = null;
      error = loadError instanceof Error ? loadError.message : "Failed to load file details";
    } finally {
      if (request === detailSequence) loadingDetail = false;
    }
  }

  async function selectTreePath(treePath: string, fromUrl = false): Promise<void> {
    const meta = registry.get(treePath);
    if (!meta) return;
    mobileDetail = true;
    if (selectedTreePath === treePath && (detail || loadingDetail)) return;
    navigation++;
    selectedTreePath = treePath;
    detail = null;
    error = null;
    syncedQueryKey = loadedKey(meta);
    if (!fromUrl) {
      const params = new URLSearchParams({ rootId: meta.rootId });
      if (meta.path) params.set("path", meta.path);
      void goto(`/files?${params}`, { reset: false });
    }
    await Promise.all([loadDetail(meta), meta.kind === FILE_ENTRY_KIND.directory && loadChildren(meta)]);
  }

  async function refreshFolder(target: FileTreeNodeMeta) {
    const pending = loadingFolders.get(loadedKey(target));
    if (pending) await pending;
    const nextLoaded = new Set(loadedKeys);
    nextLoaded.delete(loadedKey(target));
    loadedKeys = nextLoaded;
    await loadChildren(target);
    if (selectedTreePath === target.treePath) await loadDetail(target);
  }

  async function refreshSelected(): Promise<void> {
    const selected = selectedMeta;
    error = null;
    if (!selected) return loadRoots();
    const target = directoryTarget(selected);
    if (target) await refreshFolder(target);
    if (selected.kind === FILE_ENTRY_KIND.file && selectedTreePath === selected.treePath) await loadDetail(selected);
  }

  function clearSelection() {
    navigation++;
    detailSequence++;
    loadingDetail = false;
    selectedTreePath = null;
    detail = null;
    syncedQueryKey = "";
  }

  // Resolve every directory on a deep link, including the trailing slash used only by the tree.
  async function openLocation(root: FileTreeNodeMeta, path: string) {
    clearSelection();
    const id = navigation;
    syncedQueryKey = `${root.rootId}:${path}`;
    let node = root;
    const segments = path.split("/").filter(Boolean);
    for (const segment of segments) {
      await loadChildren(node);
      if (id !== navigation) return;
      const next = registry.get(node.treePath + segment + "/") ?? registry.get(node.treePath + segment);
      if (!next) {
        error ??= "This path is no longer available. Open its parent folder and refresh.";
        return;
      }
      node = next;
    }
    await selectTreePath(node.treePath, true);
  }

  async function returnToFolder(parent: FileTreeNodeMeta) {
    await refreshFolder(parent);
    if (selectedTreePath !== parent.treePath) await selectTreePath(parent.treePath);
  }

  function createFolder(meta: FileTreeNodeMeta): void {
    pendingNameDialog = {
      title: "New folder",
      confirmLabel: "Create folder",
      onConfirm: async (name) => {
        await apiCreateFileFolder({ rootId: meta.rootId, parentPath: meta.path, name });
        await refreshFolder(meta);
      },
    };
  }

  // Inline renames and drag moves already changed the tree widget. Restore the server
  // snapshot if the request fails so the optimistic path cannot mask the real source.
  function treeMutationFailed(reason: unknown) {
    treeRevision++;
    error = reason instanceof Error ? reason.message : "File operation failed";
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
      const parent = directoryTarget({ ...meta, kind: FILE_ENTRY_KIND.file });
      if (parent) await returnToFolder(parent);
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
      if (!targetDirectory && targetPath.split("/").some(part => !part || part === "." || part === ".." || part.includes("\\"))) {
        throw new Error("Enter a path relative to this library, including the file or folder name.");
      }
      if (!targetDirectory || targetDirectory.rootId === meta.rootId) {
        if (targetPath === meta.path) throw new Error("Choose a different destination.");
        if (meta.kind === FILE_ENTRY_KIND.directory && targetPath.startsWith(meta.path + "/")) {
          throw new Error("A folder cannot be moved inside itself.");
        }
      }
      await apiMoveFile({
        sourceRootId: meta.rootId,
        sourcePath: meta.path,
        targetRootId: targetDirectory?.rootId ?? meta.rootId,
        targetPath,
      });
      const source = directoryTarget({ ...meta, kind: FILE_ENTRY_KIND.file });
      if (source) await returnToFolder(source);
      const destination = targetDirectory ?? [...registry.values()].find(node =>
        node.rootId === meta.rootId && node.path === parentPath(targetPath));
      if (destination && destination !== source) await refreshFolder(destination);
    };

    if (targetDirectoryTreePath && !targetDirectory) throw new Error("The destination is no longer available.");
    if (targetDirectory) {
      await applyMove(defaultPath);
      return;
    }

    pendingNameDialog = {
      title: `Move within ${roots.find(root => root.id === meta.rootId)?.label ?? "library"}`,
      placeholder: "Relative path including file name",
      destination: { rootId: meta.rootId, startFolder: parentPath(meta.path), blocked: [meta.path], fileName: meta.name },
      initialValue: defaultPath,
      confirmLabel: "Move",
      onConfirm: applyMove,
    };
  }

  // Folder selection is scoped to direct children. Revalidate on confirmation, and never
  // replay the successful portion of a partially completed operation.
  function bulkAction(action: FileActionId, selection: FileTreeNodeMeta[]) {
    const parent = selectedMeta;
    if (!parent || parent.isReadOnly || !selection.length) return;
    const root = roots.find(item => item.id === parent.rootId);
    if (!root) return;
    const label = selection.length === 1 ? selection[0].name : `${selection.length} items`;
    const request = generation;
    const apply = async (folder = "") => {
      if (generation !== request || parent.treePath !== selectedTreePath || !selection.every(item =>
        item.rootId === parent.rootId && !!item.path && parentPath(item.path) === parent.path &&
        registry.get(item.treePath) === item && !item.isReadOnly &&
        fileContextActions(item.kind, false, item.excluded).some(choice => choice.id === action))) {
        throw new Error("The folder changed. Close this dialog and select the items again.");
      }
      let destination: FileTreeNodeMeta | undefined;
      if (action === "move") {
        if (folder === parent.path) throw new Error("Choose a different folder.");
        if (selection.some(item => item.kind === FILE_ENTRY_KIND.directory &&
          (folder === item.path || folder.startsWith(item.path + "/")))) {
          throw new Error("A folder cannot be moved inside itself.");
        }
        const response = await fetchFileChildren(parent.rootId, folder);
        const otherNames = new Set(response.entries.map(entry => entry.name));
        const collision = selection.find(item => otherNames.has(item.name));
        if (collision) throw new Error(`“${collision.name}” already exists. Choose a different folder.`);
        destination = [...registry.values()].find(item => item.rootId === parent.rootId && item.path === folder);
      }
      let completed = 0;
      try {
        for (const item of selection) {
          if (request !== generation) return;
          if (action === "move") {
            await apiMoveFile({ sourceRootId: item.rootId, sourcePath: item.path, targetRootId: item.rootId,
              targetPath: [folder, item.name].filter(Boolean).join("/") });
          } else if (action === "delete") await apiDeleteFile(item.rootId, item.path);
          else if (action === "exclude") await apiExcludeFile({ rootId: item.rootId, path: item.path });
          else if (action === "remove-exclusion") await apiRemoveFileExclusion({ rootId: item.rootId, path: item.path });
          completed++;
        }
      } catch (reason) {
        if (generation === request) error = `${completed} of ${selection.length} completed. Stopped at ${selection[completed].name}. ${reason instanceof Error ? reason.message : "Try again."}`;
      } finally {
        if (generation === request) {
          await refreshFolder(parent);
          if (destination) await refreshFolder(destination);
        }
      }
    };
    if (action === "move") {
      pendingNameDialog = {
        title: `Move ${label} within ${root.label}`,
        initialValue: parent.path || "/",
        placeholder: "Destination folder, / for root",
        destination: { rootId: parent.rootId, startFolder: parent.path, blocked: selection.map(item => item.path) },
        confirmLabel: "Move",
        onConfirm: async path => {
          const folder = path.replace(/^\/+|\/+$/g, "");
          if (folder && folder.split("/").some(part => !part || part === "." || part === ".." || part.includes("\\"))) {
            throw new Error("Enter a folder path relative to this library.");
          }
          await apply(folder);
        },
      };
      return;
    }
    const deleting = action === "delete";
    const verb = deleting ? "Delete" : action === "exclude" ? "Exclude" : "Include";
    const names = selection.slice(0, 4).map(item => item.name).join(", ") + (selection.length > 4 ? ` and ${selection.length - 4} more` : "");
    pendingConfirmation = {
      title: `${verb} ${label}?`,
      message: `${parent.treePath} · ${names}. ` + (deleting
        ? "Selected files, folders and their contents will be permanently deleted."
        : "This changes which paths are included in scans. Files stay on disk."),
      confirmLabel: deleting ? "Delete permanently" : verb,
      danger: deleting,
      onConfirm: apply,
    };
  }

  async function deleteFile(meta: FileTreeNodeMeta): Promise<void> {
    if (!meta.path) {
      error = "Library roots cannot be deleted here.";
      return;
    }
    const message =
      meta.kind === FILE_ENTRY_KIND.directory
        ? `Permanently delete ${meta.name} and everything inside it?`
        : `Permanently delete ${meta.name}?`;
    pendingConfirmation = {
      title: `Delete ${meta.name}?`,
      message,
      confirmLabel: "Delete permanently",
      danger: true,
      onConfirm: async () => {
        if (registry.get(meta.treePath) !== meta || meta.isReadOnly) {
          throw new Error("This path changed. Close this dialog and select the item again.");
        }
        await apiDeleteFile(meta.rootId, meta.path);
        const parent = directoryTarget({ ...meta, kind: FILE_ENTRY_KIND.file });
        if (parent) await returnToFolder(parent);
      },
    };
  }

  async function rescan(meta: FileTreeNodeMeta): Promise<void> {
    const linkedEntities = selectedTreePath === meta.treePath ? detail?.linkedEntities ?? [] : [];
    await apiRescanFileRoot({ rootId: meta.rootId, path: meta.path || null });
    if (linkedEntities.length) {
      await Promise.allSettled(
        linkedEntities.map((linked) => refreshEntity(linked.entityId)),
      );
    }
    if (meta.kind === FILE_ENTRY_KIND.directory) await refreshFolder(meta);
    else await refreshSelected();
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
      if (action === "new-folder") await createFolder(meta.kind === FILE_ENTRY_KIND.directory ? meta : directoryTarget(meta)!);
      if (action === "upload") requestFolderUpload(meta);
      if (action === "rename") await renameFile(meta);
      if (action === "move") await moveFile(meta);
      if (action === "delete") await deleteFile(meta);
      if (action === "rescan") {
        if (meta.path || meta.isReadOnly) await rescan(meta);
        else scanRoot = meta;
      }
      if (action === "exclude") await excludePath(meta);
      if (action === "remove-exclusion") await removeExclusion(meta);
    } catch (operationError) {
      error = operationError instanceof Error ? operationError.message : "File operation failed";
    }
  }

  async function processUploads() {
    if (processing) return;
    processing = true;
    try {
      let job: FolderUpload | undefined;
      while ((job = uploads.find(upload => upload.state === "queued"))) {
        await job.run();
        if (uploads.includes(job) && registry.get(job.target.treePath)?.rootId === job.target.rootId) {
          await refreshFolder(job.target);
        }
      }
    } finally {
      processing = false;
    }
  }

  function resetUploads() {
    for (const upload of uploads) upload.cancel();
    uploads = [];
    folderUploadTarget = null;
  }

  function uploadItems(items: FileUploadItem[], target: FileTreeNodeMeta | null) {
    if (!items.length) return;
    error = null;
    if (!target || registry.get(target.treePath)?.rootId !== target.rootId) {
      error = "Nothing was uploaded because no folder is selected. Select a folder, then try again.";
      return;
    }
    if (target.isReadOnly) { error = "This library is managed by the connected application and is read-only."; return; }
    uploads = [...uploads.filter(upload => upload.state !== "complete"), new FolderUpload(target, items)];
    void processUploads();
  }

  function uploadFileList(files: FileList | null, target = directoryTarget(selectedMeta)): void {
    if (!files?.length) return;
    void uploadItems(
      Array.from(files).map((file) => ({
        file,
        relativePath: (file as File & { webkitRelativePath?: string }).webkitRelativePath || file.name,
      })),
      target,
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
    const request = generation;
    const { items, unreadablePaths } = await collectDroppedFiles(dataTransfer);
    if (generation !== request) return;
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
    uploadItems(items, target);
  }

  $effect(() => {
    const rootId = page.url.searchParams.get("rootId");
    const path = (page.url.searchParams.get("path") ?? "").replace(/\/$/, "");
    if (!rootId) {
      if (syncedQueryKey) clearSelection();
      return;
    }
    if (syncedQueryKey === `${rootId}:${path}`) return;
    const root = roots.find(candidate => candidate.id === rootId);
    if (!root) return;
    const meta = registry.get(`${fileTreeRootPath(root, roots)}/`);
    if (meta) untrack(() => void openLocation(meta, path));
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
    return () => { generation++; navigation++; detailSequence++; resetUploads(); };
  });

  $effect(() => {
    if (lastNsfwMode === null || nsfw.mode === lastNsfwMode) return;
    lastNsfwMode = nsfw.mode;
    scanRoot = null;
    clearSelection();
    untrack(resetUploads);
    pendingNameDialog = null;
    pendingConfirmation = null;
    roots = [];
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
  class="files-page"
  style:--tree-width="{treeWidthPx}px"
>
  {#if uploads.length}
    <UploadQueue {uploads} retry={(upload, skip) => { upload.retry(skip); void processUploads(); }}
      dismiss={upload => uploads = uploads.filter(item => item !== upload)} />
  {/if}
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

  {#key treeRevision}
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
      onMove={(source, target) => {
        const meta = registry.get(source);
        if (meta && target) void moveFile(meta, target).catch(treeMutationFailed);
      }}
      onRename={(treePath, newName) => {
        const meta = registry.get(treePath);
        if (meta) void renameFile(meta, newName).catch(treeMutationFailed);
      }}
      onAction={(action, treePath) => void handleAction(action, treePath)}
    />
  {/key}

  <!-- svelte-ignore a11y_no_static_element_interactions -->
  <div class="resize-handle" onpointerdown={onResizeStart}>
    <div class="resize-handle-bar"></div>
  </div>

  <FileDetailPane
    {detail}
    {entries}
    {ancestors}
    onOpen={treePath => void selectTreePath(treePath)}
    onBulk={bulkAction}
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

{#snippet destinationPicker(value: string, setValue: (next: string) => void, busy: boolean)}
  {#if pendingNameDialog?.destination}
    {@const picker = pendingNameDialog.destination}
    <FolderDestination rootId={picker.rootId} startFolder={picker.startFolder} blocked={picker.blocked} disabled={busy}
      onChoose={path => setValue(picker.fileName
        ? [path, value.split("/").at(-1) || picker.fileName].filter(Boolean).join("/")
        : path || "/")} />
  {/if}
{/snippet}

<NameInputDialog
  picker={pendingNameDialog?.destination ? destinationPicker : undefined}
  open={pendingNameDialog !== null}
  title={pendingNameDialog?.title ?? "Name"}
  initialValue={pendingNameDialog?.initialValue ?? ""}
  placeholder={pendingNameDialog?.placeholder}
  maxlength={1024}
  confirmLabel={pendingNameDialog?.confirmLabel ?? "Save"}
  onConfirm={async (value) => {
    await pendingNameDialog?.onConfirm(value);
  }}
  onClose={() => (pendingNameDialog = null)}
/>

{#if scanRoot}
  {@const root = scanRoot}
  <LibraryRescanDialog rootId={root.rootId} label={root.name}
    onConfirm={() => rescan(root)} onClose={() => (scanRoot = null)} />
{/if}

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
    margin: calc(-1 * var(--spacing-gutter));
    height: calc(100% + 2.5rem);
    grid-template-columns: minmax(0, 1fr);
    grid-template-rows: auto auto minmax(0, 1fr);
  }
  .files-page :global(.files-tree-pane), .files-page :global(.detail-pane), .resize-handle {
    grid-row: 3;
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
    display: flex;
  }

  .resize-handle {
    display: none;
  }

  .files-page.resizing {
    user-select: none;
    cursor: col-resize;
  }

  @media (min-width: 900px) {
    .files-page {
      grid-template-columns: min(var(--tree-width, 320px), 45%) auto minmax(0, 1fr);
    }

    .files-page :global(.detail-pane),
    .files-page.show-detail :global(.detail-pane) { display: flex; }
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
