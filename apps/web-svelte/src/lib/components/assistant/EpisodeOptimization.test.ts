import { fireEvent, render, screen, waitFor } from "@testing-library/svelte";
import { expect, it, vi } from "vitest";
import EpisodeOptimization from "./EpisodeOptimization.svelte";

const api = vi.hoisted(() => ({
  getSeriesOptimization: vi.fn(),
  configureSeriesOptimization: vi.fn(async () => ({ status: 204 })),
  restoreEpisodeUpgrade: vi.fn(async () => ({ status: 204 })),
}));
vi.mock("$lib/api/generated/prismedia", () => api);
vi.mock("$lib/nsfw/store.svelte", () => ({ useNsfw: () => ({ mode: "off" }) }));

const view = { seriesId: "example", title: "Test series", preferences: null, changes: [], history: [], running: false, caughtUp: false };

it("reviews a missing-only plan before submitting the recurring permission", async () => {
  api.getSeriesOptimization.mockResolvedValue({ status: 200, data: view });
  render(EpisodeOptimization, { props: { seriesId: view.seriesId } });
  await fireEvent.click(await screen.findByRole("button", { name: "Set up" }));
  await fireEvent.click(screen.getByRole("button", { name: "Review plan" }));
  const approval = await screen.findByRole("button", { name: "Approve and start" });
  expect(api.configureSeriesOptimization).not.toHaveBeenCalled();
  await fireEvent.click(approval);
  await waitFor(() => expect(api.configureSeriesOptimization).toHaveBeenCalledWith(view.seriesId,
    expect.objectContaining({ enabled: true, requestMissing: true, targetHeight: null, showNsfw: false })));
});

it("shows a restore action only for recoverable originals and binds it to one change", async () => {
  const change = { id: "receipt", title: "New copy", episodeId: "episode", release: "Release", restoreUntil: "2030-01-01T00:00:00Z" };
  api.getSeriesOptimization.mockResolvedValue({ status: 200, data: { ...view, changes: [change, { ...change, id: "expired", restoreUntil: null }] } });
  render(EpisodeOptimization, { props: { seriesId: view.seriesId } });
  await fireEvent.click(await screen.findByRole("tab", { name: /Changes & trash/ }));
  await fireEvent.click(await screen.findByRole("button", { name: "Restore" }));
  expect(api.restoreEpisodeUpgrade).not.toHaveBeenCalled();
  await fireEvent.click(await screen.findByRole("button", { name: "Restore original" }));
  await waitFor(() => expect(api.restoreEpisodeUpgrade).toHaveBeenCalledWith(view.seriesId, change.id, { showNsfw: false }));
});
