import { fireEvent, render, screen, waitFor } from "@testing-library/svelte";
import { expect, it, vi } from "vitest";
import { ENTITY_KIND, IDENTIFY_QUEUE_STATE } from "$lib/api/generated/codes";
import MetadataMonitor from "./MetadataMonitor.svelte";

const api = vi.hoisted(() => ({
  checkMetadataMonitor: vi.fn(async () => ({ status: 204 })),
  getMetadataMonitor: vi.fn(),
  selectMetadataOption: vi.fn(),
  dismissMetadataReview: vi.fn(async () => ({ status: 204 })),
  recheckMetadataReview: vi.fn(async () => ({ status: 204 })),
  configureMetadataMonitor: vi.fn(async () => ({ status: 204 })),
  undoMetadataReview: vi.fn(async () => ({ status: 204 })),
}));
const identify = vi.hoisted(() => ({ fetchOptionalIdentifyQueueItemStatus: vi.fn(), requestIdentifySearch: vi.fn() }));
vi.mock("$lib/api/identify-client", () => identify);
vi.mock("$app/navigation", () => ({ goto: navigate }));
const navigate = vi.hoisted(() => vi.fn());
vi.mock("$lib/api/generated/prismedia", () => api);
vi.mock("$lib/nsfw/store.svelte", () => ({ useNsfw: () => ({ mode: "off" }) }));
vi.mock("$lib/stores/session.svelte", () => ({ useSession: () => ({ isAdmin: true, allowNsfw: true, ai: { upgradeReady: true } }) }));

const coverage = { dates: false, credits: false, episodeIds: false, artwork: false };
const data = { coverage, enabled: false, includeNsfw: false, calls: 0, dailyLimit: 25, reviews: [], hasMore: false };
/** Opens the optional fields and Vision checks under the settings row. */
const openCoverage = async () => fireEvent.click(await screen.findByRole("button", { name: "Fields and Vision" }));

it("requires explicit library approval and leaves adult content out by default", async () => {
  api.getMetadataMonitor.mockResolvedValue({ status: 200, data });
  render(MetadataMonitor, { props: { settings: true } });
  await fireEvent.click(await screen.findByRole("switch", { name: "Fill missing library metadata" }));
  expect(api.configureMetadataMonitor).not.toHaveBeenCalled();
  expect(await screen.findByText(/25 model calls per UTC day/)).toBeVisible();
  await fireEvent.click(screen.getByRole("button", { name: "Enable monitoring" }));
  await waitFor(() => expect(api.configureMetadataMonitor).toHaveBeenCalledWith({ enabled: true, includeNsfw: false, coverage }));
});

it("requires another approval to expand an existing grant and names remote artwork access", async () => {
  api.configureMetadataMonitor.mockClear();
  api.getMetadataMonitor.mockResolvedValue({ status: 200, data: { ...data, enabled: true } });
  render(MetadataMonitor, { props: { settings: true } });
  await openCoverage();
  await fireEvent.click(await screen.findByRole("checkbox", { name: "Posters and covers" }));
  await fireEvent.click(screen.getByRole("checkbox", { name: "Episode IDs" }));
  await fireEvent.click(screen.getByRole("button", { name: "Review changes" }));
  expect(await screen.findByText(/Image hosts will receive artwork requests/)).toBeVisible();
  expect(api.configureMetadataMonitor).not.toHaveBeenCalled();
  await fireEvent.click(screen.getByRole("button", { name: "Save changes" }));
  await waitFor(() => expect(api.configureMetadataMonitor).toHaveBeenCalledWith({
    enabled: true, includeNsfw: false, coverage: { ...coverage, artwork: true, episodeIds: true },
  }));
});

