import { describe, expect, it } from "vitest";
import { ENTITY_KIND } from "$lib/entities/entity-codes";
import { comicReadingAction, readableChapters } from "./comic-reading";

const chapters = [{ id: "one" }, { id: "two" }];
const saved = { currentEntityId: "two", completedAt: null, consumedPercent: "0.625" };

describe("comic reading actions", () => {
  it("opens the first available release in order, keeping empty or wanted entries out of the reader", () => {
    const release = { kind: ENTITY_KIND.comicInstallment, hasSourceMedia: true };
    const available = readableChapters([
      { ...release, id: "pending", isWanted: true },
      { ...release, id: "missing", hasSourceMedia: false },
      { ...release, id: "volume", kind: ENTITY_KIND.comicVolume },
      ...chapters.map(item => ({ ...release, ...item })),
    ]);
    expect(available.map(item => item.id)).toEqual(["one", "two"]);
    expect(comicReadingAction(null, available)).toMatchObject({ label: "Read", target: "one" });
    expect(comicReadingAction(null, [], saved)).toBeNull();
  });

  it("uses the same saved chapter on the series, its volume and the chapter itself", () => {
    for (const action of [
      comicReadingAction(null, chapters, saved),
      comicReadingAction(null, chapters.slice(1), saved),
      comicReadingAction("two", [], saved),
    ]) {
      expect(action).toMatchObject({ label: "Resume", target: "two", reset: false, coverage: 62.5 });
    }
  });

  it("cannot resume a removed chapter or escape the selected volume", () => {
    expect(comicReadingAction(null, chapters.slice(0, 1), saved)).toMatchObject({ target: "one", label: "Read" });
    expect(comicReadingAction("one", [], saved)).toMatchObject({ target: "one", label: "Read" });
  });

  it("uses local chapter progress when a parent bookmark is stale and skips finished chapters", () => {
    const finished = { id: "one", progress: 1 };
    const second = { id: "next", progress: "0.4" };
    expect(comicReadingAction(null, [finished, second], saved)).toMatchObject({
      label: "Resume", target: second.id, first: finished.id,
    });
    expect(comicReadingAction(null, [finished, { id: "next" }])).toMatchObject({ label: "Read", target: "next" });
  });

  it("re-reads from the beginning even when the saved chapter is last", () => {
    const done = { ...saved, completedAt: "2026-08-13T12:00:00Z" };
    expect(comicReadingAction(null, chapters, done)).toMatchObject({ target: "one", label: "Re-read", reset: true });
    expect(comicReadingAction("two", [], done)).toMatchObject({ target: "two", label: "Re-read", reset: true });
  });
});
