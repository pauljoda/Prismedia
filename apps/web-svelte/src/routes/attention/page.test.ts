import { fireEvent, render, screen, waitFor } from "@testing-library/svelte";
import { beforeEach, expect, it, vi } from "vitest";
import { ENTITY_KIND, PHOTO_REVIEW_LIST } from "$lib/api/generated/codes";
import { ALL_SEARCH_KINDS } from "$lib/search/models";
import { parseSearchParams } from "$lib/search/search-url";
import Attention from "./+page.svelte";

const api = vi.hoisted(() => ({
  admin: true, work: vi.fn(), storage: vi.fn(), retry: vi.fn(), entities: vi.fn(), thumbnails: vi.fn(), photos: vi.fn(),
}));
vi.mock("$lib/api/generated/prismedia", async original => ({
  ...await original<typeof import("$lib/api/generated/prismedia")>(),
  getAttentionWork: api.work, getAttentionStorage: api.storage, retryAttentionStorage: api.retry,
}));
vi.mock("$lib/api/entities", () => ({ fetchEntities: api.entities, fetchEntityThumbnails: api.thumbnails }));
vi.mock("$lib/api/photo-review", () => ({ fetchPhotoReviewCounts: api.photos }));
vi.mock("$lib/stores/session.svelte", () => ({ useSession: () => ({ isAdmin: api.admin, user: { id: "reader" } }) }));
vi.mock("$lib/nsfw/store.svelte", () => ({ useNsfw: () => ({ mode: "off" }) }));
vi.mock("$lib/photos/photo-trash.svelte", () => ({ photoTrashOf: () => ({ ids: ["excluded"] }) }));

const queue = (...previewIds: string[]) => ({ count: previewIds.length, previewIds });
const empty = { matches: queue(), identifyErrors: queue(), failedDownloads: queue(), manualImports: queue() };
const ok = (data: unknown) => ({ status: 200, data });
const partial = { libraryRootId: "film", label: "Cinema", empty: false, partial: true, affectedFiles: "12" };

beforeEach(() => {
  vi.resetAllMocks();
  api.admin = true;
  api.work.mockResolvedValue(ok(empty));
  api.storage.mockResolvedValue(ok([]));
  api.photos.mockResolvedValue({});
  api.entities.mockResolvedValue({ totalCount: 0 });
  api.thumbnails.mockResolvedValue([]);
});

it("does not initiate any checks for members", () => {
  api.admin = false;
  render(Attention);
  expect(screen.getByText("Administrator access required")).toBeVisible();
  for (const request of [api.work, api.storage, api.retry, api.entities, api.photos]) expect(request).not.toHaveBeenCalled();
});

it("offers a routine retry only for a partial library, keeping Inspect available for every root", async () => {
  api.storage.mockResolvedValue(ok([
    { libraryRootId: "offline", label: "Archive", empty: false, affectedFiles: 50 },
    { libraryRootId: "empty", label: "Photos", empty: true, affectedFiles: 10 },
    partial,
  ]));
  render(Attention);
  expect(await screen.findByText("Scan paused")).toBeVisible();
  expect(screen.getAllByText(/couldn’t find 12 files/)).toHaveLength(1);
  expect(screen.getByText(/kept the catalog intact/)).toHaveTextContent("Reconnect the storage");
  expect(screen.getByText("Unavailable")).toBeVisible();
  expect(screen.getByText("Appears empty")).toBeVisible();
  expect(screen.getAllByRole("link", { name: "Inspect library" }).map(link => link.getAttribute("href"))).toEqual([
    "/settings/libraries#library-offline", "/settings/libraries#library-empty", "/settings/libraries#library-film",
  ]);
  expect(screen.getAllByRole("button", { name: "Retry scan" })).toHaveLength(1);
  expect(screen.getByText("3 folders · 72 files affected")).toBeVisible();
  await fireEvent.click(screen.getByRole("button", { name: "What happens when I rescan?" }));
  expect(await screen.findByText(/An empty folder can clear/)).toBeVisible();
  expect(api.retry).not.toHaveBeenCalled();
});

it("prevents duplicate retries and keeps held files visible until a fresh storage check", async () => {
  let finish!: (data: unknown) => void;
  api.retry.mockReturnValueOnce(new Promise(resolve => { finish = resolve; }));
  api.storage.mockResolvedValueOnce(ok([partial]));
  render(Attention);
  const retry = await screen.findByRole("button", { name: "Retry scan" });
  const refresh = screen.getByRole("button", { name: "Refresh checks" });
  await fireEvent.click(retry);
  expect(api.retry).toHaveBeenCalledExactlyOnceWith("film", { hideNsfw: true });
  expect(retry).toBeDisabled();
  expect(refresh).toBeDisabled();
  finish(ok({ scansQueued: "2" }));
  expect(await screen.findByText(/Scan queued. Refresh checks/)).toBeVisible();
  expect(retry).toBeDisabled();
  expect(screen.getByText("Scan paused")).toBeVisible();
  expect(api.storage).toHaveBeenCalledOnce();
  expect(screen.getByRole("link", { name: "Open Jobs" })).toHaveAttribute("href", "/jobs");
  await fireEvent.click(refresh);
  expect(await screen.findByText("Nothing needs attention")).toBeVisible();
  expect(api.retry).toHaveBeenCalledOnce();
});

