import { describe, expect, it, vi } from "vitest";
import { fetchEntity, type EntityCardFull } from "$lib/api/entities";
import { CAPABILITY_KIND, ENTITY_KIND } from "./entity-codes";
import { moviePlaybackSource } from "./movie-playback";

vi.mock("$lib/api/entities", () => ({ fetchEntity: vi.fn() }));

describe("movie playback source", () => {
  const signal = new AbortController().signal;
  const playable = [{ kind: CAPABILITY_KIND.playableVideo }];
  const video = { kind: ENTITY_KIND.video, parentEntityId: "film", hasSourceMedia: true };
  const movie = {
    id: "film", kind: ENTITY_KIND.movie, capabilities: [],
    childrenByKind: [{ kind: ENTITY_KIND.video, entities: [
      { ...video, id: "trailer", parentEntityId: "other" },
      { ...video, id: "missing", isWanted: true },
      { ...video, id: "first" },
      { ...video, id: "second", resumeSeconds: 1 },
    ] }],
  } as unknown as EntityCardFull;

  it("keeps the movie's own file ahead of other versions", async () => {
    const direct = { ...movie, capabilities: playable } as EntityCardFull;
    expect(await moviePlaybackSource(direct, signal)).toBe(direct);
    expect(fetchEntity).not.toHaveBeenCalled();
  });

  it("prefers an in-progress child and checks ownership again after loading", async () => {
    vi.mocked(fetchEntity)
      .mockResolvedValueOnce({ ...video, parentEntityId: "other", capabilities: playable } as EntityCardFull)
      .mockResolvedValueOnce({ ...video, id: "first", capabilities: playable } as EntityCardFull);
    expect((await moviePlaybackSource(movie, signal))?.id).toBe("first");
    expect(vi.mocked(fetchEntity).mock.calls.map(([id]) => id)).toEqual(["second", "first"]);
  });
});
