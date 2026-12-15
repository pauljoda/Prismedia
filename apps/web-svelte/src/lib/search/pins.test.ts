import { beforeEach, expect, it, vi } from "vitest";
import { ENTITY_KIND, ENTITY_LIST_STATUS } from "$lib/api/generated/codes";
import { ALL_SEARCH_KINDS } from "./models";
import { createSearchPin, fetchPinCards, listSearchPins, sameSearch, suggestedPinName } from "./pins";
import { searchHref, type SearchCriteria } from "./search-url";
import { suggestions } from "./discovery";

const mocks = vi.hoisted(() => ({ list: vi.fn(), create: vi.fn(), search: vi.fn() }));
vi.mock("$lib/api/generated/prismedia", () => ({
  listSearchPins: mocks.list, createSearchPin: mocks.create, renameSearchPin: vi.fn(), deleteSearchPin: vi.fn(),
}));
vi.mock("./entity-search", async original => ({
  ...await original<typeof import("./entity-search")>(), searchEntities: mocks.search,
}));

const first = "10000000-0000-4000-8000-100000000001";
const second = "10000000-0000-4000-8000-100000000002";
const criteria: SearchCriteria = {
  query: "  Dune  ", kinds: [ENTITY_KIND.movie, ENTITY_KIND.video], minRating: 4,
  filters: {
    favorite: true, hasFile: false, organized: false, durationMaxSeconds: 7200,
    status: ENTITY_LIST_STATUS.unwatched, libraryRootId: first, relationIds: [first, second].join(","),
  },
};
beforeEach(() => vi.resetAllMocks());

it("persists every filter including negative choices and reopens exactly the same search", async () => {
  mocks.create.mockImplementation(data => ({ status: 201, data: { ...data, id: first } }));
  const saved = await createSearchPin("  Sci-fi  ", criteria);
  expect(saved.name).toBe("Sci-fi");
  expect(searchHref(saved.criteria)).toBe(searchHref(criteria));
  const wire = JSON.parse(JSON.stringify(mocks.create.mock.calls[0][0].criteria));
  expect(wire).toEqual({
    query: "Dune", kinds: expect.arrayContaining([ENTITY_KIND.movie, ENTITY_KIND.video]), ratingMin: 4,
    favorite: true, hasFile: false, organized: false, durationMaxSeconds: 7200,
    status: ENTITY_LIST_STATUS.unwatched, libraryRootId: first, relationIds: [first, second],
  });
  expect(sameSearch(saved.criteria, { ...criteria, kinds: [ENTITY_KIND.video, ENTITY_KIND.movie],
    filters: { ...criteria.filters, relationIds: [second, first].join(",") } })).toBe(true);
  expect(sameSearch(saved.criteria, { ...criteria, minRating: 3 })).toBe(false);
});

it("uses the discovery names and keeps all media types open to future additions", async () => {
  for (const preset of suggestions) expect(suggestedPinName(preset.criteria)).toBe(preset.label);
  expect(suggestedPinName({ query: "x".repeat(59) + "🍿" })).toHaveLength(59);
  mocks.list.mockResolvedValue({ status: 200, data: [{ id: first, name: "All", criteria: { query: "Ocean", kinds: [] } }] });
  const [item] = await listSearchPins();
  expect(item.criteria.kinds).toEqual(ALL_SEARCH_KINDS);
  expect(sameSearch(item.criteria, { query: "Ocean" })).toBe(true);
});

it("reapplies visibility on every preview and distinguishes failed lookups from empty results", async () => {
  const signal = new AbortController().signal;
  const pin = { id: first, name: "Shelf", criteria };
  mocks.search.mockResolvedValueOnce({ groups: [] }).mockResolvedValueOnce({ groups: [], partialFailure: true });
  await expect(fetchPinCards(pin, true, signal)).resolves.toEqual([]);
  expect(mocks.search).toHaveBeenCalledWith(expect.objectContaining({ ...criteria, signal, hideNsfw: true }));
  await expect(fetchPinCards(pin, false, signal)).rejects.toThrow();
  expect(mocks.search).toHaveBeenLastCalledWith(expect.objectContaining({ ...criteria, signal, hideNsfw: false }));
});
