import { render, screen, fireEvent } from "@testing-library/svelte";
import { Ai } from "@prismedia/ui-svelte";
import { ASSISTANT_MODEL_CAPABILITY } from "$lib/api/generated/codes";
import AssistantAttachmentTray from "$lib/components/assistant/AssistantAttachmentTray.svelte";
import { expect, it, vi } from "vitest";
import { AssistantUploads } from "./assistant-uploads.svelte";
import { modelKey } from "$lib/components/settings/assistant/assistant-models";
import type { AssistantChatModelOption } from "$lib/api/generated/model";

const api = vi.hoisted(() => ({
  startAssistantUpload: vi.fn(async () => ({ status: 200, data: { id: "upload" } })),
  appendAssistantUpload: vi.fn(async (_id: string, blob: Blob, params: { offset: number }) =>
    ({ status: 200, data: { received: params.offset + blob.size } })),
  discardAssistantUpload: vi.fn(async () => ({ status: 204 })),
}));
vi.mock("$lib/api/generated/prismedia", () => api);

it("leaves text paste alone, resumes from the last chunk and never follows a different model with file contents", async () => {
  const uploads = new AssistantUploads();
  const preventDefault = vi.fn();
  uploads.paste({ clipboardData: { files: [] }, preventDefault } as unknown as ClipboardEvent);
  expect(preventDefault).not.toHaveBeenCalled();
  const model = { providerId: "a", model: "first", allowsAttachments: true } as AssistantChatModelOption;
  const size = 8 * 1024 * 1024;
  const file = new File([new Uint8Array(size + 3)], "transcript.txt");
  api.appendAssistantUpload.mockResolvedValueOnce({ status: 200, data: { received: size } }).mockRejectedValueOnce(new Error());
  uploads.paste({ clipboardData: { files: [file] }, preventDefault } as unknown as ClipboardEvent);
  expect(preventDefault).toHaveBeenCalledOnce();
  const [draft] = uploads.items;
  await vi.waitFor(() => expect(draft.error).toBeTruthy());
  expect(uploads.blocked).toBe(true);
  await draft.transfer();
  expect(draft.ready).toBe(true);
  expect(api.appendAssistantUpload.mock.calls.map(call => call[2].offset)).toEqual([0, size, size]);
  draft.sharingWith = modelKey(model);
  expect(uploads.take({ ...model, providerId: "b" })).toEqual([{ id: "upload", shareContent: false }]);
  expect(api.discardAssistantUpload).not.toHaveBeenCalled();
  uploads.add([file]);
  await vi.waitFor(() => expect(uploads.blocked).toBe(false));
  uploads.clear();
  expect(api.discardAssistantUpload).toHaveBeenCalledWith("upload");
});

it("pastes a screenshot into the prompt, blocks early sends and offers sharing only to image models", async () => {
  const uploads = new AssistantUploads();
  const submit = vi.fn();
  const prompt = render(Ai.PromptInput, {
    onpaste: (event: ClipboardEvent) => uploads.paste(event),
    onsubmit: submit, allowEmpty: true, blockSend: true,
  });
  const model = {
    providerId: "local", providerName: "Home", model: "chat", allowsAttachments: true,
    capabilitiesKnown: true, capabilities: [ASSISTANT_MODEL_CAPABILITY.tools],
  } as AssistantChatModelOption;
  const tray = render(AssistantAttachmentTray, { uploads, model, admin: true });
  const input = screen.getByRole("textbox");
  const file = new File(["pixels"], "screenshot.png", { type: "image/png" });
  await fireEvent.paste(input, { clipboardData: { files: [file] } });
  await fireEvent.keyDown(input, { key: "Enter" });
  expect(submit).not.toHaveBeenCalled();
  expect(await screen.findByText("screenshot.png")).toBeTruthy();
  expect(screen.queryByRole("checkbox")).toBeNull();
  const vision = { ...model, capabilities: [...model.capabilities, ASSISTANT_MODEL_CAPABILITY.imageInput] };
  await tray.rerender({ model: vision });
  expect(await screen.findByText(/Name and size only/)).toBeTruthy();
  await fireEvent.click(screen.getByRole("checkbox", { name: /Share resized image/ }));
  expect(await screen.findByText(/Sharing with Home/)).toBeTruthy();
  await prompt.rerender({ blockSend: uploads.blocked });
  await fireEvent.keyDown(input, { key: "Enter" });
  expect(submit).toHaveBeenCalledOnce();
  expect(uploads.take(vision)).toEqual([{ id: "upload", shareContent: true }]);
});
