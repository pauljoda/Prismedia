import { fireEvent, render, screen } from "@testing-library/svelte";
import { expect, it, vi } from "vitest";
import { ASSISTANT_ACTIVITY_SOURCE, ASSISTANT_RUN_STATUS, ASSISTANT_TOOL_KIND, ENTITY_KIND } from "$lib/api/generated/codes";
import { namedEntities, type AssistantMessage, type AssistantPart } from "$lib/assistant/assistant-messages";
import AssistantReply from "./AssistantReply.svelte";

vi.mock("$lib/assistant/assistant-session.svelte", () => ({
  useAssistantSession: () => ({ visibility: { showNsfw: false }, artwork: { get: () => null } }),
}));
vi.mock("$lib/stores/session.svelte", () => ({ useSession: () => ({}) }));

const show = { id: "ad000000-1111-2222-3333-444444444444", kind: ENTITY_KIND.videoSeries, title: "Night Watch", childCount: 8 };
const other = { ...show, id: "ad000000-1111-2222-3333-555555555555", title: "Unrelated series" };
function step(tool: string, output: unknown, input: unknown = {}): AssistantPart {
  return { type: `tool-${tool}`, toolCallId: tool, state: "output-available", input, output };
}

it("keeps exploratory results out of chat during streaming and shows only the linked title once", async () => {
  const parts = [
    step(ASSISTANT_TOOL_KIND.findTitles, [show, other]),
    step(ASSISTANT_TOOL_KIND.getEntity, show),
    step(ASSISTANT_TOOL_KIND.listChildren, [{ ...other, kind: ENTITY_KIND.videoSeason, title: "Season 1" }]),
    step(ASSISTANT_TOOL_KIND.readApp, { summary: "List videos" }, { query: { limit: 5 } }),
  ];
  const message: AssistantMessage = { id: "reply", role: "assistant", parts };
  const { rerender } = render(AssistantReply, { message, streaming: true, decide: vi.fn() });
  expect(screen.queryAllByRole("link")).toHaveLength(0);
  expect(screen.getAllByText("List videos")[0]).toBeVisible();
  expect(screen.queryByText(/object Object/)).toBeNull();
  const text = `Subtitles for [Night Watch](entity:${show.id}). Example: \`[text](entity:${other.id})\``;
  await rerender({ message: { ...message, parts: [...parts, { type: "text", text }] }, streaming: false });
  expect(screen.queryByText(other.title)).toBeNull();
  expect(screen.queryByText("Season 1")).toBeNull();
  expect(screen.getAllByRole("link")).toHaveLength(2);
  expect(screen.getAllByText(show.title)).toHaveLength(2);
});

it("links what an earlier reply looked up and leaves an unknown id as text", () => {
  const text = `Try [Night Watch](entity:${show.id}) or [Made up](entity:${other.id}).`;
  const message: AssistantMessage = { id: "follow-up", role: "assistant", parts: [{ type: "text", text }] };
  const earlier = namedEntities({ id: "first", role: "assistant", parts: [step(ASSISTANT_TOOL_KIND.browseLibrary, [show])] });
  render(AssistantReply, { message, earlier, streaming: false, decide: vi.fn() });
  expect(screen.getByRole("link")).toHaveTextContent("Night Watch");
  expect(screen.getByText(/Made up/)).toBeVisible();
});

it("draws activity totals only when the reply is about them", async () => {
  const period = { viewingSeconds: 7200, listeningSeconds: 0, readingSeconds: 0, top: [{ ...show, seconds: 7200 }] };
  const parts = [step(ASSISTANT_TOOL_KIND.readStats, { from: "2026-01-01", to: "2026-01-31", current: period, before: null }), step(ASSISTANT_TOOL_KIND.browseLibrary, [other])];
  const reply = (text: string): AssistantMessage => ({ id: "stats", role: "assistant", parts: [...parts, { type: "text", text }] });
  const { rerender } = render(AssistantReply, { message: reply("You watched for two hours."), streaming: false, decide: vi.fn() });
  expect(screen.getByRole("region", { name: "Activity" })).toHaveTextContent("Night Watch");
  await rerender({ message: reply(`Watch [Unrelated series](entity:${other.id}) tonight.`) });
  expect(screen.queryByRole("region", { name: "Activity" })).toBeNull();
});

it("preserves direct dialogue results when no model is configured", () => {
  const message: AssistantMessage = { id: "direct", role: "assistant", parts: [
    step(ASSISTANT_TOOL_KIND.searchMoments, { candidates: [{ ...show, entityId: show.id, evidence: [] }] }),
    { type: "data-run", data: { runId: "direct", status: ASSISTANT_RUN_STATUS.completed, modelCalls: 0 } },
  ] };
  render(AssistantReply, { message, streaming: false, decide: vi.fn() });
  expect(screen.getByText(show.title)).toBeVisible();
});

const history = vi.hoisted(() => vi.fn());
vi.mock("$lib/api/generated/prismedia", async importOriginal => ({
  ...await importOriginal<typeof import("$lib/api/generated/prismedia")>(),
  getAssistantActivityHistory: history,
}));

it("opens filterable history from a saved receipt and uses the server cutoff while paging", async () => {
  const stamp = "2026-01-03T08:00:00Z";
  const source = ASSISTANT_ACTIVITY_SOURCE.upgrades;
  const item = { source, at: stamp, title: show.title, seriesId: show.id, detail: "Replacement installed", changed: true };
  const page = { asOf: stamp, days: 30, source, changesOnly: false, offset: 0, total: 2, includesBackground: true,
    counts: [{ source, total: 2, changes: 1 }], items: [item] };
  history.mockResolvedValueOnce({ status: 200, data: page })
    .mockResolvedValueOnce({ status: 200, data: { ...page, offset: 1, items: [{ ...item, detail: "Still searching", changed: false }] } })
    .mockResolvedValueOnce({ status: 200, data: { ...page, changesOnly: true, total: 1 } });
  const message: AssistantMessage = { id: "history", role: "assistant", parts: [step(ASSISTANT_TOOL_KIND.readActivity, page)] };
  render(AssistantReply, { message, streaming: false, decide: vi.fn() });
  expect(screen.getByRole("link", { name: show.title }).getAttribute("href")).toContain(show.id);
  expect(history).not.toHaveBeenCalled();
  await fireEvent.click(screen.getByRole("button", { name: "View activity" }));
  await fireEvent.click(await screen.findByRole("button", { name: "Next" }));
  expect(await screen.findByText("Still searching")).toBeVisible();
  expect(history.mock.calls[1][0]).toMatchObject({ days: 30, source, offset: 1, showNsfw: false, asOf: stamp });
  await fireEvent.click(screen.getByRole("button", { name: "Changes (1)" }));
  expect(await screen.findByRole("button", { name: "Changes (1)" })).toHaveAttribute("aria-pressed", "true");
  expect(history.mock.calls[2][0]).toMatchObject({ offset: 0, changesOnly: true });
  expect(screen.queryByText("Still searching")).toBeNull();
});
