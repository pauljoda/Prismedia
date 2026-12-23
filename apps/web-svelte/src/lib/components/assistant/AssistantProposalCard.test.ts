import { fireEvent, render, screen } from "@testing-library/svelte";
import { expect, it, vi } from "vitest";
import { ASSISTANT_ACTION_KIND, ASSISTANT_PROPOSAL_STATUS, ENTITY_KIND, METADATA_PATCH_FIELD, REQUEST_MEDIA_KIND, SETTING_KEYS } from "$lib/api/generated/codes";
import type { AssistantProposalView } from "$lib/api/generated/model";
import { proposalProvider } from "$lib/assistant/assistant-providers";
import AssistantProposalCard from "./AssistantProposalCard.svelte";

vi.mock("$lib/assistant/assistant-session.svelte", () => ({ useAssistantSession: () => ({ artwork: { get: () => undefined } }) }));

it("shows both setting values before approval and reflects the stored undo decision", async () => {
  const proposal: AssistantProposalView = {
    id: "preview", runId: "run", action: ASSISTANT_ACTION_KIND.setSetting, summary: "Scan interval",
    status: ASSISTANT_PROPOSAL_STATUS.pending, targets: [], result: null,
    values: {
      setting: {
        key: SETTING_KEYS.scanIntervalMinutes, group: "Library Scans", description: "Minutes between automatic scans.",
        before: 60, after: 90, beforeLabel: "60", afterLabel: "90", applyHint: null,
      },
    },
  };
  const decide = vi.fn().mockResolvedValue({ ...proposal, status: ASSISTANT_PROPOSAL_STATUS.applied, canUndo: true });
  const undo = vi.fn().mockResolvedValue({ ...proposal, status: ASSISTANT_PROPOSAL_STATUS.undone });
  render(AssistantProposalCard, { props: { proposal, decide, undo } });
  expect(screen.getByText("60")).toBeVisible();
  expect(screen.getByText("90")).toBeVisible();
  expect(screen.queryByText(SETTING_KEYS.scanIntervalMinutes)).toBeNull();
  expect(decide).not.toHaveBeenCalled();
  await fireEvent.click(screen.getByRole("button", { name: "Approve" }));
  expect(decide).toHaveBeenCalledWith(proposal.id, true);
  await fireEvent.click(await screen.findByRole("button", { name: "Undo" }));
  expect(undo).toHaveBeenCalledWith(proposal.id);
  expect(await screen.findByText("Undone")).toBeVisible();
  expect(screen.queryByRole("button", { name: "Undo" })).toBeNull();
});

it("shows the old and new details and the tags a correction changes", () => {
  const proposal: AssistantProposalView = {
    id: "edit", runId: "run", action: ASSISTANT_ACTION_KIND.editDetails, summary: "Correct the details of “Coper Sky”",
    status: ASSISTANT_PROPOSAL_STATUS.pending, targets: [], result: null,
    values: { details: { title: "Copper Sky", description: null, releaseDate: null, addTags: ["Adventure"], removeTags: ["Western"],
      changes: [{ field: METADATA_PATCH_FIELD.title, before: "Coper Sky", after: "Copper Sky" }] } },
  };
  render(AssistantProposalCard, { props: { proposal, decide: vi.fn() } });
  for (const text of ["Title", "Coper Sky", "Copper Sky", "Adventure", "Western"]) expect(screen.getByText(text)).toBeVisible();
  expect(screen.getByLabelText("Remove").parentElement).toHaveTextContent("Western");
});

it("warns before requesting episodes and does not present an in-flight approval as completed", async () => {
  const proposal: AssistantProposalView = {
    id: "request", runId: "run", action: ASSISTANT_ACTION_KIND.request, summary: "Request S01E03",
    status: ASSISTANT_PROPOSAL_STATUS.pending, targets: [], result: null,
    values: { series: { seriesId: "series", seasonNumber: 1 } },
  };
  const decide = vi.fn().mockResolvedValue({ ...proposal, status: ASSISTANT_PROPOSAL_STATUS.applying });
  render(AssistantProposalCard, { props: { proposal, decide } });
  expect(screen.getByText(/Downloads may start automatically/)).toBeVisible();
  expect(decide).not.toHaveBeenCalled();
  await fireEvent.click(screen.getByRole("button", { name: "Approve" }));
  expect(await screen.findByText(/Completion hasn’t been confirmed/)).toBeVisible();
  expect(screen.queryByRole("button", { name: "Approve" })).toBeNull();
  expect(screen.queryByText("Done.")).toBeNull();
});

