import { cleanup, createEvent, fireEvent, render, screen, waitFor, within } from "@testing-library/svelte";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { page } from "$app/state";
import { fetchStorageIssues } from "$lib/api/attention";
import { deleteFile, fetchFileChildren, fetchFileDetail, fetchFileRoots, moveFile, renameFile, rescanFileRoot, uploadFiles, type FileEntry, type FileUploadItem } from "$lib/api/files";
import { FILE_ENTRY_KIND, PROBLEM_CODE } from "$lib/api/generated/codes";
import { ApiError } from "$lib/api/orval-fetch";
import Page from "./+page.svelte";

vi.mock("$lib/api/files", async (importOriginal) => ({
  ...(await importOriginal<typeof import("$lib/api/files")>()),
  fetchFileRoots: vi.fn(),
  deleteFile: vi.fn(),
  moveFile: vi.fn(),
  renameFile: vi.fn(),
  fetchFileChildren: vi.fn(),
  fetchFileDetail: vi.fn(),
  rescanFileRoot: vi.fn(),
  uploadFiles: vi.fn(),
}));

vi.mock("$lib/nsfw/store.svelte", () => ({ useNsfw: () => ({ mode: "off" }) }));
vi.mock("$lib/stores/session.svelte", () => ({ useSession: () => ({ isAdmin: true }) }));
vi.mock("$lib/api/attention", () => ({ fetchStorageIssues: vi.fn() }));

// The tree renders through a custom element jsdom cannot lay out; tests select through its props.
const tree = vi.hoisted(() => ({ props: null as null | { paths: string[]; onSelect: (treePath: string) => void } }));
vi.mock("$lib/components/files/FileTreePane.svelte", () => ({
  default: (_anchor: unknown, props: NonNullable<typeof tree.props>) => {
    tree.props = props;
  },
}));

const ROOT_ID = "root-1";

function libraryEntry(path: string, kind: FileEntry["kind"] = FILE_ENTRY_KIND.file): FileEntry {
  return { rootId: ROOT_ID, name: path.split("/").at(-1)!, path, kind, sizeBytes: null, mimeType: null, modifiedAt: null };
}

function fileEntry(name: string): FileSystemEntry {
  return {
    isFile: true,
    isDirectory: false,
    name,
    file: (success: FileCallback) => success(new File([name], name)),
  } as unknown as FileSystemEntry;
}

/** A dropped folder whose reader returns one batch per call, as browsers do, then an empty one. */
function directoryEntry(name: string, batches: FileSystemEntry[][], failure?: DOMException): FileSystemEntry {
  return {
    isFile: false,
    isDirectory: true,
    name,
    createReader: () => {
      const remaining = [...batches];
      return {
        readEntries: (success: FileSystemEntriesCallback, fail: ErrorCallback) => {
          const batch = remaining.shift();
          if (batch) success(batch);
          else if (failure) fail(failure);
          else success([]);
        },
      };
    },
  } as unknown as FileSystemEntry;
}

function numberedFiles(prefix: string, count: number): FileSystemEntry[] {
  return Array.from({ length: count }, (_, index) => fileEntry(`${prefix}-${index}.jpg`));
}

async function openRoot(): Promise<HTMLElement> {
  render(Page);
  await waitFor(() => expect(tree.props?.paths).toContain("Photos/"));
  tree.props?.onSelect("Photos/");
  await screen.findByRole("heading", { name: "Photos" });
  return screen.getByRole("region", { name: "File details" });
}

/** Drops each entry; `null` is an item the browser will not open. */
async function drop(target: HTMLElement, ...entries: (FileSystemEntry | null)[]): Promise<void> {
  const dataTransfer = {
    types: ["Files"],
    items: entries.map((entry) => ({ kind: "file", webkitGetAsEntry: () => entry, getAsFile: () => null })),
    files: [],
  };
  await fireEvent(target, createEvent.drop(target, { dataTransfer }));
}

/** The message must appear once, outside the detail pane that phone widths hide. */
async function expectPageError(message: string | RegExp): Promise<void> {
  const alert = await screen.findByRole("alert");
  expect(alert).toHaveTextContent(message);
  expect(screen.getAllByText(message)).toHaveLength(1);
  expect(alert.closest(".detail-pane")).toBeNull();
}

