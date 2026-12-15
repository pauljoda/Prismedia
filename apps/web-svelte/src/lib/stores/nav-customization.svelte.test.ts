import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

const saveNavLayout = vi.hoisted(() => vi.fn());
const fetchNavLayout = vi.hoisted(() => vi.fn());
vi.mock("$lib/api/nav-layout", () => ({ saveNavLayout, fetchNavLayout }));

import { NavCustomizationStore } from "./nav-customization.svelte";
import type { NavPrefs } from "$lib/nav/nav-catalog";

describe("NavCustomizationStore", () => {
  beforeEach(() => {
    vi.useFakeTimers();
    saveNavLayout.mockReset().mockResolvedValue(undefined);
    fetchNavLayout.mockReset();
  });
  afterEach(() => vi.useRealTimers());

  it("seeds the refreshed defaults including the Books section", () => {
    const store = new NavCustomizationStore();
    expect(store.prefs.sections.map((s) => s.id)).toContain("books");
  });

  it("filters restricted entries before rendering editors and filling the mobile bar", () => {
    const store = new NavCustomizationStore(href => href !== "/attention");
    store.prefs.mobileFavorites = ["/attention", "/movies", "/books", "/tracks"];
    expect(store.resolvedSections.flatMap(section => section.items.map(item => item.href))).not.toContain("/attention");
    expect(store.resolvedFavorites.map(item => item.href)).toEqual(["/movies", "/books", "/tracks", "/files"]);
    expect(store.favoritesFull).toBe(false);
    expect(store.toggleFavorite("/videos")).toBe(true);
    expect(store.resolvedFavorites.map(item => item.href)).toEqual(["/movies", "/books", "/tracks", "/videos"]);
  });

  it("shares visible groups and their colors between Browse and the sidebar", () => {
    const store = new NavCustomizationStore(href => href === "/books" || href === "/movies");
    store.setSectionAccent("books", "#0ab3e6");
    store.toggleHidden("/movies");
    expect(store.visibleSections).toMatchObject([
      { id: "books", accent: "#0ab3e6", items: [{ href: "/books" }] },
    ]);
  });

  it("keeps administrator placements intact when a member rearranges neighboring routes", () => {
    const store = new NavCustomizationStore(href => href !== "/attention");
    store.prefs.sections = [{ id: "custom", label: "Custom", items: ["/movies", "/attention", "/books"] }];
    store.moveItemWithinSection("custom", "/movies", 1);
    expect(store.prefs.sections[0].items).toEqual(["/books", "/attention", "/movies"]);
    store.setLayout([{ id: "custom", label: "Custom", items: ["/movies", "/books"] }]);
    expect(store.prefs.sections[0].items).toEqual(["/movies", "/attention", "/books"]);
  });

  it("debounces edits into a single server save", async () => {
    const store = new NavCustomizationStore();
    store.toggleHidden("/images");
    store.toggleHidden("/videos");
    expect(saveNavLayout).not.toHaveBeenCalled();
    await vi.runAllTimersAsync();
    expect(saveNavLayout).toHaveBeenCalledTimes(1);
    expect(saveNavLayout.mock.calls[0][0].hidden).toContain("/images");
  });

  it("persists validated section accent colors", async () => {
    const store = new NavCustomizationStore();
    store.setSectionAccent("books", "#0AB3E6");
    store.setSectionAccent("video", "not-a-color");

    expect(store.prefs.sections.find((section) => section.id === "books")?.accent).toBe("#0ab3e6");
    expect(store.prefs.sections.find((section) => section.id === "video")?.accent).not.toBe("not-a-color");

    await vi.runAllTimersAsync();
    expect(saveNavLayout).toHaveBeenCalledTimes(1);
  });

  it("hydrates from the server without re-persisting", async () => {
    const serverPrefs: NavPrefs = {
      v: 1,
      sections: [{ id: "custom", label: "Custom", items: ["/books"] }],
      hidden: [],
      mobileFavorites: [],
    };
    fetchNavLayout.mockResolvedValue(serverPrefs);
    const store = new NavCustomizationStore();
    await store.hydrateFromServer();
    expect(store.prefs.sections.map((s) => s.id)).toEqual(["custom"]);
    await vi.runAllTimersAsync();
    expect(saveNavLayout).not.toHaveBeenCalled();
  });

  it("does not clobber a user edit with a late server hydrate", async () => {
    fetchNavLayout.mockResolvedValue({
      v: 1,
      sections: [{ id: "custom", label: "Custom", items: ["/books"] }],
      hidden: [],
      mobileFavorites: [],
    });
    const store = new NavCustomizationStore();
    store.toggleHidden("/images"); // marks dirty
    await store.hydrateFromServer();
    expect(store.prefs.sections.map((s) => s.id)).not.toEqual(["custom"]);
  });
});
