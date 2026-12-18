import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/svelte";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { DATABASE_BACKUP_STATUS } from "$lib/api/generated/codes";
import DiagnosticsSection from "./DiagnosticsSection.svelte";

const mocks = vi.hoisted(() => ({
  api: vi.fn(), worker: vi.fn(), backups: vi.fn(), restore: vi.fn(), enqueue: vi.fn(),
}));
vi.mock("$lib/api/generated/prismedia", () => ({ getHealth: mocks.api, getDatabaseRestoreHealth: mocks.restore }));
vi.mock("$lib/api/jobs", () => ({
  fetchWorkerHealth: mocks.worker, backfillFingerprints: mocks.enqueue, rebuildPreviews: mocks.enqueue,
}));
vi.mock("$lib/api/settings", () => ({ fetchDatabaseBackups: mocks.backups }));

const action = () => screen.getByRole("button", { name: "Rebuild previews" });
const refresh = () => fireEvent.click(screen.getByRole("button", { name: "Refresh health" }));
describe("Server health and maintenance", () => {
  beforeEach(() => {
    vi.resetAllMocks();
    mocks.api.mockResolvedValue({ status: 200, data: { status: "ok", version: "3.18.0" } });
    mocks.worker.mockResolvedValue({ status: "online", workerId: "private-worker", lastSeenAt: null });
    mocks.backups.mockResolvedValue({ backups: [] });
    mocks.restore.mockResolvedValue({ status: 200, data: { restoreFailed: false, restorePending: false } });
  });
  afterEach(() => {
    cleanup();
    vi.unstubAllGlobals();
  });

  it("keeps working checks visible during a partial outage and warns before queueing offline", async () => {
    mocks.backups.mockRejectedValue(new Error("private path"));
    mocks.worker.mockResolvedValue({ status: "offline" });
    render(DiagnosticsSection);
    expect(await screen.findByText("Unavailable")).toBeVisible();
    expect(screen.getByText("Offline")).toBeVisible();
    expect(screen.getByText("Idle")).toBeVisible();
    expect(screen.getByText("Reachable")).toBeVisible();
    await fireEvent.click(action());
    expect(await screen.findByRole("alertdialog")).toHaveTextContent(/wait until it reconnects/);
    await fireEvent.click(screen.getByRole("button", { name: "Cancel" }));
    expect(mocks.enqueue).not.toHaveBeenCalled();
  });

  it("blocks queuing for an incomplete or pending restore check and recovers on refresh", async () => {
    mocks.restore.mockResolvedValueOnce({ status: 200, data: {} })
      .mockResolvedValueOnce({ status: 200, data: { restorePending: true, restoreFailed: false } });
    render(DiagnosticsSection);
    await screen.findByText("Unavailable");
    expect(action()).toBeDisabled();
    await refresh();
    await screen.findByText("Pending");
    expect(action()).toBeDisabled();
    await refresh();
    await waitFor(() => expect(action()).toBeEnabled());
    await fireEvent.click(action());
    mocks.enqueue.mockResolvedValue({ enqueued: 3, skipped: 4 });
    await fireEvent.click(await screen.findByRole("button", { name: "Queue work" }));
    expect(await screen.findByText(/3 queued · 4 skipped/)).toBeVisible();
    expect(mocks.enqueue).toHaveBeenCalledTimes(1);
  });

  it("reports the latest failure and last success without copying identifiers or errors", async () => {
    const writeText = vi.fn().mockResolvedValue(undefined);
    vi.stubGlobal("navigator", { clipboard: { writeText } });
    mocks.backups.mockResolvedValue({ backups: [
      { createdAt: "2026-07-01T01:00:00Z", status: DATABASE_BACKUP_STATUS.completed, backupPath: "private-location" },
      { createdAt: "2026-07-02T01:00:00Z", status: DATABASE_BACKUP_STATUS.failed, error: "private-error" },
    ] });
    render(DiagnosticsSection);
    expect(await screen.findByText("Latest failed")).toBeVisible();
    await fireEvent.click(screen.getByRole("button", { name: "Copy summary" }));
    expect(writeText).toHaveBeenCalledOnce();
    const summary = writeText.mock.calls[0][0];
    expect(summary).toContain("Last completed");
    expect(summary).not.toContain("private");
  });
});
