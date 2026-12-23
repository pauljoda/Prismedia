import { Paper } from "@prismedia/ui-svelte";
import { describe, expect, it } from "vitest";
import { ENTITY_KIND, ENTITY_PAPER } from "$lib/api/generated/codes";
import { entityPaper, paperForPath } from "./entity-paper";

describe("entityPaper", () => {
  it("has a sheet for every paper the domain can declare", () => {
    expect(Paper.all.map(({ name }) => name).sort()).toEqual(Object.values(ENTITY_PAPER).sort());
  });

  it("keeps parts on the paper of the thing they belong to", () => {
    expect(entityPaper(ENTITY_KIND.videoSeason)).toBe(entityPaper(ENTITY_KIND.videoSeries));
    expect(entityPaper(ENTITY_KIND.videoEpisode)).toBe(entityPaper(ENTITY_KIND.videoSeries));
    expect(entityPaper(ENTITY_KIND.audioTrack)).toBe(entityPaper(ENTITY_KIND.audioLibrary));
  });
});

describe("paperForPath", () => {
  it("names library pages by the kind they list and leaves other pages neutral", () => {
    expect(paperForPath("/movies")).toBe(entityPaper(ENTITY_KIND.movie));
    expect(paperForPath("/settings")).toBeNull();
  });
});
