import { fireEvent, render, screen } from "@testing-library/svelte";
import { beforeEach, expect, it, vi } from "vitest";
import { ENTITY_KIND, THUMBNAIL_HOVER_KIND } from "$lib/api/generated/codes";
import type { EntityCard } from "$lib/api/entities";
import { clearEntityIndexPageCache } from "./entity-index-page.svelte";
import ReferenceLibrary from "./ReferenceLibrary.svelte";

const mocks = vi.hoisted(() => ({ list: vi.fn(), summary: vi.fn() }));
vi.mock("$lib/stores/session.svelte", () => ({ useSession: () => ({ isAdmin: false }) }));
vi.mock("$lib/nsfw/store.svelte", () => ({ useNsfw: () => ({ mode: "off" }) }));
vi.mock("$lib/api/entities", async original => ({
  ...await original<typeof import("$lib/api/entities")>(),
  fetchEntities: mocks.list,
  fetchEntityThumbnails: mocks.summary,
}));

const props = { id: "person-id", prefsKey: "test-person", title: "Credits", hideNsfw: true };
function item(kind: EntityCard["kind"], title: string): EntityCard {
  return {
    id: "related-id", kind, title, parentEntityId: null, parentKind: null,
    sortOrder: null, coverUrl: null, coverThumbUrl: null, hoverKind: THUMBNAIL_HOVER_KIND.none,
    hoverUrl: null, hoverImages: [], meta: [], rating: null, isFavorite: false, isNsfw: false,
    isOrganized: false,
  };
}

beforeEach(() => {
  localStorage.clear();
  clearEntityIndexPageCache();
  vi.clearAllMocks();
});

it("keeps every visible credit kind reachable across pages and scopes the server request to the selected kind", async () => {
  mocks.summary.mockResolvedValue([{ referenceCounts: [
    { kind: ENTITY_KIND.movie, count: 200 }, { kind: ENTITY_KIND.book, count: "1" },
  ] }]);
  mocks.list.mockImplementation(async ({ kind }) => kind === ENTITY_KIND.book
    ? { items: [item(ENTITY_KIND.book, "The Book")], totalCount: 1, nextCursor: null }
    : { items: [item(ENTITY_KIND.movie, "The Movie")], totalCount: 201, nextCursor: "later" });
  render(ReferenceLibrary, props);
  await screen.findByRole("link", { name: "The Movie" });
  expect(mocks.list.mock.lastCall?.[0]).not.toHaveProperty("relationshipCode");
  await fireEvent.click(await screen.findByRole("radio", { name: /Book.*1/ }));
  await screen.findByRole("link", { name: "The Book" });
  expect(screen.queryByRole("button", { name: "Clear search and filters" })).toBeNull();
  expect(mocks.list.mock.lastCall?.[0]).toMatchObject({
    referencedBy: props.id, kind: ENTITY_KIND.book, hideNsfw: true,
  });
  await fireEvent.click(screen.getByRole("radio", { name: "All 201" }));
  await screen.findByRole("link", { name: "The Movie" });
});

it("shows a retry if the related list fails, even without summary data", async () => {
  mocks.summary.mockRejectedValue(new Error("No summary"));
  mocks.list.mockRejectedValueOnce(new Error("Unavailable"))
    .mockResolvedValue({ items: [item(ENTITY_KIND.movie, "The Movie")], totalCount: 1, nextCursor: null });
  render(ReferenceLibrary, props);
  await fireEvent.click(await screen.findByRole("button", { name: "Retry" }));
  await screen.findByRole("link", { name: "The Movie" });
});

it("links chapters through the book when a volume sits between them", async () => {
  const chapter = {
    ...item(ENTITY_KIND.bookChapter, "The Chapter"),
    parentEntityId: "vol", parentKind: ENTITY_KIND.bookVolume,
  };
  mocks.list.mockResolvedValue({ items: [chapter], totalCount: 1, nextCursor: null });
  mocks.summary.mockResolvedValue([
    { id: "vol", kind: ENTITY_KIND.bookVolume, parentKind: ENTITY_KIND.book, parentEntityId: "book" },
  ]);
  render(ReferenceLibrary, props);
  expect(await screen.findByRole("link", { name: "The Chapter" })).toHaveAttribute("href", "/books/book/chapters/related-id");
  expect(mocks.summary).toHaveBeenCalledExactlyOnceWith(["vol"], { hideNsfw: true });
});
