import { describe, expect, it } from "vitest";
import { COLLECTION_RULE_FIELD as FIELD, COLLECTION_RULE_OPERATOR as OP } from "$lib/api/generated/codes";
import { rulesReadyForPreview } from "$lib/collections/rule-editor";
import { ENTITY_KIND } from "$lib/entities/entity-codes";
import { areForPhotos, describeRules, rulesForPhotos } from "./album-rules";

const library = { id: "5f0c", label: "Phone" };

describe("album rules", () => {
  it("turns the tags and filters on screen into rules that only match photos", () => {
    const rules = rulesForPhotos(
      { favorite: true, ratingMin: 4, libraryRootId: library.id, organized: false, hideNsfw: true },
      ["sea", "sunset"],
    );

    expect(describeRules(JSON.stringify(rules), [library]))
      .toEqual(["sea", "sunset", "Phone", "Favorite", "Rating ≥ 4", "Not Organized"]);
    expect(areForPhotos(rules)).toBe(true);
    expect(rulesReadyForPreview(rules)).toBe(true);
  });

  it("leaves rules that reach other media, or use other fields, to the full editor", () => {
    const rules = rulesForPhotos({}, ["sea"]);
    const everything = { type: "condition" as const, entityTypes: [], field: FIELD.tags, operator: OP.in, value: ["sea"] };
    const duration = { ...everything, entityTypes: [ENTITY_KIND.image], field: FIELD.duration, operator: OP.greaterThan, value: 1 };

    expect(areForPhotos({ ...rules, children: [...rules.children, everything] })).toBe(false);
    expect(areForPhotos({ ...rules, children: [{ ...rules, children: [duration] }] })).toBe(false);
  });

  it("describes combined rules and ignores ones it cannot read", () => {
    const [sea] = rulesForPhotos({}, ["sea"]).children;
    const year = { type: "condition", entityTypes: [], field: FIELD.takenAt, operator: OP.between, value: ["2023-01-01", "2023-12-31"] };

    expect(describeRules(JSON.stringify({ type: "group", operator: "or", children: [sea, year] }))).toEqual(["sea or Date Taken 2023"]);
    expect(describeRules(JSON.stringify({ type: "group", operator: "not", children: [sea] }))).toEqual(["Not sea"]);
    expect(describeRules("not rules")).toEqual([]);
    expect(describeRules(null)).toEqual([]);
  });
});
