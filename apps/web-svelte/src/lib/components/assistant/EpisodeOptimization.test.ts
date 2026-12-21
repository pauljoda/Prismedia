import { fireEvent, render, screen, waitFor } from "@testing-library/svelte";
import { expect, it, vi } from "vitest";
import EpisodeOptimization from "./EpisodeOptimization.svelte";

const api = vi.hoisted(() => ({
  checkSeriesOptimization: vi.fn(async () => ({ status: 204 })),
  getSeriesOptimization: vi.fn(),
  assessSeriesUpgrade: vi.fn(async (_id: string, options: { includeLowBitrate?: boolean }) => ({ status: 200, data: {
    total: 1, attached: 1, eligibleGaps: 0, waitingForTransfers: false, recommendation: "Compare this copy.",
    episodes: [{ canIncludeLowBitrate: true, needsReview: true, measurements: "1 Mbps video", episode: {
      episodeId: "episode", season: 1, episode: 1, title: "First episode", source: "1080p",
      canSearch: options.includeLowBitrate, canRequest: false, reasons: ["Unusually low bitrate"],
    } }],
  } })),
  configureSeriesOptimization: vi.fn(async () => ({ status: 204 })),
  compareEpisodeUpgrade: vi.fn(async () => ({ status: 200, data: {
    frames: [{ seconds: 91, detail: "More detail", original: "YWJj", candidate: "ZGVm" }],
    audio: [{ seconds: 110, detail: "Clear match", original: "YWJj", candidate: "ZGVm" }],
  } })),
  restoreEpisodeUpgrade: vi.fn(async () => ({ status: 204 })),
}));
vi.mock("$lib/api/generated/prismedia", () => api);
const thumbnails = vi.hoisted(() => vi.fn(async () => []));
vi.mock("$lib/api/entities", () => ({ fetchEntityThumbnails: thumbnails }));
vi.mock("$lib/nsfw/store.svelte", () => ({ useNsfw: () => ({ mode: "off" }) }));

const view = { seriesId: "example", title: "Test series", preferences: null, changes: [], history: [], running: false, caughtUp: false };

it("enables a standing request directly without imposing a resolution or requesting gaps", async () => {
  api.getSeriesOptimization.mockResolvedValue({ status: 200, data: view });
  render(EpisodeOptimization, { props: { seriesId: view.seriesId } });
  await fireEvent.input(await screen.findByRole("textbox", { name: "What would you like improved?" }), { target: { value: "Keep the broadcast cut." } });
  expect(screen.queryByText("Set a goal for this series")).toBeNull();
  await fireEvent.click(await screen.findByText("1 episode"));
  await fireEvent.click(screen.getByLabelText(/details for First episode/));
  expect(screen.getByText("Unusually low bitrate")).toBeVisible();
  expect(screen.getByText("1 Mbps video")).toBeVisible();
  expect(api.assessSeriesUpgrade).toHaveBeenCalledTimes(1);
  expect(screen.queryByRole("combobox")).toBeNull();
  expect(api.configureSeriesOptimization).not.toHaveBeenCalled();
  await fireEvent.click(screen.getByRole("button", { name: "Enable AI Upgrade" }));
  await waitFor(() => expect(api.configureSeriesOptimization).toHaveBeenCalledWith(view.seriesId,
    expect.objectContaining({ enabled: true, automatic: true, requestMissing: false, targetHeight: null, includeLowBitrate: false, tips: "Keep the broadcast cut.", showNsfw: false })));
});

