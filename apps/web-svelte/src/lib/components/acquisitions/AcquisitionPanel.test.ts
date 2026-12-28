import { cleanup, fireEvent, render, waitFor, within } from "@testing-library/svelte";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  ACQUISITION_IMPORT_DECISION,
  ACQUISITION_STATUS,
  DOWNLOAD_PROTOCOL,
  ENTITY_KIND,
} from "$lib/api/generated/codes";
import type { AcquisitionDetail, ReleaseCandidateView } from "$lib/api/generated/model";
import AcquisitionPanel from "./AcquisitionPanel.svelte";
import AcquisitionPanelFeedbackTestHarness from "./AcquisitionPanel.feedback-test-harness.svelte";

const mocks = vi.hoisted(() => ({
  fetchAcquisition: vi.fn(),
  fetchAcquisitionFiles: vi.fn(),
  fetchAcquisitionHistory: vi.fn(),
  fetchAcquisitionManualImportReview: vi.fn(),
  retryAcquisitionImport: vi.fn(),
  submitAcquisitionManualImport: vi.fn(),
  reSearchAcquisition: vi.fn(),
  queueAcquisitionCandidate: vi.fn(),
  rejectAcquisitionManualImport: vi.fn(),
  deleteAcquisition: vi.fn(),
  goto: vi.fn(),
}));

vi.mock("$app/navigation", () => ({ goto: mocks.goto }));
vi.mock("$app/paths", () => ({ resolve: (path: string) => path }));

vi.mock("$lib/api/acquisitions", () => ({
  blocklistAcquisitionCandidate: vi.fn(),
  cancelAcquisition: vi.fn(),
  deleteAcquisition: mocks.deleteAcquisition,
  fetchAcquisition: mocks.fetchAcquisition,
  fetchAcquisitionFiles: mocks.fetchAcquisitionFiles,
  fetchAcquisitionHistory: mocks.fetchAcquisitionHistory,
  fetchAcquisitionManualImportReview: mocks.fetchAcquisitionManualImportReview,
  fetchAcquisitionTransfer: vi.fn(),
  queueAcquisitionCandidate: mocks.queueAcquisitionCandidate,
  rejectAcquisitionManualImport: mocks.rejectAcquisitionManualImport,
  reSearchAcquisition: mocks.reSearchAcquisition,
  retryAcquisitionImport: mocks.retryAcquisitionImport,
  submitAcquisitionManualImport: mocks.submitAcquisitionManualImport,
  uploadManualTorrent: vi.fn(),
}));

vi.mock("$lib/components/entities/ConfirmDialog.svelte", async () => ({
  default: (await import("./ConfirmDialog.test-stub.svelte")).default,
}));

