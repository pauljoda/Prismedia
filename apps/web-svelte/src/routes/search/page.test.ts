import { fireEvent, render, screen, waitFor, within } from "@testing-library/svelte";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { fromStore, writable } from "svelte/store";
import { page } from "$app/state";
import { ENTITY_LIST_STATUS } from "$lib/api/generated/codes";
import { ENTITY_KIND } from "$lib/entities/entity-codes";
import type { SearchResponse } from "$lib/search/models";
import SearchPage from "./+page.svelte";

const mocks = vi.hoisted(() => ({
  isAdmin: false, edit: vi.fn(),
  canRequest: true, search: vi.fn(), more: vi.fn(), goto: vi.fn(), listPins: vi.fn(), createPin: vi.fn(),
}));
vi.mock("$lib/search/pins", async importOriginal => ({
  ...await importOriginal<typeof import("$lib/search/pins")>(),
  listSearchPins: mocks.listPins, createSearchPin: mocks.createPin,
}));
vi.mock("$app/navigation", () => ({ goto: mocks.goto, replaceState: vi.fn(), afterNavigate: vi.fn() }));
const version = fromStore(writable(0));
vi.mock("$lib/entities/bulk-edit.svelte", () => ({
  useBulkEditor: () => ({ open: mocks.edit, get version() { return version.current; } }),
}));
vi.mock("$lib/stores/session.svelte", () => ({
  useSession: () => ({ canRequestContent: mocks.canRequest, isAdmin: mocks.isAdmin }),
}));
vi.mock("$lib/stores/nav-customization.svelte", () => ({ useNavCustomization: () => ({ visibleSections: [] }) }));
vi.mock("$lib/nsfw/store.svelte", () => ({ useNsfw: () => ({ mode: "off" }) }));
vi.mock("$lib/search/entity-search", async importOriginal => ({
  ...await importOriginal<typeof import("$lib/search/entity-search")>(), searchEntities: mocks.search, loadMoreSearchResults: mocks.more,
}));

function response(): SearchResponse {
  const items = Array.from({ length: 25 }, (_, i) => ({
    id: `book-${i}`, kind: ENTITY_KIND.book, title: `Result ${i + 1}`, subtitle: "Books",
    imagePath: null, href: `/books/book-${i}`, rating: i < 5 ? 5 : 1, score: 1, meta: {},
  }));
  return { query: "story", durationMs: 1, groups: [{ kind: ENTITY_KIND.book, label: "Books", items, total: 25, hasMore: false }] };
}

