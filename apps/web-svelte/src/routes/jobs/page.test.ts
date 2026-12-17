import { cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/svelte";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { page } from "$app/state";
import { ENTITY_KIND, JOB_GRAPH_ORIGIN, JOB_GRAPH_STATUS, JOB_RUN_STATUS, JOB_TYPE } from "$lib/api/generated/codes";
import type { JobRun } from "$lib/api/generated/model";
import { cancelJobGraph, cancelJobRun, clearJobFailures, createJob, fetchJobs } from "$lib/api/jobs";
import Page from "./+page.svelte";

const notices = vi.hoisted(() => ({ observe: vi.fn(), reportFailure: vi.fn() }));
vi.mock("$lib/jobs/job-notices.svelte", () => ({ jobNotices: () => notices }));
vi.mock("$lib/nsfw/store.svelte", () => ({ useNsfw: () => ({ mode: "off" }) }));
vi.mock("$lib/api/settings", () => ({ fetchSettingsValues: async () => ({ values: {} }) }));
vi.mock("$lib/api/jobs", () => ({
  cancelJobRun: vi.fn(async () => ({ cancelled: 1 })),
  cancelJobGraph: vi.fn(async () => ({ cancelled: true })),
  clearJobFailures: vi.fn(async () => ({ cleared: 1 })),
  createJob: vi.fn(),
  fetchJobs: vi.fn(),
  fetchJobActivity: async () => ({ buckets: [], now: "2026-10-01T15:04:12Z" }),
  fetchJobGraphs: async () => ({ items: [{
    id: "workflow-1", displayName: "Coast", origin: JOB_GRAPH_ORIGIN.interactive,
    status: JOB_GRAPH_STATUS.running, currentNodeType: JOB_TYPE.generatePreview,
    nodeCount: 5, progress: 82, terminalNodeCount: 4, warningCount: 0, failedNodeCount: 0,
    updatedAt: "2026-10-01T15:04:05Z",
  }] }),
  fetchJobGraph: vi.fn(),
  fetchWorkerHealth: async () => ({ status: "online", lastSeenAt: null }),
}));

const original = page.url;
const run: JobRun = {
  id: "active", type: JOB_TYPE.generatePreview, status: JOB_RUN_STATUS.running,
  targetLabel: "Coast", targetKind: ENTITY_KIND.movie, targetId: "movie-42",
  progress: "82", message: "Preparing frames",
  createdAt: "2026-10-01T15:00:00Z", startedAt: "2026-10-01T15:00:12Z", finishedAt: null,
};
const failed: JobRun = {
  ...run, id: "failed", type: JOB_TYPE.scanBook, status: JOB_RUN_STATUS.failed,
  targetLabel: null, targetKind: null, targetId: null, message: "Folder unavailable", finishedAt: "2026-10-01T15:00:45Z",
};
const snapshot = { items: [run, failed], counts: [] };

function open(id?: string) {
  page.url = new URL("http://localhost/jobs" + (id ? "?runId=" + id : "")) as typeof page.url;
  render(Page);
}

describe("Jobs workspace", () => {
  beforeEach(() => {
    vi.clearAllMocks();
    vi.mocked(fetchJobs).mockResolvedValue(snapshot);
  });
  afterEach(() => {
    cleanup();
    page.url = original;
  });

  it("opens a notification, exposes an item link, and cancels only the selected run after confirmation", async () => {
    open(run.id);
    const selected = await screen.findByRole("article", { name: "Selected job" });
    expect(notices.observe).toHaveBeenCalledWith(snapshot, true);
    expect(within(selected).getByRole("link", { name: "Open item" })).toHaveAttribute("href", "/movies/movie-42");
    expect(within(selected).getByText("4m 0s")).toBeVisible();
    const cancel = within(selected).getByRole("button", { name: "Cancel job" });
    await fireEvent.click(cancel);
    const dialog = await screen.findByRole("alertdialog");
    expect(cancelJobRun).not.toHaveBeenCalled();
    await fireEvent.click(within(dialog).getByRole("button", { name: "Cancel" }));
    await waitFor(() => expect(screen.queryByRole("alertdialog")).toBeNull());
    expect(cancelJobRun).not.toHaveBeenCalled();
    await fireEvent.click(cancel);
    await fireEvent.click(within(await screen.findByRole("alertdialog")).getByRole("button", { name: "Cancel job" }));
    await waitFor(() => expect(cancelJobRun).toHaveBeenCalledExactlyOnceWith(run.id));
    expect(cancelJobGraph).not.toHaveBeenCalled();
  });

  it("queues a new catalog job only after explicitly confirming its scope", async () => {
    open(failed.id);
    await fireEvent.click(await screen.findByRole("button", { name: "Run again" }));
    const dialog = await screen.findByRole("alertdialog");
    expect(dialog).toHaveTextContent(/configured libraries/);
    expect(createJob).not.toHaveBeenCalled();
    await fireEvent.click(within(dialog).getByRole("button", { name: "Run job" }));
    await waitFor(() => expect(createJob).toHaveBeenCalledExactlyOnceWith(failed.type));
  });

  it("keeps workflow cancellation separate and explains acquisition impact", async () => {
    open();
    await fireEvent.click(await screen.findByRole("tab", { name: /Workflows/ }));
    await fireEvent.click(await screen.findByRole("button", { name: "Cancel" }));
    const dialog = await screen.findByRole("alertdialog");
    expect(dialog).toHaveTextContent(/linked acquisition/);
    expect(cancelJobGraph).not.toHaveBeenCalled();
    await fireEvent.click(within(dialog).getByRole("button", { name: "Cancel workflow" }));
    await waitFor(() => expect(cancelJobGraph).toHaveBeenCalledExactlyOnceWith("workflow-1"));
    expect(cancelJobRun).not.toHaveBeenCalled();
  });

  it("makes the server-wide scope of clearing failures explicit", async () => {
    open();
    await fireEvent.click(await screen.findByRole("tab", { name: /Failures/ }));
    await fireEvent.click(await screen.findByRole("button", { name: "Clear failures" }));
    const dialog = await screen.findByRole("alertdialog");
    expect(dialog).toHaveTextContent(/outside this view/);
    expect(clearJobFailures).not.toHaveBeenCalled();
    await fireEvent.click(within(dialog).getByRole("button", { name: "Clear failures" }));
    await waitFor(() => expect(clearJobFailures).toHaveBeenCalledOnce());
  });

  it("filters by status and visible text without searching hidden maintenance logs", async () => {
    const maintenance = { ...failed, id: "private", type: JOB_TYPE.libraryMaintenance, targetLabel: "Hidden name", message: "Secret path" };
    vi.mocked(fetchJobs).mockResolvedValue({ items: [run, maintenance, failed], counts: [] });
    open();
    const query = await screen.findByLabelText("Search recent jobs");
    await fireEvent.click(screen.getByRole("radio", { name: "Failed 2" }));
    expect(screen.queryByRole("button", { name: "Coast, Running" })).toBeNull();
    await fireEvent.input(query, { target: { value: "BOOK unavailable" } });
    expect(screen.getByRole("button", { name: "Book Scan, Failed" })).toBeVisible();
    await fireEvent.input(query, { target: { value: "secret" } });
    expect(screen.getByText("No matching recent jobs")).toBeVisible();
    await fireEvent.click(screen.getByRole("button", { name: "Clear filters" }));
    expect(screen.getByRole("button", { name: "Coast, Running" })).toBeVisible();
    expect(screen.queryByText(/Secret path|Hidden name/)).toBeNull();
  });

  it("never broadens a targeted scan failure into a full-library retry", async () => {
    const target = { ...failed, targetLabel: "Reading room", targetId: "room", targetKind: null };
    vi.mocked(fetchJobs).mockResolvedValue({ items: [target], counts: [] });
    open(target.id);
    const selected = await screen.findByRole("article", { name: "Selected job" });
    expect(within(selected).getByText("33s")).toBeVisible();
    expect(within(selected).queryByRole("button", { name: "Run again" })).toBeNull();
    expect(within(selected).queryByRole("link", { name: "Open item" })).toBeNull();
  });

  it("shows a retryable error instead of an empty queue, then handles a missing deep link", async () => {
    vi.mocked(fetchJobs).mockRejectedValueOnce(new Error("network"));
    open("old");
    await fireEvent.click(await screen.findByRole("button", { name: "Try again" }));
    expect(notices.reportFailure).toHaveBeenCalledWith(true);
    expect(await screen.findByText(/no longer in the visible recent runs/)).toBeVisible();
    expect(notices.observe).toHaveBeenCalledWith(snapshot, true);
  });
});
