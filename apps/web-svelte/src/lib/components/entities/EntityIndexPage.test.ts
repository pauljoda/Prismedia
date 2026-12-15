import { fireEvent, render, screen, waitFor } from "@testing-library/svelte";
import { fromStore, writable } from "svelte/store";
import { beforeEach, expect, it, vi } from "vitest";
import { Clapperboard } from "@lucide/svelte";
import { ENTITY_KIND, THUMBNAIL_HOVER_KIND } from "$lib/api/generated/codes";
import type { EntityListResponse } from "$lib/api/entities";
import { clearEntityIndexPageCache } from "./entity-index-page.svelte";
import EntityIndexPage from "./EntityIndexPage.svelte";

const mocks = vi.hoisted(() => ({ admin: true, edit: vi.fn(), fetch: vi.fn() }));
const version = fromStore(writable(0));
vi.mock("$lib/entities/bulk-edit.svelte", () => ({
  useBulkEditor: () => ({ open: mocks.edit, get version() { return version.current; } }),
}));
vi.mock("$lib/stores/session.svelte", () => ({ useSession: () => ({ isAdmin: mocks.admin }) }));
vi.mock("$lib/nsfw/store.svelte", () => ({ useNsfw: () => ({ mode: "off" }) }));
vi.mock("$lib/api/entities", async original => ({
  ...await original<typeof import("$lib/api/entities")>(), fetchEntities: mocks.fetch,
}));

const props = {
  kind: ENTITY_KIND.movie, title: "Movies", icon: Clapperboard, prefsKey: "bulk-edit-index",
  emptyTitle: "No movies", emptyMessage: "Empty library",
};

function movies(title: string): EntityListResponse {
  return {
    items: [{
      id: "arrival", kind: ENTITY_KIND.movie, title, parentEntityId: null, parentKind: null,
      sortOrder: null, coverUrl: null, coverThumbUrl: null, hoverKind: THUMBNAIL_HOVER_KIND.none,
      hoverUrl: null, hoverImages: [], meta: [], rating: null, isFavorite: false, isNsfw: false,
      isOrganized: false,
    }],
    nextCursor: null, totalCount: 1,
  };
}

beforeEach(() => {
  localStorage.clear();
  clearEntityIndexPageCache();
  vi.clearAllMocks();
  mocks.admin = true;
  mocks.fetch.mockResolvedValue(movies("Arrival"));
});

it("refreshes the current library query when an admin finishes editing", async () => {
  render(EntityIndexPage, props);
  await screen.findByRole("link", { name: "Arrival" });
  const search = screen.getByRole("searchbox", { name: "Search the library" });
  await fireEvent.input(search, { target: { value: "Arr" } });
  await waitFor(() => expect(mocks.fetch).toHaveBeenLastCalledWith(expect.objectContaining({ query: "Arr" })));
  await fireEvent.click(screen.getByRole("button", { name: "Select" }));
  await fireEvent.click(await screen.findByLabelText("Select Arrival"));
  await fireEvent.click(screen.getByRole("button", { name: "Edit selected" }));
  expect(mocks.edit).toHaveBeenCalledWith(["arrival"]);
  const previous = mocks.fetch.mock.lastCall;
  mocks.fetch.mockResolvedValue(movies("Arrival (2016)"));
  clearEntityIndexPageCache();
  version.current++;
  await screen.findByRole("link", { name: "Arrival (2016)" });
  expect(search).toHaveValue("Arr");
  expect(mocks.fetch.mock.lastCall).toEqual(previous);
  expect(screen.queryByRole("button", { name: "Edit selected" })).toBeNull();
});

it("keeps the existing member selection bar without edit access", async () => {
  mocks.admin = false;
  render(EntityIndexPage, props);
  await screen.findByRole("link", { name: "Arrival" });
  await fireEvent.click(screen.getByRole("button", { name: "Select" }));
  await fireEvent.click(screen.getByLabelText("Select Arrival"));
  expect(screen.queryByRole("button", { name: "Edit selected" })).toBeNull();
});
