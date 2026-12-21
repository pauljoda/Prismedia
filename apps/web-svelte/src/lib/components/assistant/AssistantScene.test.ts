import { fireEvent, render, screen } from "@testing-library/svelte";
import { expect, it, vi } from "vitest";
import AssistantScene from "./AssistantScene.svelte";

const api = vi.hoisted(() => ({ previewAssistantScene: vi.fn(), inspectAssistantScene: vi.fn() }));
vi.mock("$lib/api/generated/prismedia", () => api);
vi.mock("$lib/nsfw/store.svelte", () => ({ useNsfw: () => ({ mode: "off" }) }));

it("requires a fresh destination preview after cancellation and plays from the inspected frame", async () => {
  const consent = { providerId: "one", providerName: "Living room", model: "Vision", sourceStamp: "v1", usesPlan: true };
  api.previewAssistantScene.mockResolvedValue({ status: 200, data: consent });
  api.inspectAssistantScene.mockResolvedValue({ status: 200, data: [
    { seconds: 65, title: null, details: ["lighthouse"], credits: [], uncertain: true },
  ] });
  const play = vi.fn();
  render(AssistantScene, { id: "episode", seconds: 60, play });
  const click = async (name: string | RegExp) => fireEvent.click(await screen.findByRole("button", { name }));
  await click("Inspect scene");
  expect(await screen.findByText("Living room · Vision")).toBeTruthy();
  await click("Cancel");
  expect(api.inspectAssistantScene).not.toHaveBeenCalled();
  await click("Inspect scene");
  await click("Send frames");
  expect(api.previewAssistantScene).toHaveBeenCalledTimes(2);
  expect(api.inspectAssistantScene).toHaveBeenCalledWith("episode", { consent, seconds: 60, showNsfw: false }, expect.anything());
  expect(await screen.findByText(/Uncertain · lighthouse/)).toBeTruthy();
  await click(/1:05/);
  expect(play).toHaveBeenCalledWith(65);
});
