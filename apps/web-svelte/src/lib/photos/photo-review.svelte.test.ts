import { beforeEach, describe, expect, it, vi } from "vitest";
import type { EntityCard } from "$lib/api/entities";
import { updateEntityFlags } from "$lib/api/entity-mutations";
import { PHOTO_REVIEW_LIST } from "$lib/api/generated/codes";
import {
  fetchPhotoGroups,
  fetchPhotosToReview,
  setPhotosCompared,
  setPhotosKept,
  type PhotoGroupMember,
} from "$lib/api/photo-review";
import { PhotoGroupReview, PhotoReviewSession } from "./photo-review.svelte";
import { PhotoTrash } from "./photo-trash.svelte";

vi.mock("$lib/api/entity-mutations", () => ({ updateEntityFlags: vi.fn() }));
vi.mock("$lib/api/photo-review", () => ({
  fetchPhotoGroups: vi.fn(),
  fetchPhotosToReview: vi.fn(),
  setPhotosCompared: vi.fn(),
  setPhotosKept: vi.fn(),
}));

const photo = (id: string, isOrganized = false) => ({ id, isOrganized }) as EntityCard;
const member = (id: string) => ({ photo: photo(id) }) as PhotoGroupMember;

/** A list holding the given photos, which leaves out the excluded ones like the server does. */
function library(ids: string[]) {
  vi.mocked(fetchPhotosToReview).mockImplementation(async (_list, { excludedPhotoIds }, limit) => {
    const open = ids.filter((id) => !excludedPhotoIds.includes(id));
    return { items: open.slice(0, limit).map((id) => photo(id)), total: open.length };
  });
}

describe("photo review", () => {
  let trash: PhotoTrash;

  beforeEach(() => {
    vi.clearAllMocks();
    vi.mocked(setPhotosKept).mockResolvedValue(undefined);
    vi.mocked(setPhotosCompared).mockResolvedValue(undefined);
    localStorage.clear();
    trash = new PhotoTrash("user");
  });

  async function startSession(ids: string[]) {
    library(ids);
    const session = new PhotoReviewSession(PHOTO_REVIEW_LIST.new, trash, false);
    await session.load();
    return session;
  }

  it("goes through a list once, in order, however many photos it holds", async () => {
    const ids = Array.from({ length: 95 }, (_, index) => `photo-${index}`);
    const session = await startSession(ids);
    expect(session.left).toBe(95);

    const seen: string[] = [];
    while (!session.finished && seen.length < 200) {
      if (!session.current) {
        await Promise.resolve();
        continue;
      }
      seen.push(session.current.id);
      await (seen.length % 2 ? session.keep() : session.moveToTrash());
    }

    expect(seen).toEqual(ids);
    expect(trash.ids).toHaveLength(47);
    expect(new PhotoTrash("user").ids).toEqual(trash.ids);
  });

  it("undoes decisions from the last one back", async () => {
    const session = await startSession(["one", "two", "three"]);
    await session.keep();
    await session.moveToTrash();
    await session.skip();
    expect(session.finished).toBe(true);

    await session.undo();
    expect(session.current?.id).toBe("three");
    await session.undo();
    expect([session.current?.id, trash.ids]).toEqual(["two", []]);
    await session.undo();
    expect(session.current?.id).toBe("one");
    expect(setPhotosKept).toHaveBeenLastCalledWith(["one"], false);
    expect(updateEntityFlags).toHaveBeenCalledWith("one", { isOrganized: false });
    expect([session.left, session.canUndo]).toEqual([3, false]);
  });

  it("returns to a photo whose decision could not be saved", async () => {
    const session = await startSession(["one", "two"]);
    vi.mocked(setPhotosKept).mockRejectedValueOnce(new Error("Server unavailable"));

    await session.keep();

    expect([session.current?.id, session.error, session.left, session.canUndo]).toEqual(["one", "Server unavailable", 2, false]);
  });

  it("takes a photo out of the trash when it is kept after all", async () => {
    const session = await startSession(["one", "two"]);
    await session.moveToTrash();
    session.goTo(0);
    await session.keep();
    expect([trash.ids, session.current?.id]).toEqual([[], "two"]);

    await session.undo();
    expect(trash.ids).toEqual(["one"]);
  });

  it("trashes only rejected photos and brings a settled group back on undo", async () => {
    vi.mocked(fetchPhotoGroups).mockResolvedValue({
      groups: [[member("best"), member("worse"), member("worst")], [member("original"), member("copy")]],
      total: 2,
    });
    const review = new PhotoGroupReview(PHOTO_REVIEW_LIST.similar, trash, false);
    await review.load();
    expect(review.rejected).toEqual([]);

    review.keepBestInAll();
    review.toggle(review.groups[0], "worse");
    expect(review.rejected.map(({ photo }) => photo.id)).toEqual(["worst", "copy"]);
    expect(trash.ids).toEqual([]);

    await review.settle([review.groups[0]]);
    expect(trash.ids).toEqual(["worst"]);
    expect(setPhotosCompared).toHaveBeenCalledWith(["best", "worse"], true);
    expect(review.groups.map((group) => group.members[0].photo.id)).toEqual(["original"]);

    await review.undo();
    expect([trash.ids, review.groups.length, review.total]).toEqual([[], 2, 2]);
    expect(setPhotosCompared).toHaveBeenLastCalledWith(["best", "worse"], false);
  });
});