it("shows the actual subtitle weight changes on saved cards with old JSON labels", async () => {
  const before = [{ term: "English", weight: 100 }, { term: "Forced", weight: 20 }, { term: "Old", weight: -10 }];
  const after = [before[0], { term: "Forced", weight: -100 }, { term: "Signs & Songs", weight: 35 }];
  const proposal: AssistantProposalView = {
    id: "terms", runId: "run", action: ASSISTANT_ACTION_KIND.setSetting, summary: "Preferred subtitle terms",
    status: ASSISTANT_PROPOSAL_STATUS.pending, targets: [], result: null,
    values: { setting: {
      key: SETTING_KEYS.subtitlesPreferredLanguages, group: "Subtitles", description: "Prioritize matching tracks.",
      before, after, beforeLabel: JSON.stringify(before), afterLabel: JSON.stringify(after), applyHint: null,
    } },
  };
  const decide = vi.fn();
  const { container } = render(AssistantProposalCard, { proposal, decide });
  expect(container.textContent).not.toContain('"weight"');
  expect(screen.getByRole("row", { name: "Forced +20 -100" })).toBeVisible();
  expect(screen.getByRole("row", { name: "Signs & Songs None +35" })).toBeVisible();
  expect(screen.getByRole("row", { name: "Old -10 Removed" })).toBeVisible();
  expect(screen.queryByText("English")).toBeNull();
  await fireEvent.click(screen.getByRole("button", { name: "Show 1 unchanged" }));
  expect(screen.getByRole("row", { name: "English +100 +100" })).toBeVisible();
  expect(decide).not.toHaveBeenCalled();
});

it("shows the provider's logo and record, then links to the title once approval creates it", async () => {
  const proposal: AssistantProposalView = {
    id: "album", runId: "run", action: ASSISTANT_ACTION_KIND.request, summary: "Request “Rainlight” by The Paper Lanterns",
    status: ASSISTANT_PROPOSAL_STATUS.pending, targets: [], result: null,
    values: { provider: { title: {
      request: { kind: REQUEST_MEDIA_KIND.album, pluginId: "musicbrainz", namespace: "musicbrainzrelease", value: "a/b" },
      providerName: "MusicBrainz", title: "Rainlight", creator: "The Paper Lanterns", year: 2019, overview: null, imageUrl: "/cover.jpg",
    } } },
  };
  const decide = vi.fn().mockResolvedValue({
    ...proposal, status: ASSISTANT_PROPOSAL_STATUS.applied, result: "Requested. Check Downloads for progress.",
    targets: [{ entityId: "new-album", kind: ENTITY_KIND.audioLibrary, title: "Rainlight", detail: null }],
  });
  const { container } = render(AssistantProposalCard, { proposal, decide });
  expect(container.querySelector('img[src="/api/plugins/musicbrainz/icon"]')).not.toBeNull();
  expect(screen.getByText("Album · The Paper Lanterns · 2019")).toBeVisible();
  expect(screen.getByRole("link", { name: "Choose options" }))
    .toHaveAttribute("href", "/request/album/a%2Fb?plugin=musicbrainz&namespace=musicbrainzrelease");
  await fireEvent.click(screen.getByRole("button", { name: "Approve" }));
  expect(await screen.findByText("Requested. Check Downloads for progress.")).toBeVisible();
  expect(screen.getByRole("link", { name: "Rainlight" }).getAttribute("href")).toContain("new-album");
});

it("uses the provider's logo on app changes that name a plugin, including older cards", () => {
  const card = (path: string, body: { pluginId?: string; name?: string } | null): AssistantProposalView => ({
    id: path, runId: "run", action: ASSISTANT_ACTION_KIND.appCommand, summary: "Change", status: ASSISTANT_PROPOSAL_STATUS.applied,
    targets: [], result: "Done.", values: { command: { actionId: "Any", method: "POST", path, actionSummary: "Change", body } },
  });
  expect(proposalProvider(card("/api/requests/review", { pluginId: "musicbrainz" }))?.id).toBe("musicbrainz");
  expect(proposalProvider(card("/api/plugins/tmdb/auth", null))?.id).toBe("tmdb");
  expect(proposalProvider(card("/api/collections", { name: "x" }))).toBeNull();
});
