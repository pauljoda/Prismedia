import { fireEvent, render, screen, waitFor } from "@testing-library/svelte";
import { beforeEach, expect, it, vi } from "vitest";
import { PHOTO_REVIEW_LIST } from "$lib/api/generated/codes";
import { ALL_SEARCH_KINDS } from "$lib/search/models";
import { parseSearchParams } from "$lib/search/search-url";
import Attention from "./+page.svelte";

const api = vi.hoisted(() => ({
  admin: true, work: vi.fn(), storage: vi.fn(), entities: vi.fn(), thumbnails: vi.fn(), photos: vi.fn(),
}));
vi.mock("$lib/api/generated/prismedia", async original => ({
  ...await original<typeof import("$lib/api/generated/prismedia")>(),
  getAttentionWork: api.work, getAttentionStorage: api.storage,
}));
vi.mock("$lib/api/entities", () => ({ fetchEntities: api.entities, fetchEntityThumbnails: api.thumbnails }));
vi.mock("$lib/api/photo-review", () => ({ fetchPhotoReviewCounts: api.photos }));
vi.mock("$lib/stores/session.svelte", () => ({ useSession: () => ({ isAdmin: api.admin, user: { id: "reader" } }) }));
vi.mock("$lib/nsfw/store.svelte", () => ({ useNsfw: () => ({ mode: "off" }) }));
vi.mock("$lib/photos/photo-trash.svelte", () => ({ photoTrashOf: () => ({ ids: ["excluded"] }) }));

const queue = (...previewIds: string[]) => ({ count: previewIds.length, previewIds });
const empty = { matches: queue(), identifyErrors: queue(), failedDownloads: queue(), manualImports: queue() };
const ok = (data: unknown) => ({ status: 200, data });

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
  for (const request of [api.work, api.storage, api.entities, api.photos]) expect(request).not.toHaveBeenCalled();
});

it("uses the exact scope of the unorganized link and excludes photos already in trash", async () => {
  api.entities.mockResolvedValue({ totalCount: "42" });
  api.photos.mockResolvedValue({ [PHOTO_REVIEW_LIST.duplicates]: 2, [PHOTO_REVIEW_LIST.untagged]: 3 });
  render(Attention);
  const link = await screen.findByRole("link", { name: "Open in Search" }) as HTMLAnchorElement;
  const saved = parseSearchParams(new URL(link.href).searchParams);
  expect(saved.filters).toEqual({ organized: false, hasFile: true });
  expect(saved.kinds).toEqual(ALL_SEARCH_KINDS);
  expect(api.entities).toHaveBeenCalledWith(expect.objectContaining({
    ...saved.filters, hideNsfw: true, kind: saved.kinds.join(","), limit: 1,
  }), expect.anything());
  expect(api.photos).toHaveBeenCalledWith({ hideNsfw: true, excludedPhotoIds: ["excluded"] }, expect.anything());
  expect(screen.getByRole("link", { name: "Compare photos" })).toHaveAttribute("href", "/photos/review?list=" + PHOTO_REVIEW_LIST.duplicates);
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
  expect(screen.getByText("Archive appears empty")).toBeVisible();
  expect(screen.getAllByText(/800 files indexed/)).toHaveLength(1);
  for (const [name, href] of [
    ["Inspect library", "/settings/libraries#library-archive"], ["Review next", "/identify/next"],
    ["Inspect error", "/identify/problem"], ["Review import", "/downloads?acquisitionId=review"],
    ["Open download", "/downloads?acquisitionId=failed"],
  ]) expect(screen.getByRole("link", { name })).toHaveAttribute("href", href);
  expect(api.thumbnails).toHaveBeenCalledWith(["next", "second"], expect.objectContaining({ hideNsfw: true }));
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
