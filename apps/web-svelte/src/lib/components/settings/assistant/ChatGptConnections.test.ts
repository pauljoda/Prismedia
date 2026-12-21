// @vitest-environment-options {"url":"https://media.example.org/settings/assistant"}
import { act, fireEvent, render, screen, waitFor } from "@testing-library/svelte";
import { expect, it, vi } from "vitest";
import ChatGptConnections from "./ChatGptConnections.svelte";
import { finishChatGptConnection, listChatGptAccounts, startChatGptConnection } from "$lib/api/generated/prismedia";

vi.mock("$lib/api/generated/prismedia", () => ({
  finishChatGptConnection: vi.fn(async () => ({ status: 200, data: { providerId: "one", notice: null } })),
  listChatGptAccounts: vi.fn(async () => ({ status: 200, data: [] })),
  startChatGptConnection: vi.fn(async () => ({ status: 400, data: { message: "Test sign-in declined" } })),
}));

it("requires personal consent and leaves dialogue, automation and both kinds of images off", async () => {
  const { component } = render(ChatGptConnections, { props: { providers: [], refresh: vi.fn() } });
  await act(() => component.begin());
  const proceed = screen.getByRole("button", { name: "Continue with ChatGPT" });
  expect(proceed).toBeDisabled();
  expect(screen.queryByText(/Allow Vision/)).toBeNull();
  await fireEvent.click(screen.getByRole("checkbox", { name: /I control this local/ }));
  await fireEvent.click(proceed);
  expect(startChatGptConnection).toHaveBeenCalledWith({ providerId: null, permissions: {
    personalRuntime: true, allowAutomation: false, dialogue: false, artwork: false, attachments: false, frames: false,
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

it("keeps HTTPS settings open and accepts only the address for this attempt", async () => {
  const callback = "http://127.0.0.1:53219/auth/chatgpt/callback";
  const authorizationUrl = "https://auth.openai.com/api/accounts/authorize?" +
    new URLSearchParams({ redirect_uri: callback, state: "attempt" });
  vi.mocked(startChatGptConnection).mockResolvedValueOnce({ status: 200, data: { authorizationUrl }, headers: new Headers() });
  vi.mocked(finishChatGptConnection).mockClear();
  const { component } = render(ChatGptConnections, { props: { providers: [], refresh: vi.fn() } });
  await act(() => component.begin());
  await fireEvent.click(screen.getByRole("checkbox", { name: /I control this local/ }));
  await fireEvent.click(screen.getByRole("checkbox", { name: /Allow background work with my plan/ }));
  expect(screen.getByRole("status")).toHaveTextContent(/libraries you share/);
  await fireEvent.click(screen.getByRole("button", { name: "Continue with ChatGPT" }));
  expect(startChatGptConnection).toHaveBeenLastCalledWith(expect.objectContaining({
    permissions: expect.objectContaining({ allowAutomation: true, frames: false, artwork: false }),
  }));
  expect(await screen.findByRole("link", { name: /Open ChatGPT sign-in/ })).toHaveAttribute("href", authorizationUrl);
  const input = screen.getByLabelText("Return address");
  const finish = screen.getByRole("button", { name: "Finish sign-in" });
  await fireEvent.input(input, { target: { value: callback + "?state=old&code=one-time" } });
  expect(finish).toBeDisabled();
  expect(finishChatGptConnection).not.toHaveBeenCalled();
  const callbackUrl = callback + "?state=attempt&code=one-time&client_id=issued";
  await fireEvent.input(input, { target: { value: callbackUrl } });
  await fireEvent.click(finish);
  await waitFor(() => expect(finishChatGptConnection).toHaveBeenCalledWith({ callbackUrl }));
  expect(screen.queryByLabelText("Return address")).toBeNull();
  expect(location.href).not.toContain("one-time");
});
