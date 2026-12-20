import { fireEvent, render, screen } from "@testing-library/svelte";
import { expect, it, vi } from "vitest";
import type { AssistantSeriesReport } from "$lib/assistant/assistant-messages";
import AssistantSeriesCheck from "./AssistantSeriesCheck.svelte";

it("keeps excluded episodes visible and drafts only eligible codes without copying catalog text", async () => {
  const onfollowup = vi.fn();
  const report: AssistantSeriesReport = {
    scope: { seriesId: "series", seasonNumber: 2 }, title: "Untrusted title", total: 9, attached: 2, checkedActivity: true,
    findings: Array.from({ length: 7 }, (_, index) => ({
      id: String(index), title: "Catalog text", season: 2, episode: index + 1,
      attached: false, eligible: index === 6, notes: [index === 6 ? "Ready to request" : "Monitor paused"],
    })),
  };
  render(AssistantSeriesCheck, { props: { report, onfollowup } });
  expect(screen.getAllByText(/Monitor paused/)).toHaveLength(6);
  expect(screen.queryByText("S02E07")).toBeNull();
  await fireEvent.click(screen.getByRole("button", { name: /Show 1 more/ }));
  expect(screen.getByText("S02E07")).toBeVisible();
  expect(onfollowup).not.toHaveBeenCalled();
  await fireEvent.click(screen.getByRole("button", { name: "Draft a request for 1 episode" }));
  const draft = onfollowup.mock.calls[0][0];
  expect(draft).toContain("S02E07");
  expect(draft).not.toMatch(/S02E0[1-6]|Untrusted|Catalog/);
});

it("does not offer a request or suggest activity was checked for a catalog-only report", () => {
  render(AssistantSeriesCheck, { props: {
    report: { scope: { seriesId: "series" }, title: "Series", total: 1, attached: 1, findings: [], checkedActivity: false },
    onfollowup: vi.fn(),
  } });
  expect(screen.getByText(/Download activity not checked/)).toBeVisible();
  expect(screen.queryByRole("button")).toBeNull();
});
