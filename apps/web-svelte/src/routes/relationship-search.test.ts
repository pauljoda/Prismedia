import { fireEvent, render, screen } from "@testing-library/svelte";
import { expect, it, vi } from "vitest";
import { ENTITY_KIND } from "$lib/api/generated/codes";
import { parseSearchParams } from "$lib/search/search-url";
import PersonPage from "./people/[id]/+page.svelte";
import TagPage from "./tags/[id]/+page.svelte";

const fetchEntity = vi.hoisted(() => vi.fn());
vi.mock("$lib/api/entities", () => ({
  fetchEntity,
  fetchEntities: async () => ({ items: [], totalCount: 0, nextCursor: null }),
}));
vi.mock("$lib/stores/app-chrome.svelte", () => ({ useAppChrome: () => ({ setBreadcrumbs: () => {} }) }));
vi.mock("$lib/stores/session.svelte", () => ({ useSession: () => ({ isAdmin: false }) }));
vi.mock("$lib/nsfw/store.svelte", () => ({ useNsfw: () => ({ mode: "off" }) }));

it.each([
  { Page: PersonPage, kind: ENTITY_KIND.person, id: "11111111-aaaa-4000-8000-111111111111" },
  { Page: TagPage, kind: ENTITY_KIND.tag, id: "22222222-bbbb-4000-8000-222222222222" },
])("opens Search with the $kind as a filter even when the detail grid is empty", async ({ Page, kind, id }) => {
  fetchEntity.mockResolvedValue({
    id, kind, title: "A title & name", capabilities: [], childrenByKind: [], relationships: [],
    parentEntityId: null, sortOrder: null,
  });

  render(Page);
  await fireEvent.keyDown(await screen.findByRole("button", { name: "Manage" }), { key: "ArrowDown" });
  const link = await screen.findByRole("menuitem", { name: "Open in Search" });
  const url = new URL(link.getAttribute("href")!, "http://localhost");
  expect(url.pathname).toBe("/search");
  expect(parseSearchParams(url.searchParams)).toMatchObject({ query: "", filters: { relationIds: id } });
});
