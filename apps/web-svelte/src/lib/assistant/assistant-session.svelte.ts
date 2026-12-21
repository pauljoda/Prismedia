import { AssistantUploads } from "./assistant-uploads.svelte";
import type { AssistantAttachment } from "$lib/api/generated/model";
import { modelKey } from "$lib/components/settings/assistant/assistant-models";
import { AssistantArtworkCache } from "./assistant-artwork.svelte";
import { Chat } from "@ai-sdk/svelte";
import { DefaultChatTransport } from "ai";
import { browser } from "$app/env";
import { invalidateAll } from "$app/navigation";
import {
  cancelAssistantRun,
  decideAssistantProposal,
  undoAssistantProposal,
  deleteAssistantConversation,
  getAssistantConversation,
  getAssistantStatus,
  getRetryAssistantMessageUrl,
  getSendAssistantMessageUrl,
  getStreamAssistantRunUrl,
  listAssistantChatModels,
  listAssistantConversations,
  renameAssistantConversation,
} from "$lib/api/generated/prismedia";
import type {
  AssistantChatModelOption,
  AssistantChatModelsView,
  AssistantContextRef,
  AssistantConversationDetail,
  AssistantConversationSummary,
  AssistantModelChoice,
  AssistantProposalView,
  AssistantStatus,
  RetryAssistantMessageRequest,
  SendAssistantMessageRequest,
} from "$lib/api/generated/model";
import { apiPath } from "$lib/api/orval-fetch";
import { unwrapGenerated } from "$lib/api/generated-response";
import { createContext } from "$lib/utils/context";
import type { AssistantContextStore } from "./assistant-context.svelte";
import { isRunActive, type AssistantMessage } from "./assistant-messages";
import { ASSISTANT_PROPOSAL_STATUS } from "$lib/api/generated/codes";

const OPEN_KEY = "prismedia-assistant-open";
const WIDTH_KEY = "prismedia-assistant-width";
/** Side panel width limits, in pixels. */
export const PANEL_WIDTH = { min: 340, default: 416, max: 960 } as const;
/** Per-tab memory of the active conversation, so a reload returns to it. */
const CONVERSATION_KEY = "prismedia-assistant-conversation";

/** Per-send options frozen at the moment a message is sent. */
interface SendBody {
  attachments?: AssistantAttachment[];
  extended?: boolean;
  context: AssistantContextRef | null;
  showNsfw: boolean;
  model: AssistantModelChoice | null;
  /** Answer the last message again instead of adding one; `text` replaces it when editing. */
  retry?: { text: string | null };
}

/**
 * One signed-in user's assistant: the open panel, the active conversation and its live stream.
 * It lives in the root layout, so a reply keeps streaming while the user moves around the app.
 * Runs execute on the server; stopping the stream here also asks the server to cancel the run.
 */
export class AssistantSession {
  readonly uploads = new AssistantUploads();
  /** Conversation to reopen after a reload, until the chat view first mounts. */
  private restoreId: string | null = null;

  /** Whether the desktop side panel is open. */
  open = $state(false);
  /** Side panel width in pixels. */
  width = $state<number>(PANEL_WIDTH.default);
  /** Where "Back to panel" returns from the full-page view. */
  returnTo = $state<string | null>(null);
  /** Models offered in chat, default first. */
  models = $state.raw<AssistantChatModelsView | null>(null);
  /** The model chosen for the next message, or null for the default. */
  choice = $state.raw<AssistantModelChoice | null>(null);
  /** The conversation's title, when one is open. */
  title = $state<string | null>(null);
  /** Whether the next message carries the on-screen Entity as context. */
  get includeContext() { return this.context.includePage; }
  /** Artwork for Entities that replies mention. */
  readonly artwork: AssistantArtworkCache;
  /** Invalidates task summaries after a local decision or conversation deletion. */
  taskRevision = $state(0);
  privacyRevision = $state(0);
  private opening = 0;
  get visibility() { return { showNsfw: this.showNsfw() }; }
  status = $state.raw<AssistantStatus | null>(null);
  conversations = $state.raw<AssistantConversationSummary[]>([]);
  chat = $state.raw<Chat<AssistantMessage>>(undefined!);
  loadError = $state<string | null>(null);