it("keeps a gap-only plan from authorizing replacements when resumed", async () => {
  api.getSeriesOptimization.mockResolvedValue({ status: 200, data: { ...view, preferences: {
    enabled: false, targetHeight: null, requestMissing: true,
  } } });
  render(EpisodeOptimization, { props: { seriesId: view.seriesId } });
  await fireEvent.click(await screen.findByRole("button", { name: "Resume" }));
  const enable = await screen.findByRole("button", { name: "Enable AI Upgrade" });
  await waitFor(() => expect(enable).toBeEnabled());
  await fireEvent.click(enable);
  await waitFor(() => expect(api.configureSeriesOptimization).toHaveBeenCalledWith(view.seriesId,
    expect.objectContaining({ automatic: false, targetHeight: null, requestMissing: true, enabled: true })));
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
    changes: [{ id: "one", episodeId: "one", title: "Episode", release: "Sample", canCompare: true, restoreUntil: "2030-01-01T00:00:00Z", review }] } });
  render(EpisodeOptimization, { props: { seriesId: view.seriesId, dashboard: true } });
  await fireEvent.click(await screen.findByRole("tab", { name: /Changes & trash/ }));
  expect(screen.queryByRole("button", { name: /Pause|Edit plan|Restore/ })).toBeNull();
  expect(screen.getByText("Possible upscale")).toBeTruthy();
  expect(screen.getByText("1:31")).toBeTruthy();
  expect(api.compareEpisodeUpgrade).not.toHaveBeenCalled();
  await fireEvent.click(screen.getByRole("button", { name: "Compare picture & sound" }));
  expect(await screen.findByAltText("Original frame at 1:31")).toBeVisible();
  expect(screen.getByAltText("Candidate frame at 1:31")).toBeVisible();
  expect(screen.getByLabelText("Original audio at 1:50")).toHaveAttribute("src", "data:audio/wav;base64,YWJj");
  await fireEvent.click(screen.getByRole("button", { name: "Candidate audio" }));
  expect(screen.getByLabelText("Candidate audio at 1:50")).toHaveAttribute("src", "data:audio/wav;base64,ZGVm");
  await fireEvent.click(screen.getByRole("button", { name: "Close comparison" }));
  expect(screen.queryByAltText("Candidate frame at 1:31")).toBeNull();
  expect(screen.getByRole("link", { name: /Manage on series/ }).getAttribute("href")).toContain("?tab=ai-upgrade");
  await fireEvent.click(screen.getByRole("tab", { name: "Review" }));
  await fireEvent.click(await screen.findByRole("button", { name: "Assess series" }));
  await fireEvent.click(await screen.findByLabelText(/details for First episode/));
  expect(await screen.findByText("Unusually low bitrate")).toBeVisible();
  expect(screen.queryByRole("button", { name: "Review plan" })).toBeNull();
});

it("requests a pass without changing a fixed plan", async () => {
  api.configureSeriesOptimization.mockClear();
  api.getSeriesOptimization.mockResolvedValue({ status: 200, data: { ...view, preferences: {
    enabled: true, automatic: false, requestMissing: true, targetHeight: 720,
  } } });
  render(EpisodeOptimization, { props: { seriesId: view.seriesId } });
  await fireEvent.click(await screen.findByRole("button", { name: "Check Now" }));
  expect(await screen.findByRole("button", { name: "Check Now" })).toBeDisabled();
  expect(api.checkSeriesOptimization).toHaveBeenCalledWith(view.seriesId, { showNsfw: false });
  expect(api.configureSeriesOptimization).not.toHaveBeenCalled();
});

it("shows the shortlist separately from a selection and loads only visible episode artwork", async () => {
  thumbnails.mockClear();
  const findings = Array.from({ length: 15 }, (_, i) => ({
    episodeId: "ep" + i, title: "Episode " + i, season: 1, episode: i + 1, canSearch: true, reasons: ["Check audio"],
  }));
  api.getSeriesOptimization.mockResolvedValue({ status: 200, data: { ...view, preferences: { enabled: true, automatic: true },
    history: [{ id: "review", description: "No confident match.", report: { total: 15, attached: 15, findings,
      searchNote: "107 releases considered · 0 indexer errors", model: "Test", searchedEpisodeId: "ep0",
      leads: [{ title: "Example S01E01 MULTI", indexer: "Example", bytes: 1000 }] } }] } });
  render(EpisodeOptimization, { props: { seriesId: view.seriesId } });
  await fireEvent.click(await screen.findByText(/107 releases considered · 1 shortlisted/));
  expect(screen.getByText("Example S01E01 MULTI")).toBeVisible();
  expect(screen.getByText(/Audio and video were not verified/)).toBeVisible();
  expect(thumbnails).toHaveBeenCalledWith(findings.slice(0, 12).map(f => f.episodeId).sort(), expect.objectContaining({ hideNsfw: true }));
  expect(screen.queryByText("Check audio")).toBeNull();
  await fireEvent.click(screen.getByLabelText("Last search details for Episode 0"));
  expect(screen.getByText("Check audio")).toBeVisible();
});