it("keeps retries scoped to each root and explains both request failure and deduplication", async () => {
  api.storage.mockResolvedValue(ok([partial, { ...partial, libraryRootId: "books", label: "Reading", affectedFiles: 1 }]));
  api.retry.mockResolvedValueOnce({ status: 403, data: { message: "internal detail" } })
    .mockResolvedValueOnce(ok({ scansQueued: 0 }));
  render(Attention);
  const [first, second] = await screen.findAllByRole("button", { name: "Retry scan" });
  expect(screen.getByText(/couldn’t find 1 file\./)).toBeVisible();
  await fireEvent.click(second);
  expect(await screen.findByRole("alert")).toHaveTextContent("Couldn’t confirm the scan");
  expect(second).toBeEnabled();
  await fireEvent.click(second);
  expect(await screen.findByText(/No new scan queued/)).toBeVisible();
  expect(api.retry).toHaveBeenLastCalledWith("books", { hideNsfw: true });
  expect(first).toBeEnabled();
  expect(second).toBeDisabled();
  expect(screen.queryByRole("alert")).toBeNull();
});

it("uses the exact scope of the unorganized link and excludes photos already in trash", async () => {
  api.entities.mockResolvedValue({ totalCount: "42" });
  api.photos.mockResolvedValue({ [PHOTO_REVIEW_LIST.duplicates]: 2, [PHOTO_REVIEW_LIST.untagged]: 3 });
  render(Attention);
  const link = await screen.findByRole("link", { name: /Open in Search/ }) as HTMLAnchorElement;
  const saved = parseSearchParams(new URL(link.href).searchParams);
  expect(saved.filters).toEqual({ organized: false, hasFile: true });
  expect(saved.kinds).toEqual(ALL_SEARCH_KINDS);
  expect(api.entities).toHaveBeenCalledWith(expect.objectContaining({
    ...saved.filters, hideNsfw: true, kind: saved.kinds.join(","), limit: 1,
  }), expect.anything());
  expect(api.photos).toHaveBeenCalledWith({ hideNsfw: true, excludedPhotoIds: ["excluded"] }, expect.anything());
  expect(screen.getByRole("link", { name: /Compare photos/ })).toHaveAttribute("href", "/photos/review?list=" + PHOTO_REVIEW_LIST.duplicates);
  expect(screen.getByText("42 unorganized items")).toBeVisible();
});

it("retains the next decision when previews fail and targets each exact destination", async () => {
  api.storage.mockResolvedValue(ok([{ libraryRootId: "archive", empty: true, label: "Archive", affectedFiles: 800 }]));
  api.work.mockResolvedValue(ok({
    matches: { count: "20", previewIds: ["next", "second"] }, identifyErrors: queue("problem"),
    failedDownloads: queue("failed"), manualImports: queue("review"),
  }));
  api.thumbnails.mockRejectedValue(new Error("Unavailable artwork"));
  render(Attention);
  await screen.findByText("20 metadata matches to review");
  expect(screen.getByText("Appears empty")).toBeVisible();
  expect(screen.getAllByText(/800 files indexed/)).toHaveLength(1);
  for (const [name, href] of [
    ["Inspect library", "/settings/libraries#library-archive"], ["Review next", "/identify/next"],
    ["Inspect error", "/identify/problem"], ["Review import", "/downloads?acquisitionId=review"],
    ["Open download", "/downloads?acquisitionId=failed"],
  ]) expect(screen.getByRole("link", { name })).toHaveAttribute("href", href);
  expect(api.thumbnails).toHaveBeenCalledWith(["next", "second", "problem"], expect.objectContaining({ hideNsfw: true }));
});

it("keeps working checks visible, never claims all clear after failure and retries", async () => {
  api.storage.mockRejectedValueOnce(new Error("unavailable"));
  api.work.mockResolvedValueOnce(ok({ ...empty, matches: queue("next") }));
  render(Attention);
  await screen.findByText("Some checks didn’t finish");
  expect(screen.getByRole("link", { name: "Review next" })).toBeVisible();
  expect(screen.queryByText("Nothing needs attention")).toBeNull();
  await fireEvent.click(screen.getByRole("button", { name: "Try again" }));
  await screen.findByText("Nothing needs attention");
  expect(api.storage).toHaveBeenCalledTimes(2);
  expect(screen.queryByText("Some checks didn’t finish")).toBeNull();
});

it("discards stale reads during refresh and does not announce success while checks are pending", async () => {
  let finish!: (data: unknown) => void;
  api.work.mockReturnValueOnce(new Promise(resolve => { finish = resolve; }));
  api.photos.mockRejectedValueOnce(new Error("unavailable"));
  render(Attention);
  await screen.findByText("Checking your library");
  expect(screen.queryByText("Nothing needs attention")).toBeNull();
  const signal = api.work.mock.calls[0][1].signal;
  await fireEvent.click(await screen.findByRole("button", { name: "Try again" }));
  await screen.findByText("Nothing needs attention");
  expect(signal.aborted).toBe(true);
  finish(ok({ ...empty, matches: queue("gone") }));
  await waitFor(() => expect(screen.queryByRole("link", { name: "Review next" })).toBeNull());
  expect(api.thumbnails).not.toHaveBeenCalled();
});

it("keeps identification previews with their own queues even when artwork arrives out of order", async () => {
  api.work.mockResolvedValue(ok({ ...empty, matches: queue("first", "second"), identifyErrors: queue("error") }));
  api.thumbnails.mockResolvedValue(["error", "second", "first"].map(id => ({
    id, kind: ENTITY_KIND.movie, title: "Movie " + id, hoverImages: [], meta: [],
  })));
  render(Attention);
  await screen.findByRole("link", { name: "Movie error" });
  expect(screen.getAllByRole("link", { name: /Movie / }).map(link => link.getAttribute("href")))
    .toEqual(["/identify/first", "/identify/second", "/identify/error"]);
  expect(api.thumbnails).toHaveBeenCalledOnce();
});
