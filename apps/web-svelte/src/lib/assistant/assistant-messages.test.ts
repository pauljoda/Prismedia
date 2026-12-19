import { describe, expect, it } from "vitest";
import { entityFacts, episodeTitle } from "./assistant-messages";

describe("episodeTitle", () => {
  it("drops a repeated series name and episode code", () => {
    expect(episodeTitle("Pocket Critters - S01E02 - Beach Day", "Pocket Critters", "S01E02")).toBe("Beach Day");
  });

  it("keeps a clean title and never returns an empty one", () => {
    expect(episodeTitle("Beach Day", "Pocket Critters", "S01E02")).toBe("Beach Day");
    expect(episodeTitle("Pocket Critters", "Pocket Critters", "")).toBe("Pocket Critters");
  });
});

describe("entityFacts", () => {
  it("reads one Entity, a title list, and nothing from unfinished steps", () => {
    const facts = { id: "a", kind: "movie", title: "Glass Harbor", owned: true, isWanted: false, childCount: 0 };
    expect(entityFacts({ id: "1", tool: "get_entity", state: "done", input: null, output: facts })).toEqual([facts]);
    expect(entityFacts({ id: "2", tool: "find_titles", state: "done", input: null, output: [facts, facts] })).toHaveLength(2);
    expect(entityFacts({ id: "3", tool: "find_titles", state: "running", input: null, output: null })).toEqual([]);
  });
});
