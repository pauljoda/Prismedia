import { Chat } from "@ai-sdk/svelte";
import { DefaultChatTransport } from "ai";
import { browser } from "$app/env";
import {
  cancelAssistantRun,
  deleteAssistantConversation,
  getAssistantConversation,
  getAssistantStatus,
  getSendAssistantMessageUrl,
  getStreamAssistantRunUrl,
  listAssistantConversations,
} from "$lib/api/generated/prismedia";
import type {
  AssistantContextRef,
  AssistantConversationDetail,
  AssistantConversationSummary,
  AssistantStatus,
  SendAssistantMessageRequest,
} from "$lib/api/generated/model";
import { apiPath } from "$lib/api/orval-fetch";
import { unwrapGenerated } from "$lib/api/generated-response";
import { createContext } from "$lib/utils/context";
import type { AssistantContextEntity, AssistantContextStore } from "./assistant-context.svelte";
import { isRunActive, type AssistantMessage } from "./assistant-messages";

const OPEN_KEY = "prismedia-assistant-open";
/** Per-tab memory of the active conversation, so a reload returns to it. */
const CONVERSATION_KEY = "prismedia-assistant-conversation";

/** Per-send options frozen at the moment a message is sent. */
interface SendBody {
  context: AssistantContextRef | null;
  showNsfw: boolean;
}

/**
 * One signed-in user's assistant: the open panel, the active conversation and its live stream.
 * It lives in the root layout, so a reply keeps streaming while the user moves around the app.
 * Runs execute on the server; stopping the stream here also asks the server to cancel the run.
 */
export class AssistantSession {
  /** Conversation to reopen after a reload, until the chat view first mounts. */
  private restoreId: string | null = null;

  /** Whether the desktop side panel is open. */
  open = $state(false);
  /** Whether the next message carries the on-screen Entity as context. */
  includeContext = $state(true);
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
    this.chat = this.createChat([]);
    if (browser) {
      this.open = window.localStorage.getItem(OPEN_KEY) === "1";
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

  /** The run behind the newest reply. */
  get activeRunId(): string | null {
    return this.chat.lastMessage?.role === "assistant" ? this.chat.lastMessage.metadata?.runId ?? null : null;
  }

  get busy(): boolean {
    return this.chat.status === "submitted" || this.chat.status === "streaming";
  }

  /** The Entity that will be attached to the next message, if any. */
  get pendingContext(): AssistantContextEntity | null {
    return this.includeContext ? this.context.entity : null;
  }

  setOpen(open: boolean) {
    this.open = open;
    if (browser) window.localStorage.setItem(OPEN_KEY, open ? "1" : "0");
  }

  toggle() {
    this.setOpen(!this.open);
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
    try {
      this.conversations = unwrapGenerated<AssistantConversationSummary[]>(
        await listAssistantConversations(), "Couldn’t load conversations.",
      );
    } catch {
      this.conversations = [];
    }
  }

  async send(text: string) {
    const entity = this.pendingContext;
    const body: SendBody = {
      context: entity ? { entityId: entity.id, route: null, positionSeconds: this.context.positionSeconds() } : null,
      showNsfw: this.showNsfw(),
    };
    this.loadError = null;
    await this.chat.sendMessage({ text }, { body });
    void this.refreshConversations();
  }

  /** Stops the reply here and on the server. Partial output is kept. */
  async stop() {
    const runId = this.activeRunId;
    await this.chat.stop();
    if (runId) await cancelAssistantRun(runId).catch(() => undefined);
  }

  /** Starts an empty conversation without deleting the current one. */
  startNew() {
    if (this.busy) void this.chat.stop();
    this.storedConversationId = null;
    this.resumeRunId = null;
    this.loadError = null;
    this.remember(null);
    this.chat = this.createChat([]);
  }

  /** Loads a saved conversation, following its last reply if it is still running. */
  async openConversation(id: string) {
    if (this.busy) await this.chat.stop();
    try {
      const detail = unwrapGenerated<AssistantConversationDetail>(await getAssistantConversation(id), "Couldn’t open the conversation.");
      const messages = detail.messages.map((message) => ({
        id: message.id,
        role: message.role as AssistantMessage["role"],
        parts: message.parts as AssistantMessage["parts"],
        metadata: { conversationId: detail.id, runId: message.runId ?? undefined },
      })) satisfies AssistantMessage[];
      const last = detail.messages.at(-1);
      const following = last?.role === "assistant" && last.runId && isRunActive(last.runStatus) ? last.runId : null;
      this.storedConversationId = detail.id;
      this.resumeRunId = following;
      this.remember(detail.id);
      // A running reply is rebuilt from its event log, so its partial copy is left out.
      this.chat = this.createChat(following ? messages.slice(0, -1) : messages, detail.id);
      this.loadError = null;
      if (following) void this.chat.resumeStream();
    } catch (error) {
      this.remember(null);
      this.loadError = error instanceof Error ? error.message : "Couldn’t open the conversation.";
    }
  }

  async deleteConversation(id: string) {
    await deleteAssistantConversation(id);
    if (this.conversationId === id) this.startNew();
    await this.refreshConversations();
  }

  /** Forgets everything private, for account or adult-content visibility changes. */
  reset() {
    this.restoreId = null;
    this.startNew();
    this.conversations = [];
    this.status = null;
  }

  private remember(id: string | null | undefined) {
    if (!browser) return;
    if (id) window.sessionStorage.setItem(CONVERSATION_KEY, id);
    else window.sessionStorage.removeItem(CONVERSATION_KEY);
  }

  private createChat(messages: AssistantMessage[], id?: string) {
    return new Chat<AssistantMessage>({
      id,
      messages,
      transport: new DefaultChatTransport<AssistantMessage>({
        api: apiPath(getSendAssistantMessageUrl()),
        credentials: "same-origin",
        prepareSendMessagesRequest: ({ messages: sent, body }) => {
          const last = sent.at(-1);
          const text = last?.parts.flatMap((part) => (part.type === "text" ? [part.text] : [])).join("\n") ?? "";
          const options = body as Partial<SendBody> | undefined;
          return {
            body: {
              conversationId: this.conversationId,
              text,
              context: options?.context ?? null,
              showNsfw: options?.showNsfw ?? false,
            } satisfies SendAssistantMessageRequest,
          };
        },
        prepareReconnectToStreamRequest: () => {
          const runId = this.resumeRunId;
          this.resumeRunId = null;
          return { api: runId ? apiPath(getStreamAssistantRunUrl(runId)) : apiPath("/api/assistant/runs/none/stream") };
        },
      }),
      onData: () => {
        if (!this.storedConversationId && this.conversationId) this.remember(this.conversationId);
      },
      onError: (error) => {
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
