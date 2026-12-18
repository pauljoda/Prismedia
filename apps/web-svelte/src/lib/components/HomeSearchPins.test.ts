import { fireEvent, render, screen, waitFor, within } from "@testing-library/svelte";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import { ENTITY_KIND, ENTITY_LIST_STATUS } from "$lib/api/generated/codes";
import type { EntityThumbnailCard } from "$lib/entities/entity-thumbnail";
import type { SearchPin } from "$lib/search/pins";
import { personCard } from "./thumbnails/entity-thumbnail-test-fixtures";
import HomeSearchPins from "./HomeSearchPins.svelte";
import Home from "../../routes/+page.svelte";

const api = vi.hoisted(() => ({
  listSearchPins: vi.fn(), fetchPinCards: vi.fn(), renameSearchPin: vi.fn(), deleteSearchPin: vi.fn(),
}));
vi.mock("$lib/search/pins", () => api);
vi.mock("$lib/stores/session.svelte", () => ({ useSession: () => ({ user: null }) }));
vi.mock("$lib/nsfw/store.svelte", () => ({ useNsfw: () => ({ mode: "off" }) }));
vi.mock("$lib/entities/shelf-cache", () => ({
  fetchEntityShelfCached: () => ({ fresh: Promise.resolve({ items: [] }) }),
}));

const pin: SearchPin = {
  id: "a", name: "Movie night",
  criteria: { query: "", kinds: [ENTITY_KIND.movie], filters: { status: ENTITY_LIST_STATUS.unwatched } },
};

beforeEach(() => {
  vi.resetAllMocks();
  api.listSearchPins.mockResolvedValue([pin]);
  api.fetchPinCards.mockResolvedValue([]);
});

afterEach(() => {
  history.replaceState({}, "", "/");
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

async function selectAction(name: string) {
  const trigger = await screen.findByRole("button", { name: "Actions for Movie night" });
  await fireEvent.keyDown(trigger, { key: "ArrowDown" });
  await fireEvent.click(await screen.findByRole("menuitem", { name }));
}

it("keeps the empty library setup action alongside an empty but manageable shelf", async () => {
  vi.stubGlobal("IntersectionObserver", class { observe() {} unobserve() {} disconnect() {} });
  render(Home);
  expect(await screen.findByRole("link", { name: "Configure library" })).toBeInTheDocument();
  expect(await screen.findByText("Nothing matches this search right now.")).toBeInTheDocument();
  const shelf = screen.getByRole("region", { name: pin.name });
  expect(within(shelf).getByRole("link", { name: "View all" })).toHaveAttribute("href", "/search?kinds=movie&status=unwatched");
  expect(api.fetchPinCards).toHaveBeenCalledWith(pin, true, expect.any(AbortSignal));
});

it("restores a dashboard anchor once its pinned results load, then refreshes without jumping again", async () => {
  const scroll = vi.spyOn(Element.prototype, "scrollIntoView");
  history.replaceState({}, "", "/#pin-a");
  api.fetchPinCards.mockResolvedValueOnce([personCard()]);
  render(HomeSearchPins, { hideNsfw: false });
  await screen.findByText("Tim Robinson");
  await waitFor(() => expect(scroll).toHaveBeenCalledOnce());
  expect(scroll.mock.contexts[0]).toBe(document.getElementById("pin-a"));
  await fireEvent(document, new Event("visibilitychange"));
  await screen.findByText("Nothing matches this search right now.");
  expect(screen.queryByText("Tim Robinson")).toBeNull();
  expect(scroll).toHaveBeenCalledOnce();
});

it("bounds concurrent previews and ignores an old response after removal on another device", async () => {
  const pending: Array<(cards: EntityThumbnailCard[]) => void> = [];
  api.listSearchPins.mockResolvedValueOnce([pin, { ...pin, id: "b" }, { ...pin, id: "c" }]).mockResolvedValueOnce([]);
  api.fetchPinCards.mockImplementation(() => new Promise(resolve => pending.push(resolve)));
  const { container } = render(HomeSearchPins, { hideNsfw: true });
  await waitFor(() => expect(pending).toHaveLength(2));
  pending[0]([]);
  await waitFor(() => expect(pending).toHaveLength(3));
  await fireEvent(document, new Event("visibilitychange"));
  await waitFor(() => expect(container.querySelector("#pin-a")).toBeNull());
  expect(api.fetchPinCards.mock.calls[1][2].aborted).toBe(true);
  pending[1]([personCard()]);
  pending[2]([personCard()]);
  await Promise.resolve();
  expect(screen.queryByText("Tim Robinson")).toBeNull();
});

it("offers separate retries for the list and an individual failed preview", async () => {
  api.listSearchPins.mockRejectedValueOnce(new Error());
  api.fetchPinCards.mockRejectedValueOnce(new Error()).mockResolvedValueOnce([personCard()]);
  render(HomeSearchPins, { hideNsfw: true });
  await fireEvent.click(await screen.findByRole("button", { name: "Retry" }));
  await screen.findByText("This search couldn’t load.");
  await fireEvent.click(screen.getByRole("button", { name: "Retry" }));
  await screen.findByText("Tim Robinson");
  expect(api.listSearchPins).toHaveBeenCalledTimes(2);
  expect(api.fetchPinCards).toHaveBeenCalledTimes(2);
});

it("renames from the keyboard menu, trims the name and preserves the preview", async () => {
  api.renameSearchPin.mockResolvedValue({ ...pin, name: "Quiet films" });
  render(HomeSearchPins, { hideNsfw: true });
  await selectAction("Rename");
  const name = await screen.findByRole("textbox", { name: "Shelf name" });
  expect(name).toHaveAttribute("maxlength", "60");
  expect(name).toHaveValue("Movie night");
  const submit = screen.getByRole("button", { name: "Rename" });
  await fireEvent.input(name, { target: { value: "   " } });
  expect(submit).toBeDisabled();
  await fireEvent.input(name, { target: { value: "  Quiet films " } });
  await fireEvent.click(submit);
  expect(await screen.findByRole("heading", { name: "Quiet films" })).toBeInTheDocument();
  expect(api.renameSearchPin).toHaveBeenCalledWith(pin.id, "Quiet films");
  expect(api.fetchPinCards).toHaveBeenCalledOnce();
});

it("requires confirmation before removal and keeps the shelf when removal fails", async () => {
  api.deleteSearchPin.mockRejectedValueOnce(new Error("Retry removal")).mockResolvedValueOnce(undefined);
  render(HomeSearchPins, { hideNsfw: true });
  await selectAction("Remove from Home");
  const confirm = await screen.findByRole("button", { name: "Remove" });
  expect(api.deleteSearchPin).not.toHaveBeenCalled();
  await fireEvent.click(confirm);
  await screen.findByText("Retry removal");
  expect(document.getElementById("pin-a")).not.toBeNull();
  await fireEvent.click(confirm);
  await waitFor(() => expect(document.getElementById("pin-a")).toBeNull());
  expect(api.deleteSearchPin).toHaveBeenCalledWith(pin.id);
});
