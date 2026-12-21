import { fireEvent, render, screen, waitFor } from "@testing-library/svelte";
import { expect, it, vi } from "vitest";
import { ASSISTANT_RUN_STATUS as Status, ASSISTANT_TOOL_KIND } from "$lib/api/generated/codes";
import { listAssistantTasks, pauseAssistantRun, resumeAssistantRun } from "$lib/api/generated/prismedia";
import type { AssistantTaskView } from "$lib/api/generated/model";
import AssistantTasks from "./AssistantTasks.svelte";

const session = vi.hoisted(() => ({
  visibility: { showNsfw: false }, conversationId: "current", activeRunId: "other", busy: false, chat: { messages: [] }, openConversation: vi.fn(),
}));
vi.mock("$lib/assistant/assistant-session.svelte", () => ({ useAssistantSession: () => session }));
vi.mock("$lib/api/generated/prismedia", () => ({
  listAssistantTasks: vi.fn(), pauseAssistantRun: vi.fn(), resumeAssistantRun: vi.fn(), cancelAssistantRun: vi.fn(),
}));

it("follows a background task across mounts and resumes it without switching the current chat", async () => {
  const at = new Date().toISOString();
  const task: AssistantTaskView = {
    runId: "job", conversationId: "background", title: "Investigation", prompt: "Check the first season",
    status: Status.running, pendingApprovals: 1, modelCalls: 2, maxModelCalls: 32, maxToolCalls: 64, maxMinutes: 20,
    maxTokens: 500000, createdAt: at, completedAt: null,
    steps: [{ tool: ASSISTANT_TOOL_KIND.investigateSeries, startedAt: at, finishedAt: at, failed: false }],
  };
  vi.mocked(listAssistantTasks).mockImplementation(async () => ({ status: 200, data: [{ ...task }], headers: new Headers() }));
  vi.mocked(pauseAssistantRun).mockImplementation(async () => {
    task.status = Status.paused;
    return { status: 204, data: undefined, headers: new Headers() };
  });
  vi.mocked(resumeAssistantRun).mockResolvedValue({ status: 204, data: undefined, headers: new Headers() });
  const first = render(AssistantTasks);
  await fireEvent.click(await screen.findByRole("button", { name: /Tasks 1 active/ }));
  expect(await screen.findByText("Checked series coverage")).toBeVisible();
  await fireEvent.click(screen.getByRole("button", { name: "Pause" }));
  await screen.findByText("Paused");
  expect(pauseAssistantRun).toHaveBeenCalledWith("job");
  first.unmount();
  render(AssistantTasks);
  await fireEvent.click(await screen.findByRole("button", { name: "Resume" }));
  await waitFor(() => expect(resumeAssistantRun).toHaveBeenCalledWith("job", { showNsfw: false }));
  expect(session.openConversation).not.toHaveBeenCalled();
  await fireEvent.click(screen.getByRole("button", { name: "Review in chat" }));
  expect(session.openConversation).toHaveBeenCalledWith("background");
});
