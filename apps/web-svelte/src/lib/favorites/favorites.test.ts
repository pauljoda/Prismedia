import { describe, expect, it, vi } from "vitest";
import { ENTITY_KIND, ENTITY_LIST_SORT, ENTITY_SORT_DIRECTION } from "$lib/api/generated/codes";
import { availability, defaultFilters, noRating, personalQuery } from "./favorites";
import { discoveryOnHome, setDiscoveryOnHome } from "./preferences";

describe("personal library", () => {
  it("requests the full favorites set by time saved and combines type, rating and source filters", () => {
    const filters = defaultFilters(false);
    expect(personalQuery(filters, false, true)).toMatchObject({
      hideNsfw: true, favorite: true, sort: ENTITY_LIST_SORT.favoritedAt,
      sortDirection: ENTITY_SORT_DIRECTION.descending,
    });
    expect(personalQuery({
      ...filters, term: "  Sea  ", stars: noRating, kind: ENTITY_KIND.movie,
      files: availability.missing, sort: ENTITY_LIST_SORT.title,
    }, false, false)).toMatchObject({
      query: "Sea", kind: ENTITY_KIND.movie, unrated: true, hasFile: false, hideNsfw: false,
      sortDirection: ENTITY_SORT_DIRECTION.ascending, ratingMin: undefined,
    });
  });

  it("keeps rated items independent of favorites and includes one-star ratings by default", () => {
    const filters = defaultFilters(true);
    expect(personalQuery(filters, true, true)).toMatchObject({
      favorite: undefined, ratingMin: 1, sort: ENTITY_LIST_SORT.rating,
    });
    expect(personalQuery({ ...filters, stars: "4", files: availability.available }, true, true))
      .toMatchObject({ ratingMin: 4, hasFile: true, favorite: undefined });
  });

  it("keeps discovery shelf visibility separate per profile, even when the browser rejects a write", () => {
    const prefs = new Map<string, string>();
    vi.stubGlobal("localStorage", {
      getItem: (key: string) => prefs.get(key),
      setItem: (key: string, value: string) => prefs.set(key, value),
    });
    try {
      expect(setDiscoveryOnHome("one", false)).toBe(true);
      expect(discoveryOnHome("one")).toBe(false);
      expect(discoveryOnHome("two")).toBe(true);
      vi.stubGlobal("localStorage", { setItem() { throw new Error("Disabled"); } });
      expect(setDiscoveryOnHome("one", true)).toBe(false);
    } finally {
      vi.unstubAllGlobals();
    }
  });
});
