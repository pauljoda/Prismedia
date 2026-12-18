import { beforeEach, describe, expect, it, vi } from "vitest";
import type { EntityCard, EntityCardFull } from "$lib/api/entities";
import { BOOK_FORMAT, BOOK_TYPE, CAPABILITY_KIND, ENTITY_FILE_ROLE, ENTITY_KIND, THUMBNAIL_HOVER_KIND } from "$lib/api/generated/codes";
import { describeActivity } from "./home-activity";
import { homeBookUsesAudio, homePlaybackId, resumeFromHome } from "./home-resume";

const route = vi.hoisted(() => ({
  goto: vi.fn(),
  navigating: { type: "goto", from: { url: { pathname: "/" } } },
  page: { state: {} as App.PageState },
}));
vi.mock("$app/navigation", () => route);
vi.mock("$app/state", () => route);

const item: EntityCard = {
  id: "title", kind: ENTITY_KIND.book, title: "Example", parentEntityId: null, sortOrder: null,
  coverUrl: null, coverThumbUrl: null, hoverKind: THUMBNAIL_HOVER_KIND.none, hoverUrl: null,
  hoverImages: [], meta: [], rating: null, isFavorite: false, isNsfw: false, isOrganized: false,
};
const book: EntityCardFull = {
  ...item, childrenByKind: [], relationships: [],
  capabilities: [
    { kind: CAPABILITY_KIND.bookMetadata, bookType: BOOK_TYPE.book, format: BOOK_FORMAT.pdf },
    { kind: CAPABILITY_KIND.files, items: [{ role: ENTITY_FILE_ROLE.source, path: "guide.pdf", mimeType: "application/pdf" }] },
    { kind: CAPABILITY_KIND.playableAudio, itemKind: ENTITY_KIND.audioTrack, preservesQueueOrder: true, supportsPlaybackRate: true },
  ],
};

describe("Home resume", () => {
  beforeEach(() => {
    route.goto.mockClear();
    route.page.state = {};
    route.navigating.type = "goto";
    route.navigating.from.url.pathname = "/";
  });

  it("launches the chapter's saved page, keeping Home as the return target", async () => {
    await resumeFromHome({ ...item, kind: ENTITY_KIND.comicInstallment, parentEntityId: "volume" }, "/comics/series/installments/title");
    const url = new URL(route.goto.mock.calls[0]![0], "https://example.test");
    expect(url.pathname).toBe("/entities/title/reader");
    expect([...url.searchParams]).toEqual([["returnTo", "/"]]);
  });

  it("uses the reading checkpoint when both formats are in progress and keeps listening separate", async () => {
    const mixed = { ...item, progressSeparate: true, progress: "0.45", listeningProgress: "0.2" };
    await resumeFromHome(mixed, "/books/title", book);
    expect(route.goto).toHaveBeenLastCalledWith("/books/title/reader?kind=book&id=title&returnTo=%2F&command=resume", { replaceState: false });

    const listening = { ...mixed, progress: null };
    expect(homeBookUsesAudio(listening, book)).toBe(true);
    await resumeFromHome(listening, "/books/title", book);
    expect(route.goto).toHaveBeenLastCalledWith("/books/title", { state: { homeResumeId: "title" } });
  });

  it("never replays a video from a deep link, reload or navigation history", async () => {
    expect(homePlaybackId()).toBeNull();
    await resumeFromHome({ ...item, kind: ENTITY_KIND.movie }, "/movies/title");
    expect(route.goto).toHaveBeenCalledWith("/movies/title", { state: { homeResumeId: "title" } });
    route.page.state = route.goto.mock.calls[0]![1].state;
    expect(homePlaybackId()).toBe("title");
    route.navigating.from.url.pathname = "/favorites";
    expect(homePlaybackId()).toBe("title");
    for (const type of ["link", "popstate", "enter"]) {
      route.navigating.type = type;
      expect(homePlaybackId()).toBeNull();
    }
  });
});

describe("Home activity", () => {
  it("keeps series, volume and chapter context without replacing the reader target", () => {
    const series = { ...item, id: "series", kind: ENTITY_KIND.comicSeries, title: "Series" };
    const volume = { ...item, id: "volume", kind: ENTITY_KIND.comicVolume, title: "Volume 1", parentEntityId: series.id };
    const chapter = { ...item, kind: ENTITY_KIND.comicInstallment, title: "Chapter 2", parentEntityId: volume.id, progress: 0.4 };
    const entry = { item: chapter, href: "/comics/series/installments/title" };
    expect(describeActivity(entry, { details: new Map(), parents: new Map<string, EntityCard>([[series.id, series], [volume.id, volume]]) }))
      .toMatchObject({ ...entry, title: "Series", subtitle: "Volume 1 · Chapter 2", position: "40%" });
    expect(describeActivity(entry)).toMatchObject({ ...entry, title: "Chapter 2", position: "40%" });
  });

  it("uses explicit film backdrops only, keeping position available without artwork", () => {
    const movie = { ...item, kind: ENTITY_KIND.movie, durationSeconds: 7800, resumeSeconds: 2160, coverUrl: "poster.jpg" };
    const entry = { item: movie, href: "/movies/title" };
    expect(describeActivity(entry)).toMatchObject({ backdrop: undefined, position: "1h 34m left" });
    const detail: EntityCardFull = {
      ...book, ...movie, capabilities: [{
        kind: CAPABILITY_KIND.images, supportedKinds: [], coverUrl: null, thumbnailUrl: null, thumbnail2xUrl: null,
        items: [{ kind: ENTITY_FILE_ROLE.backdrop, path: "scene.jpg", mimeType: null }],
      }],
    };
    const context = { details: new Map([[detail.id, detail]]), parents: new Map() };
    expect(describeActivity(entry, context).backdrop).toBe("scene.jpg");
    expect(describeActivity({ ...entry, item }, context).backdrop).toBeUndefined();
  });
});