  private storedConversationId = $state<string | null>(null);
  private resumeRunId: string | null = null;

  constructor(
    readonly context: AssistantContextStore,
    private readonly showNsfw: () => boolean,
  ) {
    this.artwork = new AssistantArtworkCache(() => !this.showNsfw());
    this.chat = this.createChat([]);
    if (browser) {
      this.open = window.localStorage.getItem(OPEN_KEY) === "1";
      const width = Number(window.localStorage.getItem(WIDTH_KEY));
      if (width >= PANEL_WIDTH.min && width <= PANEL_WIDTH.max) this.width = width;
      this.restoreId = window.sessionStorage.getItem(CONVERSATION_KEY);
    }
  }

  /** Reopens the conversation this tab was showing before a reload, once. */
  async restore() {
    const id = this.restoreId;
    this.restoreId = null;
    if (id && this.chat.messages.length === 0) await this.openConversation(id);
  }

  /** The server conversation this chat belongs to, once the first reply has started. */
  get conversationId(): string | null {
    if (this.storedConversationId) return this.storedConversationId;
    for (const message of this.chat.messages) {
      if (message.metadata?.conversationId) return message.metadata.conversationId;
    }
    return null;
  }

  /** The open conversation's title, once it has one. */
  get heading(): string | null {
    const id = this.conversationId;
    return this.title ?? (id ? this.conversations.find((item) => item.id === id)?.title ?? null : null);
  }

  /** The run behind the newest reply. */
  get activeRunId(): string | null {
    return this.chat.lastMessage?.role === "assistant" ? this.chat.lastMessage.metadata?.runId ?? null : null;
  }

  get busy(): boolean {
    return this.chat.status === "submitted" || this.chat.status === "streaming";
  }

  setOpen(open: boolean) {
    this.open = open;
    if (browser) window.localStorage.setItem(OPEN_KEY, open ? "1" : "0");
  }

  toggle() {
    this.setOpen(!this.open);
  }

  setWidth(width: number) {
    this.width = Math.round(Math.min(PANEL_WIDTH.max, Math.max(PANEL_WIDTH.min, width)));
    if (browser) window.localStorage.setItem(WIDTH_KEY, String(this.width));
  }

  /** The option the next message will use: the chosen one, else the default. */
  get selectedModel(): AssistantChatModelOption | null {
    const options = this.models?.options ?? [];
    if (this.choice) return options.find((option) => modelKey(option) === modelKey(this.choice!)) ?? null;
    return options.find((option) => option.isDefault) ?? null;
  }

  /** Reasoning effort the next message will use, or null for the model default. */
  get selectedEffort(): string | null {
    if (this.choice) return this.choice.reasoningEffort ?? (this.selectedModel?.isDefault ? this.models?.defaultReasoningEffort ?? null : null);
    return this.models?.defaultReasoningEffort ?? null;
  }

  /** Chooses the model (and effort) for this conversation's next messages. */
  choose(option: AssistantChatModelOption, reasoningEffort: string | null) {
    if (!this.selectedModel || modelKey(option) !== modelKey(this.selectedModel)) {
      for (const item of this.uploads.items) item.sharingWith = "";
    }
    const effort = reasoningEffort && option.reasoningEfforts.includes(reasoningEffort) ? reasoningEffort : null;
    // An omitted choice keeps the last saved model. Send an explicit selection even when returning to the default.
    this.choice = { providerId: option.providerId, model: option.model, reasoningEffort: effort };
  }

  async refreshModels() {
    try {
      this.models = unwrapGenerated<AssistantChatModelsView>(await listAssistantChatModels({ includeCatalog: true }), "Couldn’t load models.");
    } catch {
      this.models = null;
    }
  }

  /** Reads whether a model is configured and how much dialogue is searchable. */
  async refreshStatus() {
    try {
      this.status = unwrapGenerated<AssistantStatus>(await getAssistantStatus(), "Couldn’t read assistant status.");
    } catch {
      this.status = null;
    }
  }

