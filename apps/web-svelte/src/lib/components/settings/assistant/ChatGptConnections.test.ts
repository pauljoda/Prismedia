import { fireEvent, render, screen, waitFor } from "@testing-library/svelte";
import { expect, it, vi } from "vitest";
import ChatGptConnections from "./ChatGptConnections.svelte";
import { finishChatGptConnection, listChatGptAccounts, startChatGptConnection } from "$lib/api/generated/prismedia";

vi.mock("$lib/api/generated/prismedia", () => ({
  finishChatGptConnection: vi.fn(async () => ({ status: 200, data: { providerId: "one", notice: null } })),
  listChatGptAccounts: vi.fn(async () => ({ status: 200, data: [] })),
  startChatGptConnection: vi.fn(async () => ({ status: 400, data: { message: "Test sign-in declined" } })),
}));

it("requires personal consent and leaves dialogue, automation and both kinds of images off", async () => {
  render(ChatGptConnections, { props: { providers: [], refresh: vi.fn() } });
  await fireEvent.click(await screen.findByRole("button", { name: "Continue with ChatGPT" }));
  const proceed = screen.getByRole("button", { name: "Continue with ChatGPT" });
  expect(proceed).toBeDisabled();
  expect(screen.queryByText(/Allow Vision/)).toBeNull();
  await fireEvent.click(screen.getByRole("checkbox", { name: /I control this local/ }));
  await fireEvent.click(proceed);
  expect(startChatGptConnection).toHaveBeenCalledWith({ providerId: null, permissions: {
    personalRuntime: true, allowAutomation: false, dialogue: false, artwork: false, frames: false,
  } });
  expect(await screen.findByRole("alert")).toHaveTextContent("Test sign-in declined");
});

it("finishes the returned receipt and reloads the owner’s saved accounts", async () => {
  const refresh = vi.fn(async () => {});
  const prior = location.href;
  try {
    history.replaceState(null, "", "/settings/assistant#chatgpt=fixture");
    render(ChatGptConnections, { props: { providers: [], refresh } });
    await waitFor(() => expect(finishChatGptConnection).toHaveBeenCalledWith({ receipt: "fixture" }));
    expect(refresh).toHaveBeenCalledOnce();
    expect(listChatGptAccounts).toHaveBeenCalledOnce();
  } finally { history.replaceState(null, "", prior); }
});