describe("search results page", () => {
  beforeEach(() => {
    vi.clearAllMocks();
    mocks.canRequest = true;
    mocks.isAdmin = false;
    mocks.listPins.mockResolvedValue([]);
    mocks.createPin.mockImplementation(async (name, criteria) => ({ name, criteria, id: "new" }));
    page.url = new URL("http://localhost/search?q=story") as typeof page.url;
    mocks.search.mockResolvedValue(response());
  });

  it("reveals the remaining fetched results without another request", async () => {
    render(SearchPage);
    await screen.findByRole("link", { name: "Result 1" });
    expect(screen.queryByRole("button", { name: "Select" })).toBeNull();
    expect(screen.queryByRole("link", { name: "Result 25" })).not.toBeInTheDocument();
    await fireEvent.click(screen.getByRole("button", { name: /Show more/ }));
    expect(await screen.findByRole("link", { name: "Result 25" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /Show more/ })).not.toBeInTheDocument();
    expect(mocks.search).toHaveBeenCalledOnce();
  });

  it("lets admins edit only explicitly selected visible matches across groups", async () => {
    mocks.isAdmin = true;
    const mixed = response();
    const film = { ...mixed.groups[0].items[0], kind: ENTITY_KIND.movie, id: "film", title: "Film" };
    mixed.groups.push({ kind: ENTITY_KIND.movie, label: "Movies", items: [film], total: 1, hasMore: false });
    const tag = { ...film, kind: ENTITY_KIND.tag, id: "tag-1", title: "Drama" };
    mixed.groups.push({ kind: ENTITY_KIND.tag, label: "Tags", items: [tag], total: 1, hasMore: false });
    mocks.search.mockResolvedValueOnce(mixed);
    render(SearchPage);
    await fireEvent.click(await screen.findByRole("button", { name: "Select" }));
    expect(screen.queryByRole("button", { name: "Edit selected" })).toBeNull();
    expect(screen.queryByRole("checkbox", { name: "Drama" })).toBeNull();
    await fireEvent.click(screen.getByRole("checkbox", { name: "Result 2" }));
    await fireEvent.keyDown(screen.getByRole("checkbox", { name: "Film" }), { key: " " });
    await fireEvent.click(screen.getByRole("button", { name: "Edit selected" }));
    expect(mocks.edit).toHaveBeenCalledWith(["book-1", "film"]);
    await fireEvent.click(screen.getByRole("button", { name: "Select all" }));
    await fireEvent.click(screen.getByRole("button", { name: /Show more/ }));
    await fireEvent.click(screen.getByRole("button", { name: "Edit selected" }));
    expect(mocks.edit).toHaveBeenLastCalledWith([...mixed.groups[0].items.slice(0, 20).map(item => item.id), "film"]);
    await fireEvent.click(screen.getByRole("button", { name: "Done" }));
    expect(screen.getByRole("link", { name: "Film" })).toBeInTheDocument();
    expect(mocks.search).toHaveBeenCalledOnce();
  });

  it("refreshes the Unorganized search after edit and undo, never selecting new results", async () => {
    mocks.isAdmin = true;
    page.url = new URL("http://localhost/search?organized=false&hasFile=true") as typeof page.url;
    render(SearchPage);
    await fireEvent.click(await screen.findByRole("button", { name: "Select" }));
    await fireEvent.click(screen.getByLabelText("Select Result 1"));
    await fireEvent.click(screen.getByRole("button", { name: "Edit selected" }));
    expect(mocks.edit).toHaveBeenCalledWith(["book-0"]);
    mocks.search.mockResolvedValueOnce({ ...response(), groups: [] });
    version.current++;
    await screen.findByText("No items match these filters");
    version.current++;
    await screen.findByRole("link", { name: "Result 1" });
    expect(screen.queryByRole("button", { name: "Edit selected" })).toBeNull();
    expect(mocks.search).toHaveBeenCalledTimes(3);
    for (const [criteria] of mocks.search.mock.calls) {
      expect(criteria.filters).toEqual({ organized: false, hasFile: true });
    }
  });

  it("shows a retry action on failure instead of a blank results area", async () => {
    mocks.search.mockRejectedValueOnce(new Error("Offline"));
    render(SearchPage);
    await fireEvent.click(await screen.findByRole("button", { name: "Try again" }));
    expect(await screen.findByRole("link", { name: "Result 1" })).toBeInTheDocument();
    expect(mocks.search).toHaveBeenCalledTimes(2);
  });

  it("reopens expanded groups and focuses the same card using fresh results on Back", async () => {
    const first = render(SearchPage);
    await fireEvent.click(await screen.findByRole("button", { name: /Show more/ }));
    const card = await screen.findByRole("link", { name: "Result 25" });
    card.focus();
    const position = first.component.snapshot.capture();
    expect(JSON.stringify(position)).not.toContain("Result 25");
    first.unmount();
    const refreshed = response();
    refreshed.groups[0].items[24].title = "Updated title";
    mocks.search.mockResolvedValueOnce(refreshed);
    const back = render(SearchPage);
    back.component.snapshot.restore(position);
    await waitFor(() => expect(screen.getByRole("link", { name: "Updated title" })).toHaveFocus());
    expect(mocks.search).toHaveBeenCalledTimes(2);
  });

  it("applies rating on the server and keeps it in the return link", async () => {
    render(SearchPage);
    await screen.findByRole("link", { name: "Result 6" });
    await fireEvent.click(screen.getByRole("button", { name: "Filters" }));
    const qualified = response();
    qualified.groups[0].items = qualified.groups[0].items.slice(0, 5);
    qualified.groups[0].total = 5;
    mocks.search.mockResolvedValueOnce(qualified);
    await fireEvent.click(screen.getByRole("button", { name: "Minimum 5 star rating" }));
    await waitFor(() => expect(screen.queryByRole("link", { name: "Result 6" })).not.toBeInTheDocument());
    const fifth = await screen.findByRole("link", { name: "Result 5" });
    expect(fifth).toHaveAttribute("href", "/books/book-4?from=%2Fsearch%3Fq%3Dstory%26ratingMin%3D5");
    expect(mocks.search).toHaveBeenLastCalledWith(expect.objectContaining({ minRating: 5 }));
    expect(screen.queryByLabelText("Date From")).not.toBeInTheDocument();
  });

  it("restores a scoped search and clears the last type without dropping the rating", async () => {
    page.url = new URL(`http://localhost/search?q=story&kinds=${ENTITY_KIND.book}&ratingMin=4`) as typeof page.url;
    render(SearchPage);
    await screen.findByRole("link", { name: "Result 1" });
    expect(mocks.search).toHaveBeenCalledWith(expect.objectContaining({ kinds: [ENTITY_KIND.book], minRating: 4 }));
    await fireEvent.click(screen.getByRole("button", { name: "Books" }));
    await waitFor(() => expect(mocks.search).toHaveBeenCalledTimes(2));
    expect(mocks.search).toHaveBeenLastCalledWith(expect.objectContaining({
      kinds: expect.arrayContaining([ENTITY_KIND.book, ENTITY_KIND.movie]), minRating: 4,
    }));
  });

  it("opens the first direct result with Enter while related matches are pending", async () => {
    let finish!: (data: SearchResponse) => void;
    mocks.search.mockImplementationOnce(({ onDirectResults }) => {
      onDirectResults(response());
      return new Promise<SearchResponse>(resolve => { finish = resolve; });
    });
    render(SearchPage);
    await screen.findByRole("link", { name: "Result 1" });
    await fireEvent.keyDown(screen.getByRole("searchbox"), { key: "Enter" });
    expect(mocks.goto).toHaveBeenCalledWith("/books/book-0?from=%2Fsearch%3Fq%3Dstory");
    finish(response());
    await screen.findByText("25 matches");
  });

  it("scopes a mixed search to a matching type in one click", async () => {
    const mixed = response();
    const film = { ...mixed.groups[0].items[0], kind: ENTITY_KIND.movie, id: "film", title: "Film" };
    mixed.groups.push({ kind: ENTITY_KIND.movie, label: "Movies", items: [film], total: 1, hasMore: false });
    mocks.search.mockResolvedValueOnce(mixed);
    render(SearchPage);
    await fireEvent.click(await screen.findByRole("button", { name: "Books 25" }));
    await waitFor(() => expect(mocks.search).toHaveBeenLastCalledWith(expect.objectContaining({ kinds: [ENTITY_KIND.book] })));
    expect(screen.queryByRole("link", { name: "Film" })).not.toBeInTheDocument();
  });

  it("does not restore old results after the query is cleared", async () => {
    let complete!: (value: SearchResponse) => void;
    mocks.search.mockReturnValueOnce(new Promise<SearchResponse>(resolve => { complete = resolve; }));
    render(SearchPage);
    await waitFor(() => expect(mocks.search).toHaveBeenCalledOnce());
    await fireEvent.input(screen.getByRole("searchbox", { name: "Search everything" }), { target: { value: "" } });
    complete(response());
    await screen.findByText("Search your library");
    expect(screen.queryByRole("link", { name: "Result 1" })).not.toBeInTheDocument();
  });

  it("keeps full thumbnails without repeating the type label under every title", async () => {
    render(SearchPage);
    const result = await screen.findByRole("link", { name: "Result 1" });
    expect(result).not.toHaveTextContent("Books");
    expect(result).toHaveClass("entity-thumbnail");
    expect(screen.getByRole("link", { name: "Browse all books" })).toHaveAttribute("href", "/books");
  });

  it("opens Movie night as editable filters and removes just the duration", async () => {
    page.url = new URL("http://localhost/search") as typeof page.url;
    const home = render(SearchPage);
    const link = screen.getByRole("link", { name: "Movie night" }) as HTMLAnchorElement;
    expect(mocks.search).not.toHaveBeenCalled();
    page.url = new URL(link.href) as typeof page.url;
    home.unmount();
    render(SearchPage);
    await waitFor(() => expect(mocks.search).toHaveBeenCalledWith(expect.objectContaining({
      query: "", kinds: [ENTITY_KIND.movie], filters: { status: ENTITY_LIST_STATUS.unwatched, hasFile: true, durationMaxSeconds: 7200 },
    })));
    await fireEvent.click(screen.getByRole("button", { name: "Up to 2 hr" }));
    await waitFor(() => expect(mocks.search).toHaveBeenLastCalledWith(expect.objectContaining({
      query: "", kinds: [ENTITY_KIND.movie], filters: { status: ENTITY_LIST_STATUS.unwatched, hasFile: true },
    })));
  });

  it("can explore favorites without typing and never hands a blank query to Request", async () => {
    page.url = new URL("http://localhost/search?favorite=true") as typeof page.url;
    mocks.search.mockResolvedValueOnce({ ...response(), groups: [] });
    render(SearchPage);
    await screen.findByText("No items match these filters");
    expect(mocks.search).toHaveBeenCalledWith(expect.objectContaining({ query: "", filters: { favorite: true } }));
    expect(screen.queryByRole("link", { name: "Open in Request" })).not.toBeInTheDocument();
    await fireEvent.click(screen.getByRole("button", { name: "Clear filters" }));
    expect(await screen.findByRole("heading", { name: "Search your library" })).toBeVisible();
  });

  it("pins a filter-only search with no matches under a trimmed, editable name", async () => {
    page.url = new URL(`http://localhost/search?kinds=${ENTITY_KIND.movie}&ratingMin=4&hasFile=true`) as typeof page.url;
    mocks.search.mockResolvedValueOnce({ ...response(), groups: [] });
    render(SearchPage);
    await screen.findByText("No items match these filters");
    await fireEvent.click(screen.getByRole("button", { name: "Pin to Home" }));
    const dialog = within(await screen.findByRole("dialog", { name: "Pin search to Home" }));
    const name = dialog.getByRole("textbox", { name: "Shelf name" });
    expect(name).not.toHaveValue("");
    expect(name).toHaveAttribute("maxlength", "60");
    const confirm = dialog.getByRole("button", { name: "Pin to Home" });
    await fireEvent.input(name, { target: { value: "  " } });
    expect(confirm).toBeDisabled();
    await fireEvent.input(name, { target: { value: "  Top films  " } });
    await fireEvent.click(confirm);
    expect(mocks.createPin).toHaveBeenCalledWith("Top films", {
      query: "", kinds: [ENTITY_KIND.movie], minRating: 4, filters: { hasFile: true },
    });
    expect(await screen.findByRole("link", { name: /Pinned/ })).toHaveAttribute("href", "/#pin-new");
    expect(mocks.goto).not.toHaveBeenCalled();
    expect(mocks.search).toHaveBeenCalledOnce();
    await waitFor(() => expect(screen.getByRole("link", { name: /Pinned/ })).toHaveFocus());
  });

  it("checks for a saved pin after losing the response before offering another submission", async () => {
    mocks.listPins.mockResolvedValueOnce([]).mockResolvedValueOnce([
      { id: "saved", name: "Story", criteria: { query: "story" } },
    ]);
    mocks.createPin.mockRejectedValueOnce(new TypeError("Failed to fetch"));
    render(SearchPage);
    await waitFor(() => expect(screen.getByRole("button", { name: "Pin to Home" })).toBeEnabled());
    await fireEvent.click(screen.getByRole("button", { name: "Pin to Home" }));
    const dialog = within(await screen.findByRole("dialog"));
    expect(dialog.getByRole("textbox")).toHaveValue("story");
    await fireEvent.click(dialog.getByRole("button", { name: "Pin to Home" }));
    expect(await screen.findByRole("link", { name: /Pinned/ })).toHaveAttribute("href", "/#pin-saved");
    expect(mocks.createPin).toHaveBeenCalledOnce();
    expect(mocks.listPins).toHaveBeenCalledTimes(2);
  });

  it("shows an existing pin for the current query only and never offers an unfiltered pin", async () => {
    mocks.listPins.mockResolvedValue([{ id: "old", name: "Stories", criteria: { query: "story" } }]);
    render(SearchPage);
    expect(await screen.findByRole("link", { name: /Pinned/ })).toHaveAttribute("href", "/#pin-old");
    const input = screen.getByRole("searchbox");
    await fireEvent.input(input, { target: { value: "another" } });
    expect(screen.queryByRole("link", { name: /Pinned/ })).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Pin to Home" })).toBeEnabled();
    expect(mocks.listPins).toHaveBeenCalledOnce();
    await fireEvent.input(input, { target: { value: "" } });
    expect(screen.queryByRole("button", { name: "Pin to Home" })).not.toBeInTheDocument();
    expect(mocks.createPin).not.toHaveBeenCalled();
  });

  it("allows retrying pin failures without losing the shelf name or the search", async () => {
    mocks.listPins.mockRejectedValueOnce(new Error("offline"));
    mocks.createPin.mockRejectedValueOnce(new Error("Couldn’t pin this search. Try again."));
    render(SearchPage);
    await fireEvent.click(await screen.findByRole("button", { name: "Retry loading pins" }));
    await fireEvent.click(await screen.findByRole("button", { name: "Pin to Home" }));
    const dialog = within(await screen.findByRole("dialog"));
    const name = dialog.getByRole("textbox");
    await fireEvent.input(name, { target: { value: "My stories" } });
    const confirm = dialog.getByRole("button", { name: "Pin to Home" });
    await fireEvent.click(confirm);
    await dialog.findByText(/Try again/);
    expect(name).toHaveValue("My stories");
    await fireEvent.click(confirm);
    expect(await screen.findByRole("link", { name: /Pinned/ })).toHaveAttribute("href", "/#pin-new");
    expect(mocks.createPin).toHaveBeenLastCalledWith("My stories", expect.objectContaining({ query: "story" }));
    expect(screen.getByRole("searchbox")).toHaveValue("story");
  });

  it("offers a local Request draft only to members who can request", async () => {
    page.url = new URL(`http://localhost/search?q=Salt+%26+Pepper&kinds=${ENTITY_KIND.movie}`) as typeof page.url;
    mocks.search.mockResolvedValue({ ...response(), groups: [] });
    const first = render(SearchPage);
    const link = await screen.findByRole("link", { name: "Open in Request" });
    const params = new URL((link as HTMLAnchorElement).href).searchParams;
    expect(params.get("title")).toBe("Salt & Pepper");
    expect(params.get("kind")).toBeTruthy();
    first.unmount();
    mocks.canRequest = false;
    render(SearchPage);
    await screen.findByText(/No matches for/);
    expect(screen.queryByRole("link", { name: "Open in Request" })).not.toBeInTheDocument();
  });

  it("offers server continuation even when the loaded batch has no matching kinds", async () => {
    const initial = response();
    initial.groups = [];
    initial.continuation = { requests: [{ params: { query: "story", cursor: "next" } }], expandedSourceIds: [], kinds: [ENTITY_KIND.book], includeRelated: false, relatedLimit: 20, batchSize: 1 };
    mocks.search.mockResolvedValueOnce(initial);
    mocks.more.mockResolvedValueOnce(response());
    render(SearchPage);
    await fireEvent.click(await screen.findByRole("button", { name: "Load more matches" }));
    expect(await screen.findByRole("link", { name: "Result 1" })).toBeInTheDocument();
    expect(mocks.more).toHaveBeenCalledOnce();
    expect(screen.queryByRole("button", { name: "Load more matches" })).not.toBeInTheDocument();
  });

  it("retains matches and offers a retry after a continuation failure", async () => {
    const initial = response();
    initial.continuation = { requests: [{ params: { query: "story", cursor: "next" } }], expandedSourceIds: [], kinds: [ENTITY_KIND.book], includeRelated: false, relatedLimit: 20, batchSize: 1 };
    mocks.search.mockResolvedValueOnce(initial);
    mocks.more.mockResolvedValueOnce({ ...initial, partialFailure: true });
    render(SearchPage);
    await fireEvent.click(await screen.findByRole("button", { name: "Load more matches" }));
    expect(await screen.findByRole("button", { name: "Retry remaining matches" })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Result 1" })).toBeInTheDocument();
  });

  it("ignores an old continuation after starting another search", async () => {
    const initial = response();
    initial.continuation = { requests: [{ params: { query: "story", cursor: "next" } }], expandedSourceIds: [], kinds: [ENTITY_KIND.book], includeRelated: false, relatedLimit: 20, batchSize: 1 };
    mocks.search.mockResolvedValueOnce(initial);
    let finishMore!: (value: SearchResponse) => void;
    mocks.more.mockReturnValueOnce(new Promise<SearchResponse>(resolve => { finishMore = resolve; }));
    render(SearchPage);
    await fireEvent.click(await screen.findByRole("button", { name: "Load more matches" }));
    const next = response();
    next.query = "next";
    next.groups[0].items = [{ ...next.groups[0].items[0], title: "New search result" }];
    mocks.search.mockResolvedValueOnce(next);
    await fireEvent.input(screen.getByRole("searchbox", { name: "Search everything" }), { target: { value: "next" } });
    await screen.findByRole("link", { name: "New search result" });
    finishMore(response());
    await waitFor(() => expect(screen.getByRole("link", { name: "New search result" })).toBeInTheDocument());
    expect(screen.queryByRole("link", { name: "Result 1" })).not.toBeInTheDocument();
  });
});
