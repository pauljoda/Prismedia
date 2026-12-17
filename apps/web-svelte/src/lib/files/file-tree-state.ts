import type { FileEntry, FileRoot } from "$lib/api/generated/model";
import { FILE_ENTRY_KIND, type FileEntryKindCode } from "$lib/api/generated/codes";

export interface FileTreeNodeMeta {
  rootId: string;
  path: string;
  name: string;
  kind: FileEntryKindCode;
  treePath: string;
  sizeBytes?: FileEntry["sizeBytes"];
  modifiedAt?: FileEntry["modifiedAt"];
  mimeType?: FileEntry["mimeType"];
  excluded?: boolean;
  isReadOnly?: boolean;
}

export function fileTreeRootPath(root: Pick<FileRoot, "id" | "label" | "path">, allRoots?: Pick<FileRoot, "id" | "label" | "path">[]): string {
  const label = root.label?.trim() || root.path?.split(/[\\/]/).filter(Boolean).at(-1) || "Library";
  if (allRoots) {
    const duplicates = allRoots.filter((other) => {
      const otherLabel = other.label?.trim() || other.path?.split(/[\\/]/).filter(Boolean).at(-1) || "Library";
      return otherLabel === label && other.id !== root.id;
    });
    if (duplicates.length > 0) return `${label} (${root.id.slice(0, 8)})`;
  }
  return label;
}

export function fileTreeEntryPath(rootTreePath: string, entry: Pick<FileEntry, "path">): string {
  if (!entry.path) return rootTreePath;
  const base = rootTreePath.endsWith("/") ? rootTreePath.slice(0, -1) : rootTreePath;
  return `${base}/${entry.path}`;
}

export function createFileTreeRegistry(roots: FileRoot[]): Map<string, FileTreeNodeMeta> {
  const registry = new Map<string, FileTreeNodeMeta>();
  for (const root of roots) {
    const treePath = `${fileTreeRootPath(root, roots)}/`;
    registry.set(treePath, {
      rootId: root.id,
      isReadOnly: root.isReadOnly,
      path: "",
      name: root.label || root.path,
      kind: FILE_ENTRY_KIND.directory,
      treePath,
    });
  }
  return registry;
}

export function upsertFileTreeEntries(
  registry: Map<string, FileTreeNodeMeta>,
  rootTreePath: string,
  entries: FileEntry[],
): string[] {
  const treePaths: string[] = [];
  for (const entry of entries) {
    const basePath = fileTreeEntryPath(rootTreePath, entry);
    const treePath = entry.kind === FILE_ENTRY_KIND.directory ? `${basePath}/` : basePath;
    registry.set(treePath, {
      rootId: entry.rootId,
      isReadOnly: registry.get(rootTreePath.endsWith("/") ? rootTreePath : `${rootTreePath}/`)?.isReadOnly,
      path: entry.path,
      name: entry.name,
      kind: entry.kind,
      treePath,
      sizeBytes: entry.sizeBytes,
      modifiedAt: entry.modifiedAt,
      mimeType: entry.mimeType,
      excluded: Boolean(entry.excluded),
    });
    treePaths.push(treePath);
  }
  return treePaths;
}

export interface ReconciledFileTree {
  treePaths: string[];
  loadedKeys: Set<string>;
  childPaths: string[];
}

export function reconcileFileTreeEntries(
  registry: Map<string, FileTreeNodeMeta>,
  treePaths: string[],
  loadedKeys: ReadonlySet<string>,
  rootTreePath: string,
  directory: Pick<FileTreeNodeMeta, "rootId" | "path">,
  entries: FileEntry[],
): ReconciledFileTree {
  const nextKinds = new Map(entries.map(entry => [entry.path, entry.kind]));
  const removedChildren = treePaths
    .map((treePath) => registry.get(treePath))
    .filter((meta): meta is FileTreeNodeMeta => Boolean(meta))
    .filter((meta) => meta.rootId === directory.rootId && meta.path !== directory.path)
    .filter((meta) => parentPath(meta.path) === directory.path)
    .filter((meta) => nextKinds.get(meta.path) !== meta.kind);
  const removedSubtrees = removedChildren.map((meta) => meta.treePath);
  const removedPaths = removedChildren.map((meta) => meta.path);

  const removedTreePaths = new Set<string>();
  for (const subtree of removedSubtrees) {
    for (const treePath of treePaths) {
      if (isSameOrDescendantTreePath(treePath, subtree)) {
        removedTreePaths.add(treePath);
      }
    }
  }

  for (const treePath of removedTreePaths) {
    registry.delete(treePath);
  }

  const childPaths = upsertFileTreeEntries(registry, rootTreePath, entries);

  const nextTreePaths = [
    ...treePaths.filter((treePath) => !removedTreePaths.has(treePath)),
    ...childPaths,
  ];
  const nextLoadedKeys = new Set(
    [...loadedKeys].filter((key) => {
      const [rootId, path = ""] = key.split(/:(.*)/s);
      return rootId !== directory.rootId || !removedPaths.some((removedPath) => path === removedPath || path.startsWith(`${removedPath}/`));
    }),
  );

  return {
    treePaths: [...new Set(nextTreePaths)].filter(treePath => registry.has(treePath)),
    loadedKeys: nextLoadedKeys,
    childPaths,
  };
}

export function unloadedExpandedDirectories(
  treePaths: readonly string[],
  registry: Map<string, FileTreeNodeMeta>,
  loadedKeys: ReadonlySet<string>,
  isExpandedDirectory: (treePath: string) => boolean,
): FileTreeNodeMeta[] {
  return treePaths
    .map((treePath) => registry.get(treePath))
    .filter((meta): meta is FileTreeNodeMeta => Boolean(meta))
    .filter((meta) => meta.kind === FILE_ENTRY_KIND.directory)
    .filter((meta) => !loadedKeys.has(`${meta.rootId}:${meta.path}`))
    .filter((meta) => isExpandedDirectory(meta.treePath));
}

export function parentPath(path: string): string {
  return path.split("/").filter(Boolean).slice(0, -1).join("/");
}

function isSameOrDescendantTreePath(treePath: string, subtree: string): boolean {
  if (treePath === subtree) return true;
  return subtree.endsWith("/") && treePath.startsWith(subtree);
}

/** Use the same binary file size scale in the browser, upload queue and inspector. */
export function formatFileSize(value: number | string | null | undefined): string {
  if (value === null || value === undefined || value === "") return "—";
  const bytes = typeof value === "string" ? Number.parseInt(value, 10) : value;
  if (!Number.isFinite(bytes)) return "—";
  if (bytes < 1024) return `${bytes} B`;
  const units = ["KB", "MB", "GB", "TB"];
  let size = bytes / 1024;
  let unit = 0;
  while (size >= 1024 && unit < units.length - 1) {
    size /= 1024;
    unit += 1;
  }
  return `${size.toFixed(size >= 100 ? 0 : 1)} ${units[unit]}`;
}
