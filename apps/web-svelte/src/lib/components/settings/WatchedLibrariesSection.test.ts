import { fireEvent, render, screen } from "@testing-library/svelte";
import { expect, it, vi } from "vitest";
import { fetchStorageIssues } from "$lib/api/attention";
import WatchedLibrariesSection from "./WatchedLibrariesSection.svelte";

const permissions = vi.hoisted(() => ({ isAdmin: true, allowNsfw: true }));
vi.mock("$lib/api/attention", () => ({ fetchStorageIssues: vi.fn() }));
vi.mock("$lib/stores/session.svelte", () => ({ useSession: () => permissions }));
vi.mock("$lib/nsfw/store.svelte", () => ({ useNsfw: () => ({ mode: "off" }) }));

function showLibraries(isAdmin: boolean) {
  permissions.isAdmin = isAdmin;
  const roots = ["Cinema", "Music", "Hidden"].map((label, index) => ({
    id: label, label, path: "/storage/volume" + index, enabled: true, recursive: true,
    scanVideos: true, scanImages: false, scanAudio: false, scanBooks: false,
    isNsfw: index === 2, lastScannedAt: null, createdAt: "", updatedAt: "",
  }));
  render(WatchedLibrariesSection, { roots, onRootsChanged: vi.fn(), onMessage: vi.fn(), onError: vi.fn() });
}

it("filters visible folders by path while preserving each folder’s own storage warning", async () => {
  vi.mocked(fetchStorageIssues).mockResolvedValue([
    { libraryRootId: "Cinema", label: "Cinema", affectedFiles: 12, partial: true, empty: false },
  ]);
  showLibraries(true);
  expect(await screen.findByText(/12 files missing/)).toBeVisible();
  expect(screen.getAllByRole("article")).toHaveLength(2);
  const search = screen.getByRole("searchbox", { name: "Filter libraries" });
  await fireEvent.input(search, { target: { value: "VOLUME1" } });
  expect(screen.queryByText("Scan paused")).toBeNull();
  expect(screen.getByRole("article", { name: "Music" })).toBeVisible();
  await fireEvent.input(search, { target: { value: "hidden" } });
  expect(screen.getByText("No matching folders")).toBeVisible();
  await fireEvent.click(screen.getByRole("button", { name: "Show all libraries" }));
  expect(screen.getByText("Scan paused")).toBeVisible();
  expect(fetchStorageIssues).toHaveBeenCalledExactlyOnceWith(true, expect.any(AbortSignal));
});

it("does not read or link to administrator checks for library managers", () => {
  vi.clearAllMocks();
  showLibraries(false);
  expect(screen.queryByRole("link", { name: "Needs attention" })).toBeNull();
  expect(fetchStorageIssues).not.toHaveBeenCalled();
});
