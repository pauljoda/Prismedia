import { appendAssistantUpload, discardAssistantUpload, startAssistantUpload } from "$lib/api/generated/prismedia";
import { unwrapGenerated } from "$lib/api/generated-response";
import { ApiError } from "$lib/api/orval-fetch";
import type { AssistantAttachment, AssistantUpload, AssistantChatModelOption } from "$lib/api/generated/model";
import { ASSISTANT_MODEL_CAPABILITY } from "$lib/api/generated/codes";
import { modelKey } from "$lib/components/settings/assistant/assistant-models";

const chunk = 8 * 1024 * 1024;
const limit = 6;

export class DraftAttachment {
  id = $state("");
  received = $state(0);
  error = $state("");
  sharingWith = $state("");
  readonly controller = new AbortController();
  readonly preview: string | null;
  readonly text: boolean;

  constructor(readonly file: File) {
    this.preview = file.size <= 20 * 1024 * 1024 && /\.(png|jpe?g|webp)$/i.test(file.name)
      ? URL.createObjectURL(file) : null;
    this.text = /\.(txt|srt|vtt|md|csv|json|log)$/i.test(file.name);
  }

  get ready() { return this.id !== "" && this.received === this.file.size && !this.error; }

  canShare(model: AssistantChatModelOption | null) {
    return !!model?.allowsAttachments && (this.text || (!!this.preview &&
      (!model.capabilitiesKnown || model.capabilities.includes(ASSISTANT_MODEL_CAPABILITY.imageInput))));
  }

  async transfer() {
    const signal = this.controller.signal;
    this.error = "";
    try {
      if (!this.id) {
        const started = unwrapGenerated<AssistantUpload>(await startAssistantUpload({ name: this.file.name, bytes: this.file.size }, { signal }), "Couldn’t start upload.");
        this.id = started.id;
        if (signal.aborted) { this.dispose(true); return; }
      }
      while (!signal.aborted && this.received < this.file.size) {
        const offset = this.received;
        const slice = this.file.slice(offset, offset + chunk);
        const updated = unwrapGenerated<AssistantUpload>(
          await appendAssistantUpload(this.id, slice, { offset }, { signal }), "Couldn’t upload this file.");
        const next = Number(updated.received);
        if (!Number.isSafeInteger(next) || next <= offset || next > this.file.size) throw new Error();
        this.received = next;
      }
    } catch (error) {
      if (!signal.aborted) this.error = error instanceof ApiError ? error.message : "Transfer interrupted.";
    }
  }

  dispose(discard: boolean) {
    this.controller.abort();
    if (this.preview) URL.revokeObjectURL(this.preview);
    if (this.id && discard) void discardAssistantUpload(this.id).catch(() => { /* The server also expires abandoned uploads. */ });
  }
}

/** Draft uploads survive panel navigation, never a change of chat or account. */
export class AssistantUploads {
  items = $state.raw<DraftAttachment[]>([]);
  problem = $state("");
  get blocked() { return this.items.some(item => !item.ready); }

  add(files: FileList | File[]) {
    this.problem = "";
    for (const file of Array.from(files)) {
      if (this.items.length >= limit) { this.problem = "Up to six files per message."; break; }
      if (!file.size) { this.problem = "Empty files can’t be attached."; continue; }
      const item = new DraftAttachment(file);
      this.items = [...this.items, item];
      void item.transfer();
    }
  }

  paste(event: ClipboardEvent) {
    const files = event.clipboardData?.files;
    if (!files?.length) return;
    event.preventDefault();
    this.add(files);
  }

  remove(item: DraftAttachment) {
    item.dispose(true);
    this.items = this.items.filter(entry => entry !== item);
    this.problem = "";
  }

  clear(discard = true) {
    this.items.forEach(item => item.dispose(discard));
    this.items = [];
    this.problem = "";
  }

  take(model: AssistantChatModelOption | null): AssistantAttachment[] {
    const items = this.items.map(item => ({ id: item.id, shareContent:
      !!model && item.canShare(model) && item.sharingWith === modelKey(model) }));
    this.clear(false);
    return items;
  }
}
