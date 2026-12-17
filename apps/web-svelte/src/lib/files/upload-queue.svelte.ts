import { fetchFileChildren, uploadFiles, type FileUploadItem } from "$lib/api/files";
import { FILE_ENTRY_KIND, PROBLEM_CODE } from "$lib/api/generated/codes";
import { ApiError } from "$lib/api/orval-fetch";
import type { FileTreeNodeMeta } from "./file-tree-state";

/** Keep the destination and browser File references together until this upload is resolved. */
export class FolderUpload {
  readonly target: FileTreeNodeMeta;
  readonly count: number;
  readonly bytes: number;
  readonly name: string;
  remaining: FileUploadItem[];
  confirmed = $state(0);
  skipped = $state(0);
  conflicts = $state<string[]>([]);
  message = $state("");
  state = $state<"queued" | "checking" | "uploading" | "stopped" | "failed" | "complete">("queued");
  private active?: AbortController;

  constructor(target: FileTreeNodeMeta, items: FileUploadItem[]) {
    this.target = target;
    this.name = items.length === 1 ? items[0].relativePath : `${items.length.toLocaleString()} files`;
    this.count = items.length;
    this.bytes = items.reduce((n, item) => n + item.file.size, 0);
    this.remaining = items;
  }

  /** A cancelled multipart request may already have persisted some files. Recheck on retry. */
  cancel() {
    if (this.active) this.active.abort();
    else this.state = "stopped";
  }

  /** Only omit paths the user explicitly agreed to skip. New conflicts still require review. */
  retry(skipConflicts = false) {
    if (skipConflicts) {
      const skip = new Set(this.conflicts);
      this.remaining = this.remaining.filter(item => !skip.has(item.relativePath));
      this.skipped += skip.size;
    }
    this.conflicts = [];
    this.message = "";
    this.state = "queued";
  }

  async run() {
    const controller = new AbortController();
    this.active = controller;
    const { signal } = controller;
    const { rootId, path } = this.target;
    try {
      this.state = "checking";
      this.conflicts = await existingPaths(this.target, this.remaining, signal);
      signal.throwIfAborted();
      if (this.conflicts.length) {
        this.message = `Already exists in ${this.target.treePath} · ${this.conflicts[0]}` +
          (this.conflicts.length > 1 ? ` and ${this.conflicts.length - 1} more.` : ".") +
          " Existing files will not be replaced.";
        this.state = "failed";
        return;
      }
      this.state = "uploading";
      const before = this.confirmed;
      try {
        await uploadFiles(rootId, path, this.remaining, {
          signal,
          onProgress: confirmed => { this.confirmed = before + confirmed; },
        });
        this.confirmed = before + this.remaining.length;
        this.state = "complete";
      } finally {
        this.remaining = this.remaining.slice(this.confirmed - before);
      }
    } catch (error) {
      if (signal.aborted) {
        this.state = "stopped";
        this.message = "Files already saved will stay in the folder.";
      } else {
        this.state = "failed";
        const message = error instanceof TypeError
          ? "The upload was interrupted. Check your connection, then retry."
          : error instanceof Error ? error.message : "Upload failed";
        this.message = error instanceof ApiError && error.problemCode === PROBLEM_CODE.fileConflict
          ? `${message} Rename the incoming file or upload into a new folder.`
          : message;
      }
    } finally {
      this.active = undefined;
    }
  }
}

/** Inspect only existing branches touched by the upload. The server remains the final collision guard. */
async function existingPaths(target: FileTreeNodeMeta, items: FileUploadItem[], signal: AbortSignal) {
  const paths = items.map(item => item.relativePath);
  const unique = new Set(paths);
  if (unique.size !== paths.length || paths.some(path => {
    const parts = path.split("/");
    return parts.some((part, index) => !part || part === "." || part === ".." ||
      (index > 0 && unique.has(parts.slice(0, index).join("/"))));
  })) throw new Error("Some files have conflicting paths. Rename them and choose the files again.");

  const conflicts: string[] = [];
  const pending = [{ folder: target.path, prefix: "", paths }];
  while (pending.length) {
    signal.throwIfAborted();
    const directory = pending.pop()!;
    const { entries } = await fetchFileChildren(target.rootId, directory.folder, { signal });
    const names = new Map(entries.map(entry => [entry.name, entry]));
    const nested = new Map<string, string[]>();
    for (const relativePath of directory.paths) {
      const tail = relativePath.slice(directory.prefix.length);
      const [name] = tail.split("/");
      const existing = names.get(name);
      if (!existing) continue;
      if (tail === name || existing.kind !== FILE_ENTRY_KIND.directory) {
        conflicts.push(relativePath);
      } else {
        if (!nested.has(name)) nested.set(name, []);
        nested.get(name)!.push(relativePath);
      }
    }
    for (const [name, childPaths] of nested) {
      pending.push({ folder: names.get(name)!.path, prefix: directory.prefix + name + "/", paths: childPaths });
    }
  }
  return conflicts;
}