describe("files page", () => {
  beforeEach(() => {
    vi.mocked(fetchStorageIssues).mockResolvedValue([]);
    vi.mocked(fetchFileRoots).mockResolvedValue({
      roots: [{ id: ROOT_ID, label: "Photos", path: "/media/photos" }],
    } as Awaited<ReturnType<typeof fetchFileRoots>>);
    vi.mocked(fetchFileChildren).mockResolvedValue({
      entries: [],
    } as unknown as Awaited<ReturnType<typeof fetchFileChildren>>);
    vi.mocked(fetchFileDetail).mockResolvedValue({
      entry: { rootId: ROOT_ID, path: "", name: "Photos", kind: FILE_ENTRY_KIND.directory },
      linkedEntities: [],
    } as unknown as Awaited<ReturnType<typeof fetchFileDetail>>);
    vi.mocked(uploadFiles).mockResolvedValue({ scansQueued: 1 });
  });

  afterEach(() => {
    cleanup();
    vi.resetAllMocks();
  });

  it("opens a direct root link after the file tree finishes loading", async () => {
    const originalUrl = page.url;
    try {
      page.url = new URL(`http://localhost/files?rootId=${ROOT_ID}`) as typeof page.url;
      render(Page);
      await screen.findByRole("heading", { name: "Photos" });
      expect(fetchFileDetail).toHaveBeenCalledExactlyOnceWith(ROOT_ID, "");
    } finally {
      page.url = originalUrl;
    }
  });

  it("requires confirmation before a full rescan can remove missing items", async () => {
    await openRoot();
    const rescan = screen.getByRole("button", { name: "Rescan" });
    await fireEvent.click(rescan);
    expect(await screen.findByRole("alertdialog", { name: "Full rescan of Photos?" })).toHaveTextContent(/drive or network share/);
    await fireEvent.click(screen.getByRole("button", { name: "Cancel" }));
    await waitFor(() => expect(screen.queryByRole("alertdialog")).not.toBeInTheDocument());
    expect(rescanFileRoot).not.toHaveBeenCalled();
    await fireEvent.click(rescan);
    await fireEvent.click(await screen.findByRole("button", { name: "Rescan library" }));
    expect(rescanFileRoot).toHaveBeenCalledExactlyOnceWith({ rootId: ROOT_ID, path: null });
  });

  it("checks only on full rescan and warns about the files held in this library", async () => {
    vi.mocked(fetchStorageIssues).mockResolvedValue([
      { libraryRootId: "other", label: "Photos", empty: false, partial: true, affectedFiles: 45 },
      { libraryRootId: ROOT_ID, label: "Photos", empty: false, partial: true, affectedFiles: "7" },
    ]);
    await openRoot();
    expect(fetchStorageIssues).not.toHaveBeenCalled();
    await fireEvent.click(screen.getByRole("button", { name: "Rescan" }));
    const dialog = await screen.findByRole("alertdialog");
    expect(fetchStorageIssues).toHaveBeenCalledExactlyOnceWith(true, expect.any(AbortSignal));
    expect(dialog).toHaveTextContent("The last scan kept 7 missing files in the catalog.");
    expect(dialog).toHaveTextContent("A full rescan removes entries for files that are still missing.");
    expect(dialog).not.toHaveTextContent("45");
    expect(rescanFileRoot).not.toHaveBeenCalled();
  });

  it("keeps Cancel available during a check and discards a cancelled count", async () => {
    vi.mocked(fetchStorageIssues).mockReturnValueOnce(new Promise(() => {}));
    await openRoot();
    await fireEvent.click(screen.getByRole("button", { name: "Rescan" }));
    expect(await screen.findByRole("button", { name: "Rescan library" })).toBeDisabled();
    await fireEvent.click(screen.getByRole("button", { name: "Cancel" }));
    expect(vi.mocked(fetchStorageIssues).mock.calls[0][1].aborted).toBe(true);
    expect(rescanFileRoot).not.toHaveBeenCalled();
  });

  it.each([
    { empty: true, description: "appears empty", affectedFiles: 50, expected: "50 files" },
    { empty: false, description: "is unavailable", affectedFiles: 1, expected: "1 file" },
  ])("shows indexed counts when a folder $description", async ({ empty, description, affectedFiles, expected }) => {
    vi.mocked(fetchStorageIssues).mockResolvedValue([
      { libraryRootId: ROOT_ID, label: "Photos", empty, partial: false, affectedFiles },
    ]);
    await openRoot();
    await fireEvent.click(screen.getByRole("button", { name: "Rescan" }));
    const dialog = await screen.findByRole("alertdialog");
    expect(dialog).toHaveTextContent(`The folder ${description}. Prismedia has ${expected} indexed here.`);
    expect(dialog).toHaveTextContent("remove every item in the library");
    expect(dialog).not.toHaveTextContent("The last scan kept");
    expect(rescanFileRoot).not.toHaveBeenCalled();
  });

  it("retains the destructive warning if storage checks fail", async () => {
    vi.mocked(fetchStorageIssues).mockRejectedValueOnce(new Error("offline"));
    await openRoot();
    await fireEvent.click(screen.getByRole("button", { name: "Rescan" }));
    const dialog = await screen.findByRole("alertdialog");
    expect(dialog).toHaveTextContent("Couldn’t check for missing files.");
    expect(dialog).toHaveTextContent("remove every item in the library");
    expect(rescanFileRoot).not.toHaveBeenCalled();
  });

  it("retains the provider scan path for a read-only library", async () => {
    vi.mocked(fetchFileRoots).mockResolvedValue({
      roots: [{ id: ROOT_ID, label: "Photos", path: "/media/photos", isReadOnly: true }],
    } as Awaited<ReturnType<typeof fetchFileRoots>>);
    await openRoot();
    await fireEvent.click(screen.getByRole("button", { name: "Rescan" }));
    expect(fetchStorageIssues).not.toHaveBeenCalled();
    expect(screen.queryByRole("alertdialog")).toBeNull();
    expect(rescanFileRoot).toHaveBeenCalledExactlyOnceWith({ rootId: ROOT_ID, path: null });
  });

  it("uploads every batch of nested folders with their paths", async () => {
    const pane = await openRoot();
    const nested = directoryEntry("Day 2", [numberedFiles("c", 100), numberedFiles("d", 5)]);

    await drop(pane, directoryEntry("Trip", [numberedFiles("a", 100), [...numberedFiles("b", 20), nested]]));

    await waitFor(() => expect(uploadFiles).toHaveBeenCalledOnce());
    const [rootId, targetPath, items] = vi.mocked(uploadFiles).mock.calls[0];
    const paths = (items as FileUploadItem[]).map((item) => item.relativePath);
    expect([rootId, targetPath]).toEqual([ROOT_ID, ""]);
    expect(new Set(paths).size).toBe(225);
    expect(paths).toEqual(expect.arrayContaining(["Trip/a-0.jpg", "Trip/b-19.jpg", "Trip/Day 2/c-99.jpg", "Trip/Day 2/d-4.jpg"]));
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
  });

  it("uploads nothing and names the folder when a later batch cannot be read", async () => {
    const pane = await openRoot();
    const unreadable = directoryEntry("Day 2", [numberedFiles("c", 100)], new DOMException("denied", "NotReadableError"));

    await drop(pane, directoryEntry("Trip", [[...numberedFiles("a", 3), unreadable]]));

    await expectPageError(/Nothing was uploaded because “Trip\/Day 2” could not be read/);
    expect(uploadFiles).not.toHaveBeenCalled();

    await fireEvent.click(screen.getByRole("button", { name: "Dismiss error" }));
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
  });

  it("uploads nothing when the browser cannot open one of the dropped items", async () => {
    const pane = await openRoot();

    await drop(pane, fileEntry("a.jpg"), null);

    await expectPageError(/Nothing was uploaded because “Unnamed item” could not be read/);
    expect(uploadFiles).not.toHaveBeenCalled();
  });

  it("says so when there is no folder to drop into", async () => {
    vi.mocked(fetchFileRoots).mockResolvedValue({ roots: [] });
    render(Page);

    await drop(screen.getByRole("region", { name: "File details" }), fileEntry("a.jpg"));

    await expectPageError(/no folder is selected/);
    expect(uploadFiles).not.toHaveBeenCalled();
  });

  it("shows a rejected upload once at page level and clears it when the retry succeeds", async () => {
    vi.mocked(uploadFiles).mockRejectedValueOnce(
      new ApiError("Trip/a-0.jpg is taken.", 409, PROBLEM_CODE.fileConflict),
    );
    const pane = await openRoot();

    await drop(pane, directoryEntry("Trip", [numberedFiles("a", 1)]));
    await expectPageError(/Trip\/a-0\.jpg is taken\. Rename the incoming file/);

    await drop(pane, directoryEntry("Trip 2", [numberedFiles("a", 1)]));
    await waitFor(() => expect(uploadFiles).toHaveBeenCalledTimes(2));
    await waitFor(() => expect(screen.queryByRole("alert")).not.toBeInTheDocument());
  });

  it("walks ancestors on deep links and supports opening a parent from the preview", async () => {
    const original = page.url;
    const paths = ["Coast", "Coast/North", "Coast/North/Light.jpg"];
    const entries = paths.map((path, index) => libraryEntry(path, index < 2 ? FILE_ENTRY_KIND.directory : FILE_ENTRY_KIND.file));
    vi.mocked(fetchFileChildren).mockImplementation(async (rootId, path = "") => ({
      rootId, path, entries: [entries[paths.indexOf(path) + 1]],
    }));
    vi.mocked(fetchFileDetail).mockImplementation(async (rootId, path = "") => ({
      entry: entries[paths.indexOf(path)], absolutePath: path, createdAt: null, linkedEntities: [], canPreview: false,
    }));
    try {
      page.url = new URL(`http://localhost/files?rootId=${ROOT_ID}&path=${encodeURIComponent(paths[2])}`) as typeof page.url;
      render(Page);
      expect(await screen.findByRole("heading", { name: "Light.jpg" })).toBeInTheDocument();
      await fireEvent.click(screen.getByRole("button", { name: "North" }));
      expect(await screen.findByRole("heading", { name: "North" })).toBeInTheDocument();
      expect(screen.getByRole("button", { name: "Open Light.jpg" })).toBeInTheDocument();
      expect(fetchFileChildren).toHaveBeenCalledTimes(3);
    } finally {
      page.url = original;
    }
  });

  it("drops filtered items from destructive selection and keeps cancellation safe", async () => {
    vi.mocked(fetchFileChildren).mockResolvedValue({ rootId: ROOT_ID, path: "", entries: [libraryEntry("one.jpg"), libraryEntry("two.jpg")] });
    const pane = await openRoot();
    await fireEvent.click(screen.getByRole("checkbox", { name: "Select all shown items" }));
    await fireEvent.input(screen.getByLabelText("Filter this folder"), { target: { value: "one" } });
    await fireEvent.click(screen.getByRole("button", { name: "Delete selected" }));
    const dialog = await screen.findByRole("alertdialog");
    expect(dialog).toHaveTextContent("one.jpg");
    expect(dialog).not.toHaveTextContent("two.jpg");
    await fireEvent.click(within(dialog).getByRole("button", { name: "Cancel" }));
    expect(deleteFile).not.toHaveBeenCalled();
    await waitFor(() => expect(screen.queryByRole("alertdialog")).toBeNull());
    await fireEvent.click(within(pane).getByRole("button", { name: "Delete selected" }));
    await fireEvent.click(await screen.findByRole("button", { name: "Delete permanently" }));
    await waitFor(() => expect(deleteFile).toHaveBeenCalledExactlyOnceWith(ROOT_ID, "one.jpg"));
  });

  it("moves with the folder chooser, preserving the selected names", async () => {
    vi.mocked(fetchFileChildren).mockImplementation(async (rootId, path = "") => ({
      rootId, path, entries: path ? [] : [libraryEntry("Trip", FILE_ENTRY_KIND.directory), libraryEntry("one.jpg"), libraryEntry("two.jpg")],
    }));
    await openRoot();
    for (const name of ["one.jpg", "two.jpg"]) {
      await fireEvent.click(screen.getByRole("checkbox", { name: `Select ${name}` }));
    }
    await fireEvent.click(screen.getByRole("button", { name: "Move" }));
    const dialog = await screen.findByRole("dialog");
    await fireEvent.click(within(dialog).getByRole("button", { name: "Move" }));
    expect(await within(dialog).findByText("Choose a different folder.")).toBeVisible();
    expect(moveFile).not.toHaveBeenCalled();
    await fireEvent.click(await within(dialog).findByRole("button", { name: "Trip" }));
    expect(within(dialog).getByRole("textbox")).toHaveValue("Trip");
    await fireEvent.click(within(dialog).getByRole("button", { name: "Move" }));
    await waitFor(() => expect(moveFile).toHaveBeenCalledTimes(2));
    expect(vi.mocked(moveFile).mock.calls.map(([request]) => request.targetPath)).toEqual(["Trip/one.jpg", "Trip/two.jpg"]);
  });

  it("returns to the parent folder after renaming and refreshes its entries", async () => {
    let name = "one.jpg";
    vi.mocked(fetchFileChildren).mockImplementation(async (rootId, path = "") => ({
      rootId, path, entries: [libraryEntry(name)],
    }));
    vi.mocked(fetchFileDetail).mockImplementation(async (_rootId, path = "") => ({
      entry: path ? libraryEntry(path) : { ...libraryEntry("", FILE_ENTRY_KIND.directory), name: "Photos" },
      absolutePath: path, createdAt: null, linkedEntities: [], canPreview: false,
    }));
    vi.mocked(renameFile).mockImplementation(async request => { name = request.name; return { scansQueued: 1 }; });
    await openRoot();
    await fireEvent.click(await screen.findByRole("button", { name: "Open one.jpg" }));
    await fireEvent.click(await screen.findByRole("button", { name: "Rename" }));
    const dialog = await screen.findByRole("dialog");
    await fireEvent.input(within(dialog).getByRole("textbox"), { target: { value: "new.jpg" } });
    await fireEvent.click(within(dialog).getByRole("button", { name: "Rename" }));
    expect(await screen.findByRole("button", { name: "Open new.jpg" })).toBeInTheDocument();
    expect(tree.props?.paths).toEqual(["Photos/", "Photos/new.jpg"]);
  });

  it("checks every destination before moving any selected files", async () => {
    vi.mocked(fetchFileChildren).mockResolvedValueOnce({ rootId: ROOT_ID, path: "", entries: [libraryEntry("one.jpg"), libraryEntry("two.jpg")] })
      .mockResolvedValue({ rootId: ROOT_ID, path: "Trip", entries: [libraryEntry("Trip/two.jpg")] });
    await openRoot();
    await fireEvent.click(screen.getByRole("checkbox", { name: "Select all shown items" }));
    await fireEvent.click(screen.getByRole("button", { name: "Move" }));
    const dialog = await screen.findByRole("dialog");
    await fireEvent.input(within(dialog).getByRole("textbox"), { target: { value: "Trip" } });
    await fireEvent.click(within(dialog).getByRole("button", { name: "Move" }));
    expect(await screen.findByText(/two.jpg.*already exists/)).toBeVisible();
    expect(moveFile).not.toHaveBeenCalled();
  });

  it("rechecks a partially written upload and only submits the remaining files after explicit approval", async () => {
    const pane = await openRoot();
    vi.mocked(uploadFiles).mockImplementationOnce(async (_root, _path, _files, options) => {
      options?.onProgress?.(1);
      vi.mocked(fetchFileChildren).mockResolvedValue({ rootId: ROOT_ID, path: "", entries: [libraryEntry("one.jpg"), libraryEntry("two.jpg")] });
      throw new TypeError("connection lost");
    });
    await drop(pane, fileEntry("one.jpg"), fileEntry("two.jpg"), fileEntry("three.jpg"));
    expect(await screen.findByText(/1\/3 confirmed/)).toBeVisible();
    await fireEvent.click(await screen.findByRole("button", { name: "Retry" }));
    const skip = await screen.findByRole("button", { name: "Skip existing and continue" });
    expect(uploadFiles).toHaveBeenCalledTimes(1);
    expect(screen.getByRole("alert")).toHaveTextContent("two.jpg");
    await fireEvent.click(skip);
    await waitFor(() => expect(uploadFiles).toHaveBeenCalledTimes(2));
    expect(vi.mocked(uploadFiles).mock.calls[1][2].map(item => item.relativePath)).toEqual(["three.jpg"]);
    expect(await screen.findByText(/2\/3 confirmed · 1 skipped/)).toBeInTheDocument();
    expect(tree.props?.paths).toContain("Photos/");
  });

  it("cancels the active request without changing the destination of queued work", async () => {
    const pane = await openRoot();
    vi.mocked(uploadFiles).mockImplementationOnce((_root, _path, _files, options) =>
      new Promise((_resolve, reject) => options?.signal?.addEventListener("abort", () => reject(options.signal?.reason))));
    await drop(pane, fileEntry("one.jpg"));
    await waitFor(() => expect(uploadFiles).toHaveBeenCalledOnce());
    await drop(pane, fileEntry("two.jpg"));
    await screen.findByText("Queued");
    await fireEvent.click(screen.getAllByRole("button", { name: "Cancel upload" })[0]);
    await waitFor(() => expect(uploadFiles).toHaveBeenCalledTimes(2));
    expect(vi.mocked(uploadFiles).mock.calls[0][3]?.signal?.aborted).toBe(true);
    expect(vi.mocked(uploadFiles).mock.calls[1].slice(0, 2)).toEqual([ROOT_ID, ""]);
    expect(await screen.findByText("Cancelled")).toBeInTheDocument();
  });
});
