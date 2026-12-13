import { afterEach, describe, expect, it, vi } from "vitest";
import { PROBLEM_CODE } from "$lib/api/generated/codes";
import {
  excludeFile,
  fetchFileDetail,
  fileArchiveDownloadUrl,
  fileContentUrl,
  fileDownloadUrl,
  prepareFolderArchiveDownload,
  removeFileExclusion,
  uploadFiles,
} from "./files";

describe("files API", () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("posts watched-root uploads as multipart data without a json content type", async () => {
    const fetchMock = mockFetch({ scansQueued: 1 });

    await uploadFiles("root-1", "Incoming", [
      { file: new File(["clip"], "clip.mp4"), relativePath: "Season 1/clip.mp4" },
    ]);

    const [url, init] = fetchMock.mock.calls[0] as unknown as [string, RequestInit];
    expect(url).toBe("/api/files/upload");
    expect(init.method).toBe("POST");
    expect(init.body).toBeInstanceOf(FormData);
    expect(new Headers(init.headers).has("Content-Type")).toBe(false);

    const form = init.body as FormData;
    expect(form.get("rootId")).toBe("root-1");
    expect(form.get("targetPath")).toBe("Incoming");
    expect(form.get("relativePaths")).toBe("Season 1/clip.mp4");
    expect(form.get("files")).toBeInstanceOf(File);
  });

  it("uploads large drops in ordered batches and totals the queued scans", async () => {
    const fetchMock = mockFetchSequence(
      [{ scansQueued: 1 }, { scansQueued: "2" }, { scansQueued: 1 }],
      [200, 200, 200],
    );
    const items = uploadItems(513);
    const { signal } = new AbortController();

    const response = await uploadFiles("root-1", "Incoming", items, { signal });

    expect(response.scansQueued).toBe(4);
    const forms = fetchMock.mock.calls.map(([, init]) => init?.body as FormData);
    expect(forms.map((form) => form.getAll("files").length)).toEqual([250, 250, 13]);
    expect(forms.flatMap((form) => form.getAll("relativePaths"))).toEqual(
      items.map((item) => item.relativePath),
    );
    expect(forms.flatMap((form) => form.getAll("files").map((file) => (file as File).name))).toEqual(
      items.map((item) => item.file.name),
    );
    for (const form of forms) {
      expect(form.get("rootId")).toBe("root-1");
      expect(form.get("targetPath")).toBe("Incoming");
    }
    expect(fetchMock.mock.calls.every(([, init]) => init?.signal === signal)).toBe(true);
  });

  it("stops at the first failed batch and keeps its problem code", async () => {
    const fetchMock = mockFetchSequence(
      [{ scansQueued: 1 }, { code: PROBLEM_CODE.fileConflict, message: "Already exists." }],
      [200, 409],
    );

    await expect(uploadFiles("root-1", "", uploadItems(513))).rejects.toMatchObject({
      message: "Already exists.",
      problemCode: PROBLEM_CODE.fileConflict,
      status: 409,
    });
    expect(fetchMock).toHaveBeenCalledTimes(2);
  });

  it("builds encoded file content urls", () => {
    expect(fileContentUrl("root-1", "Season 1/clip 01.mp4")).toBe(
      "/api/files/content?rootId=root-1&path=Season+1%2Fclip+01.mp4",
    );
  });

  it("builds attachment urls for files and prepared archives", () => {
    expect(fileDownloadUrl("root-1", "Season 1/clip 01.mp4")).toBe(
      "/api/files/download?rootId=root-1&path=Season+1%2Fclip+01.mp4",
    );
    expect(fileArchiveDownloadUrl("archive-1")).toBe(
      "/api/files/archives/archive-1/content",
    );
  });

  it("starts folder preparation and reports polled compression progress", async () => {
    const fetchMock = mockFetchSequence([
      {
        id: "archive-1",
        fileName: "Season 1.zip",
        ready: false,
        progressPercent: "0",
        processedFiles: "0",
        totalFiles: "2",
        error: null,
      },
      {
        id: "archive-1",
        fileName: "Season 1.zip",
        ready: false,
        progressPercent: "50",
        processedFiles: "1",
        totalFiles: "2",
        error: null,
      },
      {
        id: "archive-1",
        fileName: "Season 1.zip",
        ready: true,
        progressPercent: "100",
        processedFiles: "2",
        totalFiles: "2",
        error: null,
      },
    ], [202, 200, 200]);
    const updates: number[] = [];

    const ready = await prepareFolderArchiveDownload("root-1", "Season 1", {
      pollIntervalMs: 0,
      onProgress: (preparation) => updates.push(preparation.progressPercent),
    });

    expect(ready.ready).toBe(true);
    expect(ready.processedFiles).toBe(2);
    expect(updates).toEqual([0, 50, 100]);
    expect(fetchMock.mock.calls.map(([url]) => url)).toEqual([
      "/api/files/archives",
      "/api/files/archives/archive-1",
      "/api/files/archives/archive-1",
    ]);
    expect(fetchMock.mock.calls[0]?.[1]?.body).toBe(
      JSON.stringify({ rootId: "root-1", path: "Season 1" }),
    );
  });

  it("normalizes file detail directory counts", async () => {
    mockFetch({
      entry: {
        rootId: "root-1",
        path: "",
        name: "Movies",
        kind: "directory",
        sizeBytes: null,
        mimeType: null,
        modifiedAt: null,
      },
      absolutePath: "/media/movies",
      createdAt: null,
      linkedEntities: [],
      canPreview: false,
      directoryFileCount: "3",
      directoryTotalSizeBytes: "1024",
    });

    const detail = await fetchFileDetail("root-1");

    expect(detail.directoryFileCount).toBe(3);
    expect(detail.directoryTotalSizeBytes).toBe(1024);
  });

  it("marks watched-root paths as excluded", async () => {
    const fetchMock = mockFetch({ scansQueued: "1" });

    const response = await excludeFile({ rootId: "root-1", path: "Skip/movie.mkv" });

    const [url, init] = fetchMock.mock.calls[0] as unknown as [string, RequestInit];
    expect(url).toBe("/api/files/exclusions");
    expect(init.method).toBe("POST");
    expect(init.body).toBe(JSON.stringify({ rootId: "root-1", path: "Skip/movie.mkv" }));
    expect(response.scansQueued).toBe(1);
  });

  it("removes watched-root path exclusions", async () => {
    const fetchMock = mockFetch({ scansQueued: 1 });

    await removeFileExclusion({ rootId: "root-1", path: "Skip/movie.mkv" });

    const [url, init] = fetchMock.mock.calls[0] as unknown as [string, RequestInit];
    expect(url).toBe("/api/files/exclusions?rootId=root-1&path=Skip%2Fmovie.mkv");
    expect(init.method).toBe("DELETE");
  });
});

function uploadItems(count: number) {
  return Array.from({ length: count }, (_, index) => ({
    file: new File(["page"], `${index}.jpg`),
    relativePath: `Gallery/${index}.jpg`,
  }));
}

function mockFetch(data: unknown) {
  const fetchMock = vi.fn(async () => new Response(JSON.stringify(data), {
    headers: { "content-type": "application/json" },
    status: 200,
  }));
  vi.stubGlobal("fetch", fetchMock);
  return fetchMock;
}

function mockFetchSequence(data: unknown[], statuses: number[]) {
  const responses = [...data];
  const responseStatuses = [...statuses];
  const fetchMock = vi.fn(async (_input: RequestInfo | URL, _init?: RequestInit) => new Response(JSON.stringify(responses.shift()), {
    headers: { "content-type": "application/json" },
    status: responseStatuses.shift() ?? 200,
  }));
  vi.stubGlobal("fetch", fetchMock);
  return fetchMock;
}