  async refreshConversations() {
    const revision = this.privacyRevision;
    try {
      const conversations = unwrapGenerated<AssistantConversationSummary[]>(
        await listAssistantConversations(this.visibility), "Couldn’t load conversations.",
      );
      if (revision === this.privacyRevision) this.conversations = conversations;
    } catch {
      if (revision === this.privacyRevision) this.conversations = [];
    }
  }

  async send(text: string, extended = false) {
    if (this.uploads.blocked) return;
    const selected = this.selectedModel;
    if (this.uploads.items.length && !selected) return;
    const attachments = this.uploads.take(selected);
    const body: SendBody = {
      attachments,
      extended,
      context: this.context.take(),
      showNsfw: this.showNsfw(),
      // Pin the model that was visible when the user agreed to share the attachment.
      model: attachments.length && selected && !this.choice
        ? { providerId: selected.providerId, model: selected.model, reasoningEffort: null }
        : this.choice,
    };
    this.loadError = null;
    await this.chat.sendMessage({ text }, { body });
    void this.refreshConversations();
  }

  /** Answers the last message again, with the currently chosen model. */
  async regenerate() {
    if (this.busy || !this.conversationId) return;
    this.loadError = null;
    const body: SendBody = { context: null, showNsfw: this.showNsfw(), model: this.choice, retry: { text: null } };
    await this.chat.regenerate({ body });
  }

  /** Replaces the last message's text and answers it again. */
  async editLast(text: string) {
    if (this.busy || !this.conversationId) return;
    const messages = this.chat.messages;
    const index = messages.findLastIndex((message) => message.role === "user");
    if (index === -1) return;
    this.loadError = null;
    this.chat.messages = messages.slice(0, index);
    const body: SendBody = { context: null, showNsfw: this.showNsfw(), model: this.choice, retry: { text } };
    await this.chat.sendMessage({ text }, { body });
  }

  /**
   * Approves or declines a proposal from a reply. Approval applies the change on the server as
   * this person; the page behind the chat reloads its data so the change shows there too.
   */
  async decide(id: string, approve: boolean): Promise<AssistantProposalView> {
    const decided = unwrapGenerated<AssistantProposalView>(
      await decideAssistantProposal(id, { approve }, this.visibility),
      approve ? "Couldn’t apply this." : "Couldn’t decline this.",
    );
    if (decided.status === ASSISTANT_PROPOSAL_STATUS.applied) void invalidateAll();
    this.taskRevision++;
    return decided;
  }

  /** Reverses an applied change, restoring what it replaced; the page behind the chat reloads. */
  async undo(id: string): Promise<AssistantProposalView> {
    const undone = unwrapGenerated<AssistantProposalView>(await undoAssistantProposal(id, this.visibility), "Couldn’t undo this.");
    if (undone.status === ASSISTANT_PROPOSAL_STATUS.undone) void invalidateAll();
    return undone;
  }

  async rename(id: string, title: string) {
    const response = await renameAssistantConversation(id, { title });
    if (response.status !== 204) throw new Error("Couldn’t rename the conversation.");
    if (this.conversationId === id) this.title = title;
    await this.refreshConversations();
  }

  /** Stops the reply here and on the server. Partial output is kept. */
  async stop() {
    const runId = this.activeRunId;
    if (!runId) {
      await this.chat.stop();
      return;
    }
    // Keep listening for the final usage and stop event, even for partial replies.
    try {
      unwrapGenerated(await cancelAssistantRun(runId), "Couldn’t stop the task.", [204]);
    } catch {
      this.loadError = "Couldn’t stop the task. Check Tasks for its latest status.";
    }
  }

  /** Starts an empty conversation without deleting the current one. */
  startNew() {
    this.opening++;
    this.context.clearSelection();
    this.uploads.clear();
    if (this.busy) void this.chat.stop();
    this.storedConversationId = null;
    this.resumeRunId = null;
    this.loadError = null;
    this.title = null;
    this.choice = null;
    this.remember(null);
    this.chat = this.createChat([]);
  }