describe("AcquisitionPanel", () => {
  let poll: (() => void | Promise<void>) | null;

  it("explains an interrupted import without suggesting an unavailable torrent upload", async () => {
    const interrupted = acquisition(ACQUISITION_STATUS.failed, true);
    interrupted.summary.statusMessage = "The destination ran out of space.";
    mocks.fetchAcquisition.mockResolvedValue(interrupted);
    const view = render(AcquisitionPanel, { acquisitionId: "acquisition-1", detail: interrupted });

    expect(await view.findByText("The destination ran out of space.")).toBeTruthy();
    expect(view.getByText("Import can be resumed")).toBeTruthy();
    expect(view.queryByText("No releases found")).toBeNull();
    expect(view.queryByText(/upload a .torrent manually below/)).toBeNull();
    expect(view.getByRole("button", { name: "Retry import" })).toBeTruthy();
  });

  it("groups recovery actions in the card footer after the work area", async () => {
    const interrupted = acquisition(ACQUISITION_STATUS.failed, true);
    mocks.fetchAcquisition.mockResolvedValue(interrupted);
    const view = render(AcquisitionPanel, { acquisitionId: "acquisition-1", detail: interrupted });
    const retry = await view.findByRole("button", { name: "Retry import" });
    expect(retry.closest('[data-slot="card-footer"]')).not.toBeNull();
    expect(view.getByRole("button", { name: "Start over" }).closest('[data-slot="card-footer"]'))
      .toBe(retry.closest('[data-slot="card-footer"]'));
  });

  beforeEach(() => {
    vi.clearAllMocks();
    poll = null;
    mocks.fetchAcquisitionFiles.mockResolvedValue({ imported: false, files: [] });
    mocks.fetchAcquisitionHistory.mockResolvedValue([]);
    mocks.fetchAcquisitionManualImportReview.mockResolvedValue({
      available: false,
      files: [],
      targets: [],
      message: "File mapping is unavailable.",
    });
    const originalSetInterval = globalThis.setInterval;
    vi.spyOn(globalThis, "setInterval").mockImplementation((handler, timeout) => {
      if (timeout === 3000) {
        poll = handler as () => void | Promise<void>;
        return 1 as unknown as ReturnType<typeof setInterval>;
      }
      return originalSetInterval(handler, timeout);
    });
  });

  afterEach(() => {
    cleanup();
    vi.restoreAllMocks();
  });

  it("retries a failed initial read without starting another search", async () => {
    mocks.fetchAcquisition.mockRejectedValueOnce(new Error("Connection interrupted"))
      .mockResolvedValueOnce(acquisition(ACQUISITION_STATUS.awaitingSelection));
    const view = render(AcquisitionPanel, { acquisitionId: "acquisition-1" });
    const retry = await view.findByRole("button", { name: "Retry loading" });
    expect(view.queryByText("Loading…")).not.toBeInTheDocument();
    await fireEvent.click(retry);
    await view.findByRole("heading", { name: "Choose a release" });
    expect(mocks.fetchAcquisition).toHaveBeenCalledTimes(2);
  });

  it("notifies its owner exactly once when polling observes Imported", async () => {
    const onImported = vi.fn();
    mocks.fetchAcquisition
      .mockResolvedValueOnce(acquisition(ACQUISITION_STATUS.importing))
      .mockResolvedValue(acquisition(ACQUISITION_STATUS.imported));

    render(AcquisitionPanel, {
      acquisitionId: "acquisition-1",
      detail: acquisition(ACQUISITION_STATUS.importing),
      onImported,
    });

    await waitFor(() => expect(mocks.fetchAcquisition).toHaveBeenCalledOnce());
    await waitFor(() => expect(mocks.fetchAcquisitionFiles).toHaveBeenCalledOnce());
    expect(poll).not.toBeNull();

    await poll?.();
    expect(mocks.fetchAcquisition).toHaveBeenCalledTimes(2);
    await waitFor(() => expect(onImported).toHaveBeenCalledOnce());

    await poll?.();
    expect(onImported).toHaveBeenCalledOnce();
  });

  it("does not report an acquisition that was already Imported on first paint", async () => {
    const onImported = vi.fn();
    mocks.fetchAcquisition.mockResolvedValue(acquisition(ACQUISITION_STATUS.imported));
    mocks.fetchAcquisitionFiles.mockResolvedValue({ imported: true, files: [] });

    render(AcquisitionPanel, {
      acquisitionId: "acquisition-1",
      detail: acquisition(ACQUISITION_STATUS.imported),
      onImported,
    });

    await waitFor(() => expect(mocks.fetchAcquisition).toHaveBeenCalledOnce());
    expect(onImported).not.toHaveBeenCalled();
  });

  it("lists files that share a name on different discs", async () => {
    const imported = acquisition(ACQUISITION_STATUS.imported);
    mocks.fetchAcquisition.mockResolvedValue(imported);
    mocks.fetchAcquisitionFiles.mockResolvedValue({
      imported: true,
      files: ["Disc 1", "Disc 2"].map((disc) => ({
        id: disc,
        name: "01 - Intro.flac",
        sourceRelativePath: `${disc}/01 - Intro.flac`,
        sizeBytes: 10,
        progress: 1,
        decision: ACQUISITION_IMPORT_DECISION.skipExisting,
      })),
    });

    const view = render(AcquisitionPanel, { acquisitionId: "acquisition-1", detail: imported });

    await fireEvent.click(await view.findByRole("button", { name: /Files/ }));
    expect(view.getAllByText("01 - Intro.flac")).toHaveLength(2);
  });

  it("explains which downloaded tracks were left out of a partial import", async () => {
    const message = "Added 1 of 2 downloaded tracks. The album already had 1 of them and kept its own copy.";
    const imported = acquisition(ACQUISITION_STATUS.imported);
    imported.summary.statusMessage = message;
    mocks.fetchAcquisition.mockResolvedValue(imported);
    mocks.fetchAcquisitionFiles.mockResolvedValue({
      imported: true,
      files: [
        { name: "05 New Donk City.flac", sizeBytes: 10, progress: 1, decision: ACQUISITION_IMPORT_DECISION.placeNew },
        { name: "11 Staff Roll.flac", sizeBytes: 10, progress: 1, decision: ACQUISITION_IMPORT_DECISION.skipExisting },
      ],
    });

    const view = render(AcquisitionPanel, { acquisitionId: "acquisition-1", detail: imported });

    expect(await view.findByText(message)).toBeInTheDocument();
    await fireEvent.click(await view.findByRole("button", { name: /Files/ }));
    expect(view.getAllByText("Not added. Your library already had this one.")).toHaveLength(1);
  });

  it("does not reload when refreshed detail is published back through its owner", async () => {
    const waiting = acquisition(ACQUISITION_STATUS.waitingForDownloadClient);
    let resolveInitialLoad!: (detail: AcquisitionDetail) => void;
    mocks.fetchAcquisition
      .mockImplementationOnce(() => new Promise<AcquisitionDetail>((resolve) => {
        resolveInitialLoad = resolve;
      }))
      // Hold a feedback-triggered second request open so the pre-fix loop remains bounded.
      .mockImplementation(() => new Promise<AcquisitionDetail>(() => {}));

    render(AcquisitionPanelFeedbackTestHarness, { initialDetail: waiting });

    await waitFor(() => expect(mocks.fetchAcquisition).toHaveBeenCalledOnce());
    await waitFor(() => expect(mocks.fetchAcquisitionHistory).toHaveBeenCalledOnce());

    resolveInitialLoad({
      ...waiting,
      summary: { ...waiting.summary },
    });
    await new Promise((resolve) => setTimeout(resolve, 25));

    expect(mocks.fetchAcquisition).toHaveBeenCalledOnce();
    expect(mocks.fetchAcquisitionHistory).toHaveBeenCalledOnce();
  });

  it("keeps polling through Downloaded and reports the following Imported state", async () => {
    const onImported = vi.fn();
    mocks.fetchAcquisition
      .mockResolvedValueOnce(acquisition(ACQUISITION_STATUS.downloaded))
      .mockResolvedValue(acquisition(ACQUISITION_STATUS.imported));

    render(AcquisitionPanel, {
      acquisitionId: "acquisition-1",
      detail: acquisition(ACQUISITION_STATUS.downloaded),
      onImported,
    });

    await waitFor(() => expect(mocks.fetchAcquisition).toHaveBeenCalledOnce());
    await waitFor(() => expect(mocks.fetchAcquisitionFiles).toHaveBeenCalledOnce());
    expect(poll).not.toBeNull();
    await poll?.();
    await waitFor(() => expect(onImported).toHaveBeenCalledOnce());
  });

  it("lets a completed download retry when automatic import handoff is stranded", async () => {
    const downloaded = acquisition(ACQUISITION_STATUS.downloaded);
    mocks.fetchAcquisition.mockResolvedValue(downloaded);
    mocks.retryAcquisitionImport.mockResolvedValue(downloaded);

    const view = render(AcquisitionPanel, {
      acquisitionId: "acquisition-1",
      detail: downloaded,
    });

    const retry = await view.findByRole("button", { name: "Retry import" });
    await fireEvent.click(retry);

    expect(mocks.retryAcquisitionImport).toHaveBeenCalledWith("acquisition-1", false);
  });

  it("blocks dangerous files while allowing reviewed media to satisfy several episodes", async () => {
    const held = acquisition(ACQUISITION_STATUS.manualImportRequired);
    held.summary.statusMessage = "The download's files carry no recognizable episode numbering; import manually.";
    mocks.fetchAcquisition.mockResolvedValue(held);
    mocks.fetchAcquisitionManualImportReview.mockResolvedValue({
      available: true,
      message: "Choose the downloaded file that contains each expected episode.",
      warning: "This download contains a potentially dangerous file: pack/RARBG_DO_NOT_MIRROR.exe. Verify the media before continuing.",
      files: [
        { sourceRelativePath: "pack/video-a.mp4", name: "video-a.mp4", sizeBytes: 1_000, canMap: true, suggestedTargetEntityId: "episode-1", isDangerous: false },
        { sourceRelativePath: "pack/video-b.mp4", name: "video-b.mp4", sizeBytes: 2_000, canMap: true, suggestedTargetEntityId: null, isDangerous: false },
        { sourceRelativePath: "pack/poster.jpg", name: "poster.jpg", sizeBytes: 300, canMap: false, suggestedTargetEntityId: null, isDangerous: false },
        { sourceRelativePath: "pack/RARBG_DO_NOT_MIRROR.exe", name: "RARBG_DO_NOT_MIRROR.exe", sizeBytes: 400, canMap: false, suggestedTargetEntityId: null, isDangerous: true },
      ],
      targets: [
        { entityId: "episode-1", title: "First Day", position: 1 },
        { entityId: "episode-2", title: "Second Day", position: 2 },
      ],
    });
    mocks.submitAcquisitionManualImport.mockResolvedValue(acquisition(ACQUISITION_STATUS.importing));

    const view = render(AcquisitionPanel, { acquisitionId: "acquisition-1", detail: held });

    expect(await view.findByRole("heading", { name: "Import blocked" })).toBeInTheDocument();
    expect(await view.findByText("Choose files to import")).toBeInTheDocument();
    expect(await view.findByText("01 · First Day")).toBeInTheDocument();
    expect(view.getByText("02 · Second Day")).toBeInTheDocument();
    expect((await view.findAllByText("pack/video-a.mp4")).length).toBeGreaterThan(0);
    expect(view.getAllByText("pack/video-b.mp4").length).toBeGreaterThan(0);
    expect(view.getByText("pack/poster.jpg")).toBeInTheDocument();
    expect(view.getByText("Other downloaded file")).toBeInTheDocument();
    expect(view.getByRole("alert")).toHaveTextContent("Unsafe file blocked");
    expect(view.getByText("Blocked, potentially dangerous")).toBeInTheDocument();
    expect(view.queryByRole("button", { name: "Import anyway" })).toBeNull();
    expect(view.queryByRole("button", { name: "Search again" })).toBeNull();

    await fireEvent.keyDown(view.getByRole("button", { name: "Downloaded file for 02 · Second Day" }), { key: "ArrowDown" });
    const fileMenu = view.getByRole("listbox");
    expect(document.body).toContainElement(fileMenu);
    expect(view.container).not.toContainElement(fileMenu);
    expect(view.queryByRole("option", { name: "pack/RARBG_DO_NOT_MIRROR.exe" })).toBeNull();
    const alreadyMappedFile = await view.findByRole("option", { name: "pack/video-a.mp4 Mapped" });
    expect(alreadyMappedFile).not.toHaveAttribute("data-disabled");
    await fireEvent.pointerUp(alreadyMappedFile);
    await fireEvent.click(view.getByRole("button", { name: "Accept and import" }));

    expect(mocks.submitAcquisitionManualImport).not.toHaveBeenCalled();
    expect(view.getByRole("dialog", { name: "Import from this potentially unsafe download?" })).toBeInTheDocument();
    await fireEvent.click(view.getByRole("button", { name: "Confirm Accept and import" }));

    expect(mocks.submitAcquisitionManualImport).toHaveBeenCalledWith("acquisition-1", [
      { sourceRelativePath: "pack/video-a.mp4", targetEntityId: "episode-1" },
      { sourceRelativePath: "pack/video-a.mp4", targetEntityId: "episode-2" },
    ]);
  });

  it("confirms rejection before removing, blocklisting, and resetting the held release", async () => {
    const held = acquisition(ACQUISITION_STATUS.manualImportRequired);
    const onReset = vi.fn();
    mocks.fetchAcquisition.mockResolvedValue(held);
    mocks.fetchAcquisitionManualImportReview.mockResolvedValue({
      available: true,
      message: "Choose the downloaded file that contains each expected episode.",
      files: [
        { sourceRelativePath: "pack/video.mp4", name: "video.mp4", sizeBytes: 1_000, canMap: true, suggestedTargetEntityId: null },
      ],
      targets: [{ entityId: "episode-1", title: "First Day", position: 1 }],
    });
    mocks.rejectAcquisitionManualImport.mockResolvedValue(undefined);

    const view = render(AcquisitionPanel, {
      acquisitionId: "acquisition-1",
      detail: held,
      onReset,
    });

    await fireEvent.click(await view.findByRole("button", { name: "Reject and search again" }));
    const dialog = view.getByRole("dialog", { name: "Reject this downloaded release?" });
    expect(within(dialog).getByText(/blocklists this exact release/i)).toBeInTheDocument();
    await fireEvent.click(within(dialog).getByRole("button", { name: "Confirm Reject" }));

    await waitFor(() => expect(mocks.rejectAcquisitionManualImport).toHaveBeenCalledWith("acquisition-1"));
    expect(onReset).toHaveBeenCalledOnce();
  });

  it("reports Imported when the bound detail is advanced by its owner", async () => {
    const onImported = vi.fn();
    mocks.fetchAcquisition.mockResolvedValue(acquisition(ACQUISITION_STATUS.importing));
    const view = render(AcquisitionPanel, {
      acquisitionId: "acquisition-1",
      detail: acquisition(ACQUISITION_STATUS.importing),
      onImported,
    });

    await waitFor(() => expect(mocks.fetchAcquisition).toHaveBeenCalledOnce());
    await view.rerender({
      acquisitionId: "acquisition-1",
      detail: acquisition(ACQUISITION_STATUS.imported),
      onImported,
    });

    await waitFor(() => expect(onImported).toHaveBeenCalledOnce());
  });

  it("allows long acquisition filenames to wrap at any character", async () => {
    const downloaded = acquisition(ACQUISITION_STATUS.downloaded);
    const filename = "Frozen.[2013].Soundtrack.[Deluxe.Edition].[Christophe.Beck].".repeat(4) + "flac";
    mocks.fetchAcquisition.mockResolvedValue(downloaded);
    mocks.fetchAcquisitionFiles.mockResolvedValue({
      imported: false,
      files: [{ name: filename, sizeBytes: 1234, progress: 1 }],
    });

    const view = render(AcquisitionPanel, {
      acquisitionId: "acquisition-1",
      detail: downloaded,
    });

    const fileLabel = await view.findByText(filename);
    expect(fileLabel).not.toHaveClass("truncate");
    expect(fileLabel).toHaveClass("whitespace-normal", "[overflow-wrap:anywhere]");
  });

  it("offers exact import resume instead of Search again for a failed durable checkpoint", async () => {
    const failed = acquisition(ACQUISITION_STATUS.failed, true);
    mocks.fetchAcquisition.mockResolvedValue(failed);
    mocks.retryAcquisitionImport.mockResolvedValue(failed);

    const view = render(AcquisitionPanel, {
      acquisitionId: "acquisition-1",
      detail: failed,
    });

    const retry = await view.findByRole("button", { name: "Retry import" });
    expect(view.queryByRole("button", { name: "Search again" })).toBeNull();
    await fireEvent.click(retry);
    expect(mocks.retryAcquisitionImport).toHaveBeenCalledWith("acquisition-1", false);
  });

  it("offers exact import resume instead of search or cancel for a reviewed durable checkpoint", async () => {
    const awaiting = acquisition(ACQUISITION_STATUS.awaitingSelection, true);
    mocks.fetchAcquisition.mockResolvedValue(awaiting);
    mocks.retryAcquisitionImport.mockResolvedValue(awaiting);

    const view = render(AcquisitionPanel, {
      acquisitionId: "acquisition-1",
      detail: awaiting,
    });

    const retry = await view.findByRole("button", { name: "Retry import" });
    expect(view.queryByRole("button", { name: "Search again" })).toBeNull();
    expect(view.queryByRole("button", { name: "Cancel" })).toBeNull();
    await fireEvent.click(retry);
    expect(mocks.retryAcquisitionImport).toHaveBeenCalledWith("acquisition-1", false);
  });

  it("confirms that a manual release pick replaces the interrupted import", async () => {
    const awaiting = acquisition(ACQUISITION_STATUS.awaitingSelection, true);
    awaiting.candidates = [candidate()];
    mocks.fetchAcquisition.mockResolvedValue(awaiting);
    mocks.queueAcquisitionCandidate.mockResolvedValue(acquisition(ACQUISITION_STATUS.queued));

    const view = render(AcquisitionPanel, {
      acquisitionId: "acquisition-1",
      detail: awaiting,
    });

    await fireEvent.click((await view.findAllByRole("button", { name: "Download" }))[0]);

    expect(mocks.queueAcquisitionCandidate).not.toHaveBeenCalled();
    const dialog = view.getByRole("dialog", { name: "Replace the interrupted import?" });
    expect(within(dialog).getByText(/clears its partial files and current download/i)).toBeInTheDocument();
    expect(within(dialog).getByText(/Avatar: The Last Airbender/i)).toBeInTheDocument();
    await fireEvent.click(within(dialog).getByRole("button", { name: "Confirm Replace and download" }));

    await waitFor(() => expect(mocks.queueAcquisitionCandidate).toHaveBeenCalledWith(
      "acquisition-1",
      "release-1",
    ));
  });

  it("offers a confirmed destructive start-over for a failed durable checkpoint", async () => {
    const failed = acquisition(ACQUISITION_STATUS.failed, true);
    const onReset = vi.fn();
    mocks.fetchAcquisition.mockResolvedValue(failed);
    mocks.deleteAcquisition.mockResolvedValue(undefined);

    const view = render(AcquisitionPanel, {
      acquisitionId: "acquisition-1",
      detail: failed,
      onReset,
    });

    await fireEvent.click(await view.findByRole("button", { name: "Start over" }));
    const dialog = view.getByRole("dialog", { name: "Start this acquisition over?" });
    expect(within(dialog).getByText(/deletes every file owned by the interrupted import/i)).toBeInTheDocument();
    await fireEvent.click(within(dialog).getByRole("button", { name: "Confirm Start over" }));

    await waitFor(() => expect(mocks.deleteAcquisition).toHaveBeenCalledWith("acquisition-1"));
    expect(onReset).toHaveBeenCalledOnce();
  });

  it("does not offer retry while a durable import is already running", async () => {
    const importing = acquisition(ACQUISITION_STATUS.importing, true);
    mocks.fetchAcquisition.mockResolvedValue(importing);

    const view = render(AcquisitionPanel, {
      acquisitionId: "acquisition-1",
      detail: importing,
    });

    await waitFor(() => expect(mocks.fetchAcquisition).toHaveBeenCalledOnce());
    expect(view.queryByRole("button", { name: "Retry import" })).toBeNull();
    expect(view.queryByRole("button", { name: "Search again" })).toBeNull();
  });

  it("polls cleanup without exposing cancel, search, selection, or import actions", async () => {
    const stopping = acquisition(ACQUISITION_STATUS.stopping, true);
    mocks.fetchAcquisition.mockResolvedValue(stopping);

    const view = render(AcquisitionPanel, {
      acquisitionId: "acquisition-1",
      detail: stopping,
    });

    await waitFor(() => expect(mocks.fetchAcquisition).toHaveBeenCalledOnce());
    expect(poll).not.toBeNull();
    expect(view.getByRole("heading", { name: "Cleaning up acquisition" })).toBeInTheDocument();
    expect(view.queryByRole("button", { name: "Cancel" })).toBeNull();
    expect(view.queryByRole("button", { name: "Search again" })).toBeNull();
    expect(view.queryByRole("button", { name: "Retry import" })).toBeNull();
    expect(view.queryByRole("button", { name: "Import anyway" })).toBeNull();
    expect(view.queryByText("Releases")).toBeNull();
  });

  it("leaves stable Entity monitoring to the owning acquisition card", async () => {
    const pending = acquisition(ACQUISITION_STATUS.pending);
    mocks.fetchAcquisition.mockResolvedValue(pending);

    const view = render(AcquisitionPanel, {
      acquisitionId: "acquisition-1",
      detail: pending,
    });

    await waitFor(() => expect(mocks.fetchAcquisition).toHaveBeenCalledOnce());
    expect(view.queryByRole("button", { name: /monitor/i })).toBeNull();
  });

  it("explains how previously held requests resume without a release date", async () => {
    const waiting = acquisition(ACQUISITION_STATUS.waitingForRelease);
    waiting.summary.releaseDateMetadataUnavailable = true;
    waiting.summary.statusMessage = "The configured metadata provider did not return a streaming release date. This item is waiting: check again later, search manually, or enter the date yourself.";
    mocks.fetchAcquisition.mockResolvedValue(waiting);
    mocks.reSearchAcquisition.mockResolvedValue(acquisition(ACQUISITION_STATUS.searching));

    const view = render(AcquisitionPanel, {
      acquisitionId: "acquisition-1",
      detail: waiting,
    });

    expect(await view.findByRole("heading", { name: "Release date unknown" })).toBeInTheDocument();
    expect(view.getByText("Wanted")).toBeInTheDocument();
    expect(view.getByText(/next check without a release date/i)).toBeInTheDocument();
    await fireEvent.click(view.getByRole("button", { name: "Enter release date" }));
    expect(mocks.goto).toHaveBeenCalledWith("/?edit=dates#entity-dates-editor");
    await fireEvent.click(view.getByRole("button", { name: "Manual search" }));
    expect(mocks.reSearchAcquisition).toHaveBeenCalledWith("acquisition-1", undefined);
  });

  it("keeps manual search available for known future releases", async () => {
    const waiting = acquisition(ACQUISITION_STATUS.waitingForRelease);
    waiting.summary.statusMessage = "Waiting for a future streaming release.";
    mocks.fetchAcquisition.mockResolvedValue(waiting);

    const view = render(AcquisitionPanel, {
      acquisitionId: "acquisition-1",
      detail: waiting,
    });

    expect(await view.findByRole("heading", { name: "Waiting for release" })).toBeInTheDocument();
    expect(view.getByText("Scheduled")).toBeInTheDocument();
    expect(view.queryByRole("button", { name: "Enter release date" })).toBeNull();
    expect(view.getByRole("button", { name: "Manual search" })).toBeInTheDocument();
  });

  it("submits an exact custom term from release review", async () => {
    const awaiting = acquisition(ACQUISITION_STATUS.awaitingSelection);
    mocks.fetchAcquisition.mockResolvedValue(awaiting);
    mocks.reSearchAcquisition.mockResolvedValue(acquisition(ACQUISITION_STATUS.searching));
    const view = render(AcquisitionPanel, {
      acquisitionId: "acquisition-1",
      detail: awaiting,
    });

    const input = await view.findByRole("searchbox", { name: "Custom release search term" });
    await fireEvent.input(input, { target: { value: "director cut remux" } });
    await fireEvent.click(view.getByRole("button", { name: "Search term" }));

    expect(mocks.reSearchAcquisition).toHaveBeenCalledWith("acquisition-1", "director cut remux");
  });

  it("keeps a queue failure visible after refreshing the durable server state", async () => {
    const cancelled = acquisition(ACQUISITION_STATUS.cancelled);
    cancelled.candidates = [candidate()];
    mocks.fetchAcquisition.mockResolvedValue(cancelled);
    mocks.queueAcquisitionCandidate.mockRejectedValue(
      new Error("SABnzbd could not be reached at localhost:8090"),
    );

    const view = render(AcquisitionPanel, {
      acquisitionId: "acquisition-1",
      detail: cancelled,
    });

    await waitFor(() => expect(mocks.fetchAcquisition).toHaveBeenCalledOnce());
    await fireEvent.click(view.getAllByRole("button", { name: "Download" })[0]);

    expect(await view.findByRole("alert")).toHaveTextContent(
      "SABnzbd could not be reached at localhost:8090",
    );
    await waitFor(() => expect(mocks.fetchAcquisition).toHaveBeenCalledTimes(2));
    expect(view.getByRole("alert")).toHaveTextContent(
      "SABnzbd could not be reached at localhost:8090",
    );
  });

});

function acquisition(
  status: AcquisitionDetail["summary"]["status"],
  hasResumableImport = false,
): AcquisitionDetail {
  return {
    summary: {
      id: "acquisition-1",
      status,
      statusMessage: null,
      title: "Season 1",
      author: null,
      series: "Bluey",
      year: 2018,
      posterUrl: null,
      progress: status === ACQUISITION_STATUS.imported ? 1 : 0.9,
      createdAt: "2026-07-09T00:00:00Z",
      updatedAt: "2026-07-09T00:00:00Z",
      kind: ENTITY_KIND.videoSeason,
      entityId: "season-1",
      hasResumableImport,
    },
    candidates: [],
  };
}

function candidate(): ReleaseCandidateView {
  return {
    id: "release-1",
    indexerName: "Prowlarr",
    title: "Avatar: The Last Airbender",
    sizeBytes: 2_500_000_000,
    seeders: 4,
    peers: 2,
    protocol: DOWNLOAD_PROTOCOL.usenet,
    accepted: true,
    score: 100,
    rejections: [],
    infoUrl: null,
    publishedAt: null,
  };
}
