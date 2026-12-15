import { cleanup, createEvent, fireEvent, render, screen, waitFor } from "@testing-library/svelte";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { page } from "$app/state";
import { fetchStorageIssues } from "$lib/api/attention";
import { fetchFileChildren, fetchFileDetail, fetchFileRoots, rescanFileRoot, uploadFiles, type FileUploadItem } from "$lib/api/files";
import { FILE_ENTRY_KIND, PROBLEM_CODE } from "$lib/api/generated/codes";
import { ApiError } from "$lib/api/orval-fetch";
import Page from "./+page.svelte";

vi.mock("$lib/api/files", async (importOriginal) => ({
  ...(await importOriginal<typeof import("$lib/api/files")>()),
  fetchFileRoots: vi.fn(),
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
});