  /** Loads a saved conversation, following its last reply if it is still running. */
  async openConversation(id: string) {
    const ticket = ++this.opening;
    if (this.busy) await this.chat.stop();
    if (ticket !== this.opening) return;
    try {
      const detail = unwrapGenerated<AssistantConversationDetail>(await getAssistantConversation(id, this.visibility), "Couldn’t open the conversation.");
      if (ticket !== this.opening) return;
      const messages = detail.messages.map((message) => ({
        id: message.id,
        role: message.role as AssistantMessage["role"],
        parts: message.parts as AssistantMessage["parts"],
        metadata: { conversationId: detail.id, runId: message.runId ?? undefined },
      })) satisfies AssistantMessage[];
      const last = detail.messages.at(-1);
      const following = last?.role === "assistant" && last.runId && isRunActive(last.runStatus) ? last.runId : null;
      if (this.storedConversationId !== detail.id) {
        this.uploads.clear();
        this.context.clearSelection();
      }
      this.storedConversationId = detail.id;
      this.title = detail.title;
      this.choice = detail.model ?? null;
      this.resumeRunId = following;
      this.remember(detail.id);
      // A running reply is rebuilt from its event log, so its partial copy is left out.
      this.chat = this.createChat(following ? messages.slice(0, -1) : messages, detail.id);
      this.loadError = null;
      if (following) void this.chat.resumeStream();
    } catch (error) {
      if (ticket !== this.opening) return;
      this.remember(null);
      this.loadError = error instanceof Error ? error.message : "Couldn’t open the conversation.";
    }
  }

  async deleteConversation(id: string) {
    await deleteAssistantConversation(id);
    this.taskRevision++;
    if (this.conversationId === id) this.startNew();
    await this.refreshConversations();
  }

  /** Forgets everything private, for account or adult-content visibility changes. */
  reset() {
    this.privacyRevision++;
    this.context.entity = null;
    this.context.clearCarried();
    this.restoreId = null;
    this.startNew();
    this.conversations = [];
    this.status = null;
    this.models = null;
    this.artwork.clear();
  }

  private remember(id: string | null | undefined) {
    if (!browser) return;
    if (id) window.sessionStorage.setItem(CONVERSATION_KEY, id);
    else window.sessionStorage.removeItem(CONVERSATION_KEY);
  }

  private createChat(messages: AssistantMessage[], id?: string) {
    const revision = this.privacyRevision;
    return new Chat<AssistantMessage>({
      id,
      messages,
      transport: new DefaultChatTransport<AssistantMessage>({
        api: apiPath(getSendAssistantMessageUrl()),
        credentials: "same-origin",
        prepareSendMessagesRequest: ({ messages: sent, body, trigger }) => {
          const options = body as Partial<SendBody> | undefined;
          const conversationId = this.conversationId;
          if ((trigger === "regenerate-message" || options?.retry) && conversationId) {
            return {
              api: apiPath(getRetryAssistantMessageUrl(conversationId)),
              body: {
                text: options?.retry?.text ?? null,
                model: options?.model ?? null,
                showNsfw: options?.showNsfw ?? false,
              } satisfies RetryAssistantMessageRequest,
            };
          }
          const last = sent.at(-1);
          const text = last?.parts.flatMap((part) => (part.type === "text" ? [part.text] : [])).join("\n") ?? "";
          return {
            body: {
              conversationId,
              text,
              extended: options?.extended ?? false,
              ...(options?.attachments?.length ? { attachments: options.attachments } : {}),
              context: options?.context ?? null,
              showNsfw: options?.showNsfw ?? false,
              model: options?.model ?? null,
            } satisfies SendAssistantMessageRequest,
          };
        },
        prepareReconnectToStreamRequest: () => {
          const runId = this.resumeRunId;
          this.resumeRunId = null;
          return { api: runId ? apiPath(getStreamAssistantRunUrl(runId, this.visibility)) : apiPath("/api/assistant/runs/none/stream") };
        },
      }),
      onData: () => {
        if (revision !== this.privacyRevision) return;
        if (!this.storedConversationId && this.conversationId) this.remember(this.conversationId);
      },
      onError: (error) => {
        if (revision !== this.privacyRevision) return;
        this.loadError = error.message || "The assistant stopped.";
      },
    });
  }
}

const ctx = createContext<AssistantSession>("AssistantSession");

export function provideAssistantSession(context: AssistantContextStore, showNsfw: () => boolean) {
  return ctx.provide(new AssistantSession(context, showNsfw));
}

export const useAssistantSession = ctx.use;
