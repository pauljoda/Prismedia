import { describe, expect, it, vi } from "vitest";
import { addCollectionItems, createCollection, fetchCollectionItems } from "$lib/api/collections";
import { fetchEntities, type EntityCard, type EntityCardFull } from "$lib/api/entities";
import { COLLECTION_MODE, ENTITY_KIND } from "$lib/api/generated/codes";
import type { CollectionItem } from "./models";
import { PlaylistSave, loadPlaylists, playlistSummary } from "./playlists";

vi.mock("$lib/api/collections", () => ({
  createCollection: vi.fn(), addCollectionItems: vi.fn(), fetchCollectionItems: vi.fn(),
}));
vi.mock("$lib/api/entities", () => ({ fetchEntities: vi.fn() }));

const collection = (id: string) => ({ id, kind: ENTITY_KIND.collection }) as EntityCard;
const member = (entityId: string, entityType: CollectionItem["entityType"] = ENTITY_KIND.audioTrack) =>
  ({ entityId, entityType }) as CollectionItem;

describe("Playlists", () => {
  it("preserves the first occurrence and retries a lost response without creating a second playlist", async () => {
    const created = { id: "list", title: "Night" } as EntityCardFull;
    vi.mocked(createCollection).mockResolvedValueOnce(created);
    vi.mocked(addCollectionItems).mockRejectedValueOnce(new Error("disconnected")).mockResolvedValueOnce({ count: 0 });
    vi.mocked(fetchCollectionItems).mockResolvedValueOnce([member("b"), member("a")]);

    const save = new PlaylistSave();
    await expect(save.save("Night", ["b", "a", "b"])).rejects.toThrow();
    await expect(save.save("Night", ["b", "a", "b"])).resolves.toEqual(created);
    expect(createCollection).toHaveBeenCalledExactlyOnceWith({ title: "Night", mode: COLLECTION_MODE.manual });
    expect(addCollectionItems).toHaveBeenCalledWith("list", { items: [member("b"), member("a")] });
  });

  it("finds music across pages, honors visibility and preserves mixed member order even when one lookup fails", async () => {
    vi.mocked(fetchEntities)
      .mockResolvedValueOnce({ items: [collection("film"), collection("offline")], nextCursor: "cursor", totalCount: 3 })
      .mockResolvedValueOnce({ items: [collection("mixed")], nextCursor: null, totalCount: 3 });
    const film = member("film", ENTITY_KIND.movie);
    const music = [member("b"), member("album", ENTITY_KIND.audioLibrary), member("a")];
    vi.mocked(fetchCollectionItems)
      .mockResolvedValueOnce([film])
      .mockRejectedValueOnce(new Error("offline"))
      .mockResolvedValueOnce([music[0]!, film, ...music.slice(1)]);

    const signal = new AbortController().signal;
    const result = await loadPlaylists(true, signal);
    expect(result.failures).toBe(1);
    expect(result.playlists).toEqual([{ collection: collection("mixed"), music, mixed: true }]);
    expect(playlistSummary(music, true)).toEqual("1 album · 2 tracks · Mixed");
    expect(fetchCollectionItems).toHaveBeenCalledWith("mixed", { hideNsfw: true, signal });
  });
});
