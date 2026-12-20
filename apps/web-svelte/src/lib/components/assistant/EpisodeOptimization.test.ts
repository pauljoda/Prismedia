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

it("reviews the standing request and limits before submitting the recurring permission", async () => {
  api.getSeriesOptimization.mockResolvedValue({ status: 200, data: view });
  render(EpisodeOptimization, { props: { seriesId: view.seriesId } });
  await fireEvent.input(await screen.findByRole("textbox", { name: "What would you like improved?" }), { target: { value: "Keep the broadcast cut." } });
  await fireEvent.click(screen.getByRole("button", { name: "Review plan" }));
  const approval = await screen.findByRole("button", { name: "Approve and start" });
  expect(api.configureSeriesOptimization).not.toHaveBeenCalled();
  await fireEvent.click(approval);
  await waitFor(() => expect(api.configureSeriesOptimization).toHaveBeenCalledWith(view.seriesId,
    expect.objectContaining({ enabled: true, requestMissing: false, targetHeight: 1080, tips: "Keep the broadcast cut.", showNsfw: false })));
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

it("keeps dashboard review read only and shows timed evidence", async () => {
  const review = { passed: false, summary: "Possible upscale", checks: [{ label: "Scene", seconds: 91, passed: false, detail: "Weak match" }] };
  api.getSeriesOptimization.mockResolvedValue({ status: 200, data: { ...view, preferences: { enabled: true, targetHeight: 1080 },
    changes: [{ id: "one", episodeId: "one", title: "Episode", release: "Sample", restoreUntil: "2030-01-01T00:00:00Z", review }] } });
  render(EpisodeOptimization, { props: { seriesId: view.seriesId, dashboard: true } });
  await fireEvent.click(await screen.findByRole("tab", { name: /Changes & trash/ }));
  expect(screen.queryByRole("button", { name: /Pause|Edit plan|Restore/ })).toBeNull();
  expect(screen.getByText("Possible upscale")).toBeTruthy();
  expect(screen.getByText("1:31")).toBeTruthy();
  expect(screen.getByRole("link", { name: /Manage on series/ }).getAttribute("href")).toContain("?tab=ai-upgrade");
});