it("shows a reversible match even when only new fields were added", async () => {
  const review = { id: "d", kind: ENTITY_KIND.movie, title: "Example", entityId: "movie", reason: "Exact provider ID.",
    provider: "catalog", at: "2026-12-01T00:00:00Z", additions: [{ label: "Release date", value: "2001-02" }] };
  api.getMetadataMonitor.mockResolvedValue({ status: 200, data: { ...data, reviews: [review] } });
  render(MetadataMonitor);
  await fireEvent.click(await screen.findByText("Added · Release date"));
  expect(screen.getByText(/2001-02/)).toBeVisible();
  expect(screen.getByRole("button", { name: "Undo" })).toBeVisible();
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

it("compares held results, blocks conflicts and confirms only the previewed values", async () => {
  const row = { id: "review", entityId: "movie", title: "Island", kind: ENTITY_KIND.movie, reason: "Multiple matches",
    at: "2026-12-01T00:00:00Z", options: [
      { id: "old", title: "Island", year: 1980, evidence: "Wrong year", conflict: true },
      { id: "match", title: "Island", year: 2001, evidence: "Matching title", conflict: false },
    ] };
  api.getMetadataMonitor.mockResolvedValue({ status: 200, data: { ...data, enabled: true, pendingCount: 1, reviews: [row] } });
  api.selectMetadataOption.mockResolvedValueOnce({ status: 200, data: { revision: "first", fields: [{ label: "Studio", value: "Harbor" }] } })
    .mockResolvedValueOnce({ status: 409 });
  render(MetadataMonitor);
  await fireEvent.click(await screen.findByRole("button", { name: "Needs review · 1" }));
  await waitFor(() => expect(api.getMetadataMonitor).toHaveBeenLastCalledWith(expect.objectContaining({ pendingOnly: true, changesOnly: false })));
  await fireEvent.click(screen.getByRole("button", { name: "Compare 2 matches" }));
  expect(screen.getByText("Blocked by conflict")).toBeVisible();
  expect(screen.getAllByRole("button", { name: /Preview/ })).toHaveLength(1);
  await fireEvent.click(screen.getByRole("button", { name: "Preview Island, option 2" }));
  expect(await screen.findByText("Harbor")).toBeVisible();
  expect(api.selectMetadataOption).toHaveBeenCalledTimes(1);
  await fireEvent.click(screen.getByRole("button", { name: "Confirm additions" }));
  expect(await screen.findByText(/Couldn’t apply this preview/)).toBeVisible();
  expect(api.selectMetadataOption).toHaveBeenLastCalledWith("review", { optionId: "match", revision: "first" }, { showNsfw: false });
  expect(screen.queryByRole("button", { name: "Confirm additions" })).toBeNull();
});

it("can dismiss a private collection suggestion without adding a membership", async () => {
  const row = { id: "suggest", entityId: "movie", title: "Island", kind: ENTITY_KIND.movie, reason: "Suggested private collection",
    at: "2026-12-01T00:00:00Z", isCollection: true, options: [{ id: "one", title: "Adventure", evidence: "Genre" }] };
  api.getMetadataMonitor.mockResolvedValueOnce({ status: 200, data: { ...data, enabled: true, coverage: { collections: true }, reviews: [row] } })
    .mockResolvedValue({ status: 200, data: { ...data, reviews: [{ ...row, dismissedAt: row.at }] } });
  render(MetadataMonitor);
  await fireEvent.click(await screen.findByRole("button", { name: "Dismiss" }));
  expect(await screen.findByRole("button", { name: "Reopen" })).toBeVisible();
  expect(api.dismissMetadataReview).toHaveBeenCalledWith("suggest", { dismissed: true, showNsfw: false });
});

it("requires a separate artwork grant and identifies the Vision model at approval", async () => {
  api.configureMetadataMonitor.mockClear();
  api.getMetadataMonitor.mockResolvedValue({ status: 200, data: { ...data, enabled: true, coverage: { ...coverage, artwork: true } } });
  const { rerender } = render(MetadataMonitor, { props: { settings: true } });
  await openCoverage();
  const option = await screen.findByRole("checkbox", { name: "Check artwork with Vision" });
  expect(option).toBeDisabled();
  await rerender({ settings: true, visionLabel: "Home · Visual model" });
  await fireEvent.click(option);
  await fireEvent.click(screen.getByRole("button", { name: "Review changes" }));
  expect(await screen.findByText(/Home · Visual model.*up to three plugin thumbnails/)).toBeVisible();
  expect(api.configureMetadataMonitor).not.toHaveBeenCalled();
  await fireEvent.click(screen.getByRole("button", { name: "Save changes" }));
  await waitFor(() => expect(api.configureMetadataMonitor).toHaveBeenCalledWith({
    enabled: true, includeNsfw: false, coverage: { ...coverage, artwork: true, vision: true },
  }));
});

it("shows held artwork side by side and confirms the exact preview of the selected image", async () => {
  api.selectMetadataOption.mockClear();
  const review = { id: "art", entityId: "movie", kind: ENTITY_KIND.movie, title: "Island", at: "2026-12-01T00:00:00Z",
    reason: "Check artwork before adding it.", options: [
      { id: "first", title: "Poster · 600 × 900", evidence: "Possible watermark", artworkThumbnail: "QUJD" },
      { id: "second", title: "Cover · 500 × 750", evidence: "Check edition", artworkThumbnail: "REVG" },
    ] };
  api.getMetadataMonitor.mockResolvedValue({ status: 200, data: { ...data, enabled: true,
    coverage: { ...coverage, artwork: true, vision: true }, reviews: [review] } });
  api.selectMetadataOption.mockResolvedValueOnce({ status: 200, data: { revision: "verified", artworkPreview: "REVG", fields: [
    { label: "Cover", value: "500 × 750" },
  ] } }).mockResolvedValueOnce({ status: 200, data: {} });
  render(MetadataMonitor);
  await fireEvent.click(await screen.findByRole("button", { name: "Compare artwork" }));
  expect(screen.getAllByRole("img")).toHaveLength(2);
  expect(screen.getByText("Possible watermark")).toBeVisible();
  await fireEvent.click(screen.getByRole("button", { name: "Preview artwork 2" }));
  expect(await screen.findByText("500 × 750")).toBeVisible();
  expect(api.selectMetadataOption).toHaveBeenCalledTimes(1);
  await fireEvent.click(screen.getByRole("button", { name: "Add artwork" }));
  expect(api.selectMetadataOption).toHaveBeenLastCalledWith("art", { optionId: "second", revision: "verified" }, { showNsfw: false });
});

it("requires frame access separately from artwork and discloses stills before approval", async () => {
  api.configureMetadataMonitor.mockClear();
  api.getMetadataMonitor.mockResolvedValue({ status: 200, data: { ...data, enabled: true } });
  const { rerender } = render(MetadataMonitor, { props: { settings: true, visionLabel: "Artwork model" } });
  await openCoverage();
  const option = await screen.findByRole("checkbox", { name: "Identify uncertain videos with Vision" });
  expect(option).toBeDisabled();
  await rerender({ settings: true, frameLabel: "Home · Visual model" });
  await fireEvent.click(option);
  await fireEvent.click(screen.getByRole("button", { name: "Review changes" }));
  expect(await screen.findByText(/Home · Visual model.*five stills.*burned-in subtitles/)).toBeVisible();
  expect(api.configureMetadataMonitor).not.toHaveBeenCalled();
  await fireEvent.click(screen.getByRole("button", { name: "Save changes" }));
  await waitFor(() => expect(api.configureMetadataMonitor).toHaveBeenCalledWith({
    enabled: true, includeNsfw: false, coverage: { ...coverage, frames: true },
  }));
});

it("opens video evidence at the reported timestamp and keeps stale observations read-only", async () => {
  const row = { id: "e", entityId: "clip", title: "Disc 3", kind: ENTITY_KIND.videoEpisode, reason: "Multiple matches",
    at: "2026-12-01T00:00:00Z", frameCheck: { provider: "Home", model: "Vision", status: "Checked",
      samples: [{ seconds: 68, title: "Lost at Sea", episode: 2, credits: ["First Actor"], details: ["lighthouse"], uncertain: true }] } };
  api.getMetadataMonitor.mockResolvedValue({ status: 200, data: { ...data, reviews: [row, { ...row, id: "s", stale: true }] } });
  render(MetadataMonitor);
  for (const summary of await screen.findAllByText("Video evidence · 1 frame")) await fireEvent.click(summary);
  expect(screen.getAllByText("Lost at Sea · Episode 2")[0]).toBeVisible();
  expect(screen.getAllByText("Uncertain reading")[0]).toBeVisible();
  expect(screen.getAllByText("Credits · First Actor")[0]).toBeVisible();
  await fireEvent.click(screen.getByRole("button", { name: "Play Disc 3 at 1:08" }));
  expect(navigate).toHaveBeenCalledWith("/videos/clip?t=68", expect.objectContaining({ state: { episodePlay: { id: "clip", startOver: false } } }));
  const search = screen.getByRole("button", { name: "Search Identify for “Lost at Sea”" });
  await fireEvent.click(search);
  expect(identify.requestIdentifySearch).not.toHaveBeenCalled();
  await fireEvent.click(screen.getByRole("button", { name: "Search plugins" }));
  await waitFor(() => expect(identify.requestIdentifySearch).toHaveBeenCalledWith("clip", null, { title: "Lost at Sea", requireChoice: true }, true));
  await waitFor(() => expect(screen.queryByRole("button", { name: "Search plugins" })).toBeNull());
  identify.fetchOptionalIdentifyQueueItemStatus.mockResolvedValueOnce({ state: IDENTIFY_QUEUE_STATE.queued });
  await fireEvent.click(search);
  await fireEvent.click(screen.getByRole("button", { name: "Search plugins" }));
  await waitFor(() => expect(identify.fetchOptionalIdentifyQueueItemStatus).toHaveBeenCalledTimes(2));
  expect(identify.requestIdentifySearch).toHaveBeenCalledTimes(1);
});

it("opens a film’s own player at the frame instead of its saved position", async () => {
  const row = { id: "film-review", entityId: "film", title: "Island", kind: ENTITY_KIND.movie, reason: "Multiple matches",
    at: "2026-12-01T00:00:00Z", frameCheck: { samples: [{ seconds: 91, title: "Island", credits: [], details: [] }] } };
  api.getMetadataMonitor.mockResolvedValue({ status: 200, data: { ...data, reviews: [row] } });
  render(MetadataMonitor);
  await fireEvent.click(await screen.findByText("Video evidence · 1 frame"));
  await fireEvent.click(screen.getByRole("button", { name: "Play Island at 1:31" }));
  expect(navigate).toHaveBeenCalledWith("/movies/film?t=91", expect.objectContaining({ state: { episodePlay: { id: "film", startOver: false } } }));
});

it("checks enabled metadata monitoring using the current visibility", async () => {
  api.getMetadataMonitor.mockResolvedValue({ status: 200, data: { ...data, enabled: true } });
  render(MetadataMonitor, { props: { settings: true } });
  await fireEvent.click(await screen.findByRole("button", { name: "Check Now" }));
  expect(api.checkMetadataMonitor).toHaveBeenCalledWith({ showNsfw: false });
});
