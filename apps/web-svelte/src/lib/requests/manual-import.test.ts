import { describe, expect, it } from "vitest";
import { ENTITY_KIND } from "$lib/api/generated/codes";
import { importPlan, reconcileAssignments } from "./manual-import";

const review = {
  available: true,
  targets: [{ entityId: "a", title: "First" }, { entityId: "b", title: "Second" }],
  files: [
    { name: "one", sourceRelativePath: "one", sizeBytes: 14, canMap: true, suggestedTargetEntityId: "a" },
    { name: "two", sourceRelativePath: "two", sizeBytes: 18, canMap: true, suggestedTargetEntityId: "b" },
  ],
};

describe("reviewed file mappings", () => {
  it("never replaces cleared or removed files with a suggestion during refresh", () => {
    expect(reconcileAssignments(review, {})).toEqual({ a: "one", b: "two" });
    expect(reconcileAssignments(review, { a: "", b: "gone" })).toEqual({ a: "", b: "" });
  });

  it("drops blocked sources even if the server still suggests them", () => {
    const unsafe = { ...review, files: review.files.map(file => ({ ...file, isDangerous: true })) };
    expect(reconcileAssignments(unsafe, { b: "two" })).toEqual({ a: "", b: "" });
    expect(importPlan(unsafe, { a: "one" }, ENTITY_KIND.movie).ready).toBe(false);
  });

  it("allows a shared episode file but flags duplicate tracks and permits partial assignments", () => {
    const shared = { a: "one", b: "one" };
    expect(importPlan(review, shared, ENTITY_KIND.videoSeason).ready).toBe(true);
    expect(importPlan(review, shared, ENTITY_KIND.audio).ready).toBe(false);
    expect(importPlan(review, { a: "one", b: "" }, ENTITY_KIND.audio).ready).toBe(true);
  });
});
