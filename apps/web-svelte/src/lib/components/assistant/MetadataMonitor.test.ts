import { fireEvent, render, screen, waitFor } from "@testing-library/svelte";
import { expect, it, vi } from "vitest";
import { ENTITY_KIND } from "$lib/api/generated/codes";
import MetadataMonitor from "./MetadataMonitor.svelte";

const api = vi.hoisted(() => ({
  getMetadataMonitor: vi.fn(),
  configureMetadataMonitor: vi.fn(async () => ({ status: 204 })),
  undoMetadataReview: vi.fn(async () => ({ status: 204 })),
}));
vi.mock("$lib/api/generated/prismedia", () => api);
vi.mock("$lib/nsfw/store.svelte", () => ({ useNsfw: () => ({ mode: "off" }) }));
vi.mock("$lib/stores/session.svelte", () => ({ useSession: () => ({ isAdmin: true, allowNsfw: true, ai: { upgradeReady: true } }) }));

const data = { enabled: false, calls: 0, dailyLimit: 25, reviews: [], hasMore: false };

it("requires explicit library approval and leaves adult content out by default", async () => {
  api.getMetadataMonitor.mockResolvedValue({ status: 200, data });
  render(MetadataMonitor, { props: { settings: true } });
  await fireEvent.click(await screen.findByRole("switch", { name: "Fill missing library metadata" }));
  expect(api.configureMetadataMonitor).not.toHaveBeenCalled();
  expect(await screen.findByText(/25 model calls per UTC day/)).toBeVisible();
  await fireEvent.click(screen.getByRole("button", { name: "Enable monitoring" }));
  await waitFor(() => expect(api.configureMetadataMonitor).toHaveBeenCalledWith({ enabled: true, includeNsfw: false }));
});

it("distinguishes held matches from changes, confirms the selected undo and shows conflicts", async () => {
  const review = { id: "a", kind: ENTITY_KIND.movie, title: "Example", entityId: "movie", reason: "Exact provider ID.",
    provider: "catalog", at: "2026-12-01T00:00:00Z", description: "An ocean journey." };
  api.getMetadataMonitor.mockResolvedValue({ status: 200, data: { ...data, reviews: [review,
    { ...review, id: "b", description: null, reason: "Conflicting matches." }] } });
  api.undoMetadataReview.mockResolvedValueOnce({ status: 409 });
  render(MetadataMonitor);
  expect(await screen.findByText("Conflicting matches.")).toBeVisible();
  await fireEvent.click(screen.getByRole("button", { name: "Undo" }));
  expect(api.undoMetadataReview).not.toHaveBeenCalled();
  await fireEvent.click(screen.getByRole("button", { name: "Undo match" }));
  expect(await screen.findByText(/later edits or locked fields/)).toBeVisible();
  expect(api.undoMetadataReview).toHaveBeenCalledWith("a", { showNsfw: false });
});
