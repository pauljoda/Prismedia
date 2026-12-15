import { describe, expect, it } from "vitest";
import { ENTITY_KIND, ENTITY_LIST_STATUS } from "$lib/api/generated/codes";
import { ALL_SEARCH_KINDS } from "./models";
import { hasSearchCriteria, parseSearchParams, searchHref } from "./search-url";

const person = "11111111-aaaa-4000-8000-111111111111";
const tag = "22222222-bbbb-4000-8000-222222222222";
const library = "33333333-cccc-4000-8000-333333333333";

describe("library search links", () => {
  it("restores a filtered text query with both required relationships and explicit false values", () => {
    const search = {
      query: "Film #1 & the café",
      kinds: [ENTITY_KIND.movie, ENTITY_KIND.video],
      minRating: 4,
      filters: {
        favorite: true,
        organized: false,
        hasFile: false,
        status: ENTITY_LIST_STATUS.unwatched,
        libraryRootId: library,
        durationMaxSeconds: 5400,
        relationIds: [person, tag].join(","),
      },
    };
    const href = searchHref(search);
    const parsed = parseSearchParams(new URL(href, "http://localhost").searchParams);
    expect(parsed).toEqual(search);
    expect(searchHref(parsed)).toBe(href);
  });

  it("rejects malformed and unknown filters, with no unrestricted search on an empty URL", () => {
    const params = new URLSearchParams({
      favorite: "false", organized: "maybe", hasFile: "any", kinds: "not-a-kind",
      ratingMin: "6", libraryRootId: "wrong", relationIds: "wrong", durationMaxSeconds: "2.5",
      status: "invalid", hideNsfw: "false",
    });
    const search = parseSearchParams(params);
    expect(search).toEqual({ query: "", kinds: ALL_SEARCH_KINDS, minRating: null, filters: {} });
    expect(searchHref(search)).toBe("/search");
    expect(hasSearchCriteria(search)).toBe(false);
    expect(hasSearchCriteria({ query: " ", filters: { hasFile: undefined, status: "" } })).toBe(false);
  });

  it("allows a blank query when constrained, keeps one-character queries pending, and deduplicates IDs", () => {
    expect(hasSearchCriteria({ query: "   ", minRating: 1 })).toBe(true);
    expect(hasSearchCriteria({ query: "", kinds: [ENTITY_KIND.movie] })).toBe(true);
    expect(hasSearchCriteria({ query: "", filters: { organized: false } })).toBe(true);
    expect(hasSearchCriteria({ query: "a", filters: { favorite: true } })).toBe(false);
    expect(hasSearchCriteria({ query: "up" })).toBe(true);
    const search = parseSearchParams(new URLSearchParams({
      kinds: [ENTITY_KIND.movie, ENTITY_KIND.movie].join(","),
      relationIds: [person, person.toUpperCase(), tag].join(","),
    }));
    expect(search.filters.relationIds).toBe([person, tag].join(","));
    expect(search.kinds).toEqual([ENTITY_KIND.movie]);
  });

  it("never sends an empty identifier in a relationship query", () => {
    const params = new URLSearchParams({ relationIds: "00000000-0000-0000-0000-000000000000" });
    expect(parseSearchParams(params).filters).toEqual({});
  });

  it.each(["-1", "0", "1e4", "2147483648"])("ignores duration values outside the API's positive integer range (%s)", raw => {
    expect(parseSearchParams(new URLSearchParams({ durationMaxSeconds: raw })).filters).toEqual({});
  });
});
