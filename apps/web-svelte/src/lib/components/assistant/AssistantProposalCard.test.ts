import { fireEvent, render, screen } from "@testing-library/svelte";
import { expect, it, vi } from "vitest";
import { ASSISTANT_ACTION_KIND, ASSISTANT_PROPOSAL_STATUS, SETTING_KEYS } from "$lib/api/generated/codes";
import type { AssistantProposalView } from "$lib/api/generated/model";
import AssistantProposalCard from "./AssistantProposalCard.svelte";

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
