import { cleanup, render, screen, waitFor } from "@testing-library/svelte";
import { afterEach, expect, it, vi } from "vitest";
import { page } from "$app/state";
import type { LibraryRoot } from "$lib/api/settings";
import LibraryCard from "./LibraryCard.svelte";

const originalUrl = page.url;

afterEach(() => {
  cleanup();
  page.url = originalUrl;
  vi.restoreAllMocks();
});

function library(id: string, label: string): LibraryRoot {
  return {
    id, label, path: `/media/${label}`, enabled: true, recursive: true,
    scanVideos: true, scanImages: false, scanAudio: false, scanBooks: false,
    isNsfw: false, lastScannedAt: null, createdAt: "", updatedAt: "",
  };
}

it("indicates and scrolls only the linked library into view when it arrives", async () => {
  page.url = new URL("http://localhost/settings/libraries?nativeContent#library-B") as typeof page.url;
  const scroll = vi.spyOn(Element.prototype, "scrollIntoView");
  const actions = { onToggle: vi.fn(), onScan: vi.fn(), onAccess: vi.fn(), onRemove: vi.fn() };
  render(LibraryCard, { root: library("a", "Cinema"), ...actions });
  expect(screen.getByRole("article", { name: "Cinema" })).not.toHaveAttribute("aria-current");
  expect(scroll).not.toHaveBeenCalled();

  const root = library("b", "Archive");
  const view = render(LibraryCard, { root, ...actions });
  const target = screen.getByRole("article", { name: "Archive" });
  expect(target).toHaveAttribute("id", "library-b");
  expect(target).toHaveAttribute("aria-current", "location");
  await waitFor(() => expect(scroll).toHaveBeenCalledOnce());
  expect(scroll.mock.contexts[0]).toBe(target);
  await view.rerender({ root: { ...root, enabled: false } });
  expect(scroll).toHaveBeenCalledOnce();
  for (const action of Object.values(actions)) expect(action).not.toHaveBeenCalled();
});

it("only offers a full rescan when the host grants scan access", async () => {
  const view = render(LibraryCard, {
    root: library("a", "Cinema"), onToggle: vi.fn(), onAccess: vi.fn(), onRemove: vi.fn(),
  });
  expect(screen.queryByRole("button", { name: "Full rescan" })).toBeNull();
  await view.rerender({ onScan: vi.fn() });
  expect(screen.getByRole("button", { name: "Full rescan" })).toBeEnabled();
});
