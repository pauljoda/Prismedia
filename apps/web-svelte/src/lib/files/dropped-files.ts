import type { FileUploadItem } from "$lib/api/files";

/** Stands in for the path of an entry the browser would neither open nor name. */
const UNNAMED_ENTRY = "Unnamed item";

/** Everything found in a drop, including the paths the browser refused to read. */
export interface DroppedFiles {
  items: FileUploadItem[];
  unreadablePaths: string[];
}

/**
 * Expands dropped files and folders into upload items, keeping each file's path relative to the
 * drop. Entries that cannot be read are reported in `unreadablePaths` instead of being skipped.
 *
 * Call this directly from the drop handler: the browser empties the transfer once the event ends,
 * so every top-level entry is taken before the first await.
 */
export async function collectDroppedFiles(dataTransfer: DataTransfer | null): Promise<DroppedFiles> {
  const found: DroppedFiles = { items: [], unreadablePaths: [] };
  if (!dataTransfer) return found;

  const entries: FileSystemEntry[] = [];
  const fileItems = Array.from(dataTransfer.items).filter((item) => item.kind === "file");
  for (const item of fileItems) {
    const entry = item.webkitGetAsEntry?.();
    if (entry) {
      entries.push(entry);
      continue;
    }
    const file = item.getAsFile();
    if (file) found.items.push({ file, relativePath: file.name });
    else found.unreadablePaths.push(UNNAMED_ENTRY);
  }
  if (fileItems.length === 0) {
    for (const file of dataTransfer.files) found.items.push({ file, relativePath: file.name });
  }

  for (const nested of await Promise.all(entries.map((entry) => readEntry(entry, "")))) merge(found, nested);
  return found;
}

async function readEntry(entry: FileSystemEntry, parentPath: string): Promise<DroppedFiles> {
  const relativePath = parentPath ? `${parentPath}/${entry.name}` : entry.name;
  const found: DroppedFiles = { items: [], unreadablePaths: [] };
  try {
    if (entry.isFile) {
      const file = await new Promise<File>((resolve, reject) => {
        (entry as FileSystemFileEntry).file(resolve, reject);
      });
      found.items.push({ file, relativePath });
    } else if (entry.isDirectory) {
      const children = await readDirectory(entry as FileSystemDirectoryEntry);
      const nested = await Promise.all(children.map((child) => readEntry(child, relativePath)));
      for (const child of nested) merge(found, child);
    }
  } catch {
    found.unreadablePaths.push(relativePath);
  }
  return found;
}

/** Lists a directory. Browsers return entries in batches, and only an empty batch marks the end. */
async function readDirectory(directory: FileSystemDirectoryEntry): Promise<FileSystemEntry[]> {
  const reader = directory.createReader();
  const entries: FileSystemEntry[] = [];
  for (;;) {
    const batch = await new Promise<FileSystemEntry[]>((resolve, reject) => {
      reader.readEntries(resolve, reject);
    });
    if (batch.length === 0) return entries;
    for (const entry of batch) entries.push(entry);
  }
}

function merge(target: DroppedFiles, source: DroppedFiles): void {
  for (const item of source.items) target.items.push(item);
  for (const path of source.unreadablePaths) target.unreadablePaths.push(path);
}
