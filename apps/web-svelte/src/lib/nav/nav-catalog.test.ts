import { describe, expect, it } from "vitest";
import {
  buildNavCatalog,
  defaultNavPrefs,
  normalizeNavPrefs,
  resolveNav,
  type NavPrefs,
} from "./nav-catalog";

describe("defaultNavPrefs", () => {
  it("seeds the refreshed section order with Comics and eBooks under Books", () => {
    const prefs = defaultNavPrefs();
    expect(prefs.sections.map((s) => s.id)).toEqual([
      "overview",
      "video",
      "images",
      "audio",
      "books",
      "browse",
      "operate",
    ]);

    const books = prefs.sections.find((s) => s.id === "books");
    expect(books?.items).toEqual(["/authors", "/books", "/comics", "/ebooks"]);

    const video = prefs.sections.find((s) => s.id === "video");
    expect(video?.items).toEqual(["/movies", "/series", "/videos"]);
    expect(video?.accent).toBe("#b76337");

    const overview = prefs.sections.find((s) => s.id === "overview");
    expect(overview?.items).toEqual(["/", "/favorites", "/search", "/assistant", "/stats"]);

    const audio = prefs.sections.find((s) => s.id === "audio");
    expect(audio?.items).toEqual(["/audio", "/artists", "/tracks", "/playlists"]);

    const operate = prefs.sections.find((s) => s.id === "operate");
    expect(operate?.items).toContain("/downloads");
    expect(operate?.items.at(operate.items.indexOf("/identify") + 1)).toBe("/attention");

    expect(prefs.mobileFavorites).toEqual(["/files", "/videos", "/galleries", "/people"]);
  });
});

describe("resolveNav", () => {
  it("keeps Comics and eBooks and drops hrefs no longer in the catalog", () => {
    const catalog = buildNavCatalog();
    const prefs: NavPrefs = {
      v: 1,
      sections: [
        { id: "books", label: "Books", items: ["/books", "/comics", "/ebooks", "/gone"] },
      ],
      hidden: [],
      mobileFavorites: [],
    };
    const resolved = resolveNav(catalog, prefs);
    const books = resolved.find((s) => s.id === "books");
    // Kept prefs stay in the user's order; catalog items missing from prefs (Authors) append after.
    expect(books?.items.map((i) => i.href)).toEqual(["/books", "/comics", "/ebooks", "/authors"]);
  });
});

describe("normalizeNavPrefs", () => {
  it("accepts a server document using the `version` key", () => {
    const doc = {
      version: 1,
      sections: [
        {
          id: "books",
          label: "Books",
          items: ["/books"],
          collapsed: true,
          accent: "#0ab3e6",
        },
      ],
      hidden: ["/images"],
      mobileFavorites: ["/files", "/videos", "/galleries", "/people", "/extra"],
    };
    const prefs = normalizeNavPrefs(doc);
    expect(prefs).not.toBeNull();
    expect(prefs!.v).toBe(1);
    expect(prefs!.sections[0]).toEqual({
      id: "books",
      label: "Books",
      items: ["/books"],
      collapsed: true,
      accent: "#0ab3e6",
    });
    expect(prefs!.hidden).toEqual(["/images"]);
    // Mobile favorites are capped at four.
    expect(prefs!.mobileFavorites).toHaveLength(4);
  });

  it("migrates the former default audio order to Albums, Artists, Tracks", () => {
    const prefs = normalizeNavPrefs({
      version: 1,
      sections: [
        { id: "audio", label: "Audio", items: ["/artists", "/audio", "/tracks"] },
      ],
      hidden: [],
      mobileFavorites: [],
    });

    expect(prefs?.sections[0]?.items).toEqual(["/audio", "/artists", "/tracks"]);
  });

  it("places Needs attention by Identify on upgrade without moving an existing customization", () => {
    const previous = {
      version: 1,
      sections: [{ id: "custom", label: "Tools", items: ["/jobs", "/identify", "/files"] }],
    };
    const upgraded = normalizeNavPrefs(previous)!;
    expect(upgraded.sections[0].items).toEqual(["/jobs", "/identify", "/attention", "/files"]);
    expect(previous.sections[0].items).toEqual(["/jobs", "/identify", "/files"]);
    const customized = normalizeNavPrefs({
      ...previous,
      sections: [...previous.sections, { id: "quick", label: "Quick", items: ["/attention"] }],
      hidden: ["/attention"],
    })!;
    const resolved = resolveNav(buildNavCatalog(), customized);
    expect(resolved.flatMap(section => section.items).filter(item => item.href === "/attention")).toHaveLength(1);
    expect(resolved.find(section => section.id === "quick")?.items[0]).toMatchObject({
      href: "/attention", hidden: true, label: "Needs attention",
    });
  });

  it("drops unsafe persisted section accent values", () => {
    const prefs = normalizeNavPrefs({
      version: 1,
      sections: [
        { id: "safe", label: "Safe", items: ["/videos"], accent: "#ff571f" },
        { id: "unsafe", label: "Unsafe", items: ["/images"], accent: "url(javascript:bad)" },
      ],
      hidden: [],
      mobileFavorites: [],
    });

    expect(prefs?.sections[0]?.accent).toBe("#ff571f");
    expect(prefs?.sections[1]?.accent).toBeUndefined();
  });

  it("returns null for unusable shapes so callers fall back to defaults", () => {
    expect(normalizeNavPrefs(null)).toBeNull();
    expect(normalizeNavPrefs({ version: 2, sections: [] })).toBeNull();
    expect(normalizeNavPrefs({ version: 1, sections: "nope" })).toBeNull();
    expect(normalizeNavPrefs({ version: 1, sections: [] })).toBeNull();
  });
});
