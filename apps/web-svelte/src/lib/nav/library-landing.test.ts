import { describe, expect, it } from "vitest";
import { ENTITY_KIND } from "$lib/entities/entity-codes";
import { buildNavCatalog, defaultNavPrefs, resolveNav } from "./nav-catalog";
import { libraryKinds, libraryLanding } from "./library-landing";

const catalog = buildNavCatalog();
const sections = resolveNav(catalog, defaultNavPrefs(catalog));
const group = (href: string) => sections.find(section => section.items.some(item => item.href === href))!;

describe("library group destinations", () => {
  it("opens a populated sibling without overriding an explicit choice", () => {
    const section = group("/movies");
    const available = new Set([ENTITY_KIND.videoSeries]);
    expect(libraryKinds(section)).not.toContain(ENTITY_KIND.videoEpisode);
    expect(libraryLanding(section, undefined, available).href).toBe("/series");
    expect(libraryLanding(section, "/videos", available).href).toBe("/videos");
    const filtered = { ...section, items: section.items.filter(item => item.href !== "/videos") };
    expect(libraryLanding(filtered, "/videos", available).href).toBe("/series");
  });

  it("prioritizes readable titles and never infers an eBook from an arbitrary book", () => {
    const books = group("/books");
    expect(libraryKinds(books)).toEqual([ENTITY_KIND.book, ENTITY_KIND.comicSeries]);
    expect(libraryLanding(books, undefined, new Set()).href).toBe("/books");
    expect(libraryLanding(books, undefined, new Set([ENTITY_KIND.comicSeries])).href).toBe("/comics");
    expect(libraryLanding(books, "/authors", new Set([ENTITY_KIND.book])).href).toBe("/authors");
  });

  it("keeps the menu for utility groups and groups customized to include utilities", () => {
    const overview = group("/");
    expect(libraryKinds(overview)).toEqual([]);
    expect(libraryKinds({ ...overview, items: [...overview.items, ...group("/movies").items] })).toEqual([]);
  });
});
