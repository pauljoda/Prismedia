import { describe, expect, it } from "vitest";
import type { EntityThumbnail } from "$lib/api/entities";
import type { EntityCapabilityProgressCapability } from "$lib/api/generated/model";
import { ENTITY_KIND } from "./entity-codes";
import { episodeDestination } from "./episode-playback";

const episode = (id: string, props: Partial<EntityThumbnail> = {}) =>
  ({ id, kind: ENTITY_KIND.videoEpisode, hasSourceMedia: true, ...props }) as EntityThumbnail;
const cursor = (currentEntityId: string, completedAt: string | null = null) =>
  ({ currentEntityId, completedAt }) as EntityCapabilityProgressCapability;

describe("series and season playback", () => {
  const missing = episode("missing", { hasSourceMedia: false });
  const wanted = episode("wanted", { isWanted: true });
  const fresh = episode("next");
  const partial = episode("special", { resumeSeconds: 0.75 });
  const watched = episode("watched", { progress: 1, resumeSeconds: 90 });

  it("skips unavailable episodes and does not offer an empty player", () => {
    expect(episodeDestination([missing, wanted])).toBeNull();
    expect(episodeDestination([missing, wanted, fresh])).toMatchObject({ target: fresh, label: "Play" });
  });

  it("honors an advanced cursor exactly once and skips a stale completed episode", () => {
    const items = [watched, missing, fresh, partial];
    for (const id of ["watched", "next"]) {
      expect(episodeDestination(items, cursor(id))).toMatchObject({ target: fresh, label: "Play next" });
    }
  });

  it("recovers a partial episode when the saved target was removed", () => {
    expect(episodeDestination([fresh, partial], cursor("removed"))).toMatchObject({
      first: fresh, target: partial, seconds: 0.75, label: "Resume",
    });
  });

  it("replays the first available episode from zero on completion", () => {
    expect(episodeDestination([missing, watched, partial], cursor("special", "2026-12-16"))).toMatchObject({
      target: watched, seconds: 0, label: "Play again", replay: true,
    });
  });
});
