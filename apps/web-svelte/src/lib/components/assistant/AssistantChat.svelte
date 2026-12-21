<!--
  The assistant conversation, shared by the desktop side panel and the full-page view. The session
  lives in the root layout, so a reply keeps streaming while this view is closed or re-mounted.
  The panel layout carries its own header; the page layout leaves the header to its route and
  centres the conversation in a reading column.
-->
<script lang="ts">
  import { Check, Copy, Paperclip, Telescope, History, Maximize2, PenLine, Plus, Radar, RotateCcw, Settings2, X } from "@lucide/svelte";
  import { onMount, type Snippet } from "svelte";
  import { page as route } from "$app/state";
  import { goto } from "$app/navigation";
  import { Ai, Button, DropdownMenu, Textarea, buttonVariants, cn } from "@prismedia/ui-svelte";
  import { clock, runData, seriesReport, toolView, type AssistantMessage, type AssistantRunData } from "$lib/assistant/assistant-messages";
  import { demoProposal } from "$lib/assistant/assistant-demo";
  import { ASSISTANT_ACTION_KIND, ASSISTANT_PROPOSAL_STATUS, ASSISTANT_RUN_STATUS } from "$lib/api/generated/codes";
  import type { AssistantProposalView } from "$lib/api/generated/model";
  import { useAssistantSession } from "$lib/assistant/assistant-session.svelte";
  import { useSession } from "$lib/stores/session.svelte";
  import { formatTokens, formatUsd } from "$lib/components/settings/assistant/assistant-models";
  import { copyText } from "$lib/utils/clipboard";
  import AssistantAttachmentTray from "./AssistantAttachmentTray.svelte";
  import AssistantArtwork from "./AssistantArtwork.svelte";
  import AssistantMark from "./AssistantMark.svelte";
  import AssistantMemory from "./AssistantMemory.svelte";
  import AssistantTasks from "./AssistantTasks.svelte";
  import AssistantSuggestions from "./AssistantSuggestions.svelte";
  import AssistantModelMenu from "./AssistantModelMenu.svelte";
  import AssistantReply from "./AssistantReply.svelte";
  import AssistantWorking from "./AssistantWorking.svelte";

  interface Props {
    layout?: "panel" | "page";
    /** Closes the side panel. */
    onclose?: () => void;
    /** Opens the conversation in the full-page view. */
    onexpand?: () => void;
    /** Called when a result navigates away, so the mobile page can step aside. */
    onnavigate?: () => void;
    /** Page layout: content for the top of the view, such as the route's header. */
    header?: Snippet;
    /**
     * Development gallery: shows these messages instead of the session's conversation. Sending,
     * retrying and editing do nothing.
     */
    demo?: { messages: AssistantMessage[]; streaming: boolean } | null;
    class?: string;
  }

  let { layout = "panel", onclose, onexpand, onnavigate, header, demo = null, class: className }: Props = $props();

  const assistant = useAssistantSession();
  const session = useSession();
  let memory = $state<string | null>(null);
  let extended = $state(false);
  let picker: HTMLInputElement;
  let draft = $state("");
  let input: HTMLTextAreaElement | null = $state(null);
  let editing = $state<string | null>(null);
  let editDraft = $state("");
  let copiedId = $state<string | null>(null);
  let copiedTimer: ReturnType<typeof setTimeout> | undefined;

  const chat = $derived(assistant.chat);
  const messages = $derived(demo?.messages ?? chat.messages);
  const streaming = $derived(demo ? demo.streaming : assistant.busy);
  const lastMessage = $derived(messages.at(-1));
  /** Retry and edit need a saved conversation (or the gallery, where they do nothing). */
  const paused = $derived(lastMessage && runData(lastMessage)?.status === ASSISTANT_RUN_STATUS.paused);
  const canRevise = $derived(!paused && !lastMessage?.parts.some(part => part.type === "data-proposal")
    && (Boolean(demo) || Boolean(assistant.conversationId)));
  const contextEntity = $derived(assistant.pendingContext);
  const playhead = $derived(contextEntity ? assistant.context.positionSeconds() : null);
  const sourcePath = $derived(assistant.context.sourcePath ?? route.url.pathname);
  const status = $derived(assistant.status);
  const page = $derived(layout === "page");
  /** No model is connected: the empty state explains how to connect one. */
  const needsSetup = $derived(!demo && status != null && !status.modelConfigured && !assistant.selectedModel);
  $effect(() => {
    void assistant.conversationId;
    extended = false;
  });
  const lastUserId = $derived(messages.findLast((message) => message.role === "user")?.id ?? null);
  const lastId = $derived(messages.at(-1)?.id ?? null);
  /** A failed reply already shows its own error; this covers failures before any reply exists. */
  const orphanError = $derived.by(() => {
    if (demo || !assistant.loadError) return null;
    if (streaming) return assistant.loadError;
    const last = lastMessage;
    return last?.role === "assistant" && runData(last)?.status === ASSISTANT_RUN_STATUS.failed ? null : assistant.loadError;
  });
  const announcement = $derived.by(() => {
    const last = lastMessage;
    if (streaming || last?.role !== "assistant") return "";
    return plainText(last);
  });

  // Only offer a follow-up for one unambiguous, completed report. Never replace a draft.
  const canDraftRequest = $derived.by(() => {
    if (demo || streaming || draft || editing || !session.isAdmin || !lastMessage || lastMessage.role !== "assistant") return false;
    if (runData(lastMessage)?.status !== ASSISTANT_RUN_STATUS.completed) return false;
    if (lastMessage.parts.some((part) => part.type === "data-proposal")) return false;
    return lastMessage.parts.filter((part) => {
      const view = toolView(part);
      return view && seriesReport(view);
    }).length === 1;
  });

  /** The last few conversations, to pick one back up from an empty chat. */
  const recent = $derived(demo ? [] : assistant.conversations.slice(0, 3));

  async function openRecent(id: string) {
    if (layout === "page") await goto(`/assistant/${id}`);
    else await assistant.openConversation(id);
  }

  // A newly opened page offers its own context again.
  $effect(() => {
    void assistant.context.current?.id;
    assistant.includeContext = true;
  });

  onMount(() => {
    void assistant.restore();
    void assistant.refreshStatus();
    void assistant.refreshConversations();
    void assistant.refreshModels();
    input?.focus();
  });

  const SUGGESTION_HUES = [
    "var(--color-material-spectrum-red)",
    "var(--color-material-spectrum-yellow)",
    "var(--color-material-spectrum-cyan)",
    "var(--color-material-spectrum-violet)",
  ];

  const SETTINGS_HREF = "/settings/assistant";
  const SETUP_STEPS = [
    "Open Assistant settings. Connect ChatGPT, OpenRouter or a local server such as Ollama.",
    "Choose a chat model, and allow titles and descriptions to be sent.",
    "Come back here and ask.",
  ];

  /** Light pools of the empty state's field, one hue each, drifting on unrelated periods. */
  const FIELD_POOLS = [
    { hue: "var(--color-spectrum-red)", size: "46%", left: "-6%", top: "-8%", x: "18%", y: "10%", drift: "29s", breathe: "11s", delay: "-4s" },
    { hue: "var(--color-spectrum-orange)", size: "38%", left: "30%", top: "-14%", x: "-14%", y: "12%", drift: "34s", breathe: "8s", delay: "-11s" },
    { hue: "var(--color-spectrum-yellow)", size: "34%", left: "62%", top: "2%", x: "-10%", y: "-14%", drift: "26s", breathe: "13s", delay: "-7s" },
    { hue: "var(--color-spectrum-green)", size: "40%", left: "68%", top: "38%", x: "-16%", y: "8%", drift: "31s", breathe: "10s", delay: "-15s" },
    { hue: "var(--color-spectrum-cyan)", size: "44%", left: "36%", top: "48%", x: "12%", y: "-12%", drift: "37s", breathe: "9s", delay: "-2s" },
    { hue: "var(--color-spectrum-blue)", size: "40%", left: "-4%", top: "46%", x: "16%", y: "-8%", drift: "28s", breathe: "12s", delay: "-19s" },
    { hue: "var(--color-spectrum-violet)", size: "36%", left: "14%", top: "18%", x: "10%", y: "14%", drift: "33s", breathe: "7s", delay: "-9s" },
    { hue: "var(--color-spectrum-magenta)", size: "32%", left: "50%", top: "22%", x: "-12%", y: "10%", drift: "24s", breathe: "14s", delay: "-13s" },
  ];

  function plainText(message: AssistantMessage) {
    return message.parts
      .flatMap((part) => (part.type === "text" ? [part.text] : []))
      .join("\n\n")
      .replace(/\s*\[e\d+(?:,\s*e\d+)*\]/g, "")
      .trim();
  }

  function useSuggestion(text: string) {
    draft = text;
    input?.focus();
  }

  async function copy(message: AssistantMessage) {
    if (!(await copyText(plainText(message)))) return;
    copiedId = message.id;
    clearTimeout(copiedTimer);
    copiedTimer = setTimeout(() => (copiedId = null), 1800);
  }

  function startEdit(message: AssistantMessage) {
    editing = message.id;
    editDraft = plainText(message);
  }

  function saveEdit() {
    const text = editDraft.trim();
    editing = null;
    if (text && !demo) void assistant.editLast(text);
  }

  function send(text: string) {
    if (!demo) void assistant.send(text || "What can you tell me about these attachments?", extended);
    extended = false;
  }

  function retry() {
    if (!demo) void assistant.regenerate();
  }

  /** The gallery decides locally after a short pause; real chats decide on the server. */
  async function decide(id: string, approve: boolean): Promise<AssistantProposalView> {
    if (!demo) return assistant.decide(id, approve);
    const proposal = demoProposal(messages, id);
    await new Promise((resolve) => setTimeout(resolve, 700));
    return {
      ...proposal,
      status: approve ? ASSISTANT_PROPOSAL_STATUS.applied : ASSISTANT_PROPOSAL_STATUS.declined,
      result: approve ? "Done." : null,
      canUndo: approve && proposal.action !== ASSISTANT_ACTION_KIND.appCommand && proposal.action !== ASSISTANT_ACTION_KIND.request,
    };
  }

  async function undo(id: string): Promise<AssistantProposalView> {
    if (!demo) return assistant.undo(id);
    const proposal = demoProposal(messages, id);
    await new Promise((resolve) => setTimeout(resolve, 500));
    return { ...proposal, status: ASSISTANT_PROPOSAL_STATUS.undone, result: "Undone", canUndo: false };
  }

  /** Up on an empty composer edits the last message; Escape stops a reply. */
  function composerKeydown(event: KeyboardEvent) {
    if (event.key === "Escape" && streaming) {
      event.preventDefault();
      if (!demo) void assistant.stop();
    } else if (event.key === "ArrowUp" && !draft && !streaming && canRevise) {
      const last = messages.findLast((message) => message.role === "user");
      if (!last) return;
      event.preventDefault();
      startEdit(last);
    }
  }

  function runSummary(run: AssistantRunData) {
    const model = run.model ? run.model.slice(run.model.lastIndexOf("/") + 1) : null;
    const tokens = run.inputTokens != null && run.outputTokens != null ? `${formatTokens(run.inputTokens + run.outputTokens)} tokens` : null;
    const price = run.estimatedUsd != null && (!run.incomplete || run.estimatedUsd > 0)
      ? `≈${formatUsd(run.estimatedUsd)}${run.incomplete ? " partial" : ""}` : null;
    return [model, tokens, run.usesChatGptPlan ? "ChatGPT plan" : price].filter(Boolean).join(" · ");
  }
</script>

{#snippet copyButton(message: AssistantMessage)}
  <Button variant="ghost" size="icon-xs" class="text-text-muted" aria-label="Copy message" title="Copy" onclick={() => void copy(message)}>
    {#if copiedId === message.id}<Check class="size-3.5" />{:else}<Copy class="size-3.5" />{/if}
  </Button>
{/snippet}

<section class={cn("relative flex h-full min-h-0 flex-col", page ? "assistant-aura bg-black" : "bg-surface-1", className)} aria-label="Assistant">
  {#if page}
    {@render header?.()}
  {:else}
    <header class="flex h-12 shrink-0 items-center gap-1 pr-2 pl-3">
      <AssistantMark size={20} working={streaming} />
      <h2 class="ml-1.5 min-w-0 flex-1 truncate font-heading text-sm font-semibold text-text-primary">
        {assistant.heading ?? "Assistant"}
      </h2>
      <DropdownMenu.Root onOpenChange={(open) => open && void assistant.refreshConversations()}>
        <DropdownMenu.Trigger>
          {#snippet child({ props })}
            <Button {...props} variant="ghost" size="icon-sm" aria-label="Conversations" title="Conversations">
              <History class="size-4" />
            </Button>
          {/snippet}
        </DropdownMenu.Trigger>
        <DropdownMenu.Content align="end" class="max-h-96 w-72 overflow-y-auto">
          {#if assistant.conversations.length === 0}
            <DropdownMenu.Item disabled>No conversations</DropdownMenu.Item>
          {:else}
            {#each assistant.conversations as conversation (conversation.id)}
              <DropdownMenu.Item onSelect={() => void assistant.openConversation(conversation.id)}>
                <span class="min-w-0 flex-1 truncate">{conversation.title}</span>
              </DropdownMenu.Item>
            {/each}
          {/if}
        </DropdownMenu.Content>
      </DropdownMenu.Root>
      <Button variant="ghost" size="icon-sm" aria-label="New conversation" title="New conversation"
        disabled={messages.length === 0} onclick={() => { assistant.startNew(); input?.focus(); }}>
        <Plus class="size-4" />
      </Button>
      {#if session.isAdmin}
        <a href="/assistant/monitoring" class={buttonVariants({ variant: "ghost", size: "icon-sm" })} aria-label="Review AI monitoring"
          title="Review AI monitoring" onclick={() => onnavigate?.()}>
          <Radar class="size-4" />
        </a>
        <a href={SETTINGS_HREF} class={buttonVariants({ variant: "ghost", size: "icon-sm" })} aria-label="Assistant settings"
          title="Assistant settings" onclick={() => onnavigate?.()}>
          <Settings2 class="size-4" />
        </a>
      {/if}
      {#if onexpand}
        <Button variant="ghost" size="icon-sm" aria-label="Open full page" title="Full page" onclick={onexpand}>
          <Maximize2 class="size-4" />
        </Button>
      {/if}
      {#if onclose}
        <Button variant="ghost" size="icon-sm" aria-label="Close assistant" title="Close" onclick={onclose}>
          <X class="size-4" />
        </Button>
      {/if}
    </header>
    <div class="assistant-beam shrink-0" data-active={streaming || undefined} aria-hidden="true"></div>
  {/if}

  {#if !demo}
    <AssistantTasks onmemory={() => memory = ""} />
    {#if memory !== null}
      <AssistantMemory addition={memory} close={() => memory = null} />
    {/if}
  {/if}

  {#if messages.length === 0}
    <div class="relative flex min-h-0 flex-1 flex-col items-center gap-7 overflow-y-auto px-4 py-6 [&>*]:shrink-0 [&>:nth-child(2)]:mt-auto [&>:last-child]:mb-auto"
      style:--assistant-field-ground={page ? "#000" : "var(--color-surface-1)"}>
      <div class="assistant-field" data-working={streaming || undefined} aria-hidden="true">
        {#each FIELD_POOLS as pool, index (index)}
          <span style="--pool-hue: {pool.hue}; --pool-size: {pool.size}; left: {pool.left}; top: {pool.top}; --pool-x: {pool.x}; --pool-y: {pool.y}; --pool-drift: {pool.drift}; --pool-breathe: {pool.breathe}; --pool-delay: {pool.delay}"></span>
        {/each}
      </div>
      <div class="relative grid place-items-center">
        <span class="assistant-halo" data-working={streaming || undefined} aria-hidden="true"></span>
        <AssistantMark size={page ? 88 : 64} working={streaming} />
      </div>
      {#if needsSetup}
        <div class={cn("relative w-full rounded-lg border border-border-subtle bg-surface-1/85 p-4 backdrop-blur-md", page ? "max-w-md" : "max-w-sm")}>
          <h3 class="font-heading text-sm font-semibold text-text-primary">Connect a model</h3>
          {#if session.isAdmin}
            <ol class="mt-3 flex flex-col gap-2.5 text-sm text-text-secondary">
              {#each SETUP_STEPS as step, index (step)}
                <li class="flex gap-2.5">
                  <span class="grid size-5 shrink-0 place-items-center rounded-full border border-border-subtle font-mono text-mono-sm text-text-muted"
                    style:border-color={SUGGESTION_HUES[index]}>{index + 1}</span>
                  <span>{step}</span>
                </li>
              {/each}
            </ol>
            <a href={SETTINGS_HREF} class={cn(buttonVariants({ size: "sm" }), "mt-4 w-full gap-1.5")} onclick={() => onnavigate?.()}>
              <Settings2 class="size-3.5" />Open assistant settings
            </a>
          {:else}
            <p class="mt-2 text-sm text-text-secondary">An administrator connects a model in Settings › Assistant.</p>
          {/if}
          <p class="mt-3 text-mono-sm text-text-muted">Dialogue search works without one.</p>
        </div>
      {/if}
      <AssistantSuggestions entity={contextEntity} playing={playhead !== null} path={sourcePath} onpick={useSuggestion} />
      {#if recent.length}
        <div class={cn("relative flex w-full flex-col gap-0.5", page ? "max-w-2xl" : "max-w-sm")}>
          <p class="px-2 pb-1 font-mono text-mono-sm text-text-disabled">Recent</p>
          {#each recent as conversation (conversation.id)}
            <Button variant="ghost" size="sm" class="justify-start gap-2 font-normal text-text-secondary"
              onclick={() => void openRecent(conversation.id)}>
              <History class="size-3.5 shrink-0 text-text-muted" />
              <span class="truncate">{conversation.title}</span>
            </Button>
          {/each}
        </div>
      {/if}
      {#if orphanError}<p class="text-sm text-error-text" role="alert">{orphanError}</p>{/if}
    </div>
  {:else}
    <Ai.Conversation label="Conversation" {announcement} contentClass={page ? "mx-auto w-full max-w-3xl py-6" : undefined}>
      {#each messages as message, index (message.id)}
        {#if message.role === "user"}
          {#if editing === message.id}
            <form class="assistant-composer ml-10 w-full max-w-xl flex flex-col gap-2 self-end rounded-md p-2"
              onsubmit={(event) => { event.preventDefault(); saveEdit(); }}>
              <!-- svelte-ignore a11y_autofocus -->
              <Textarea bind:value={editDraft} rows={3} autofocus aria-label="Edit message"
                class="max-h-60 min-h-0 w-full resize-none border-0 bg-transparent px-1.5 py-1 text-sm text-text-primary [field-sizing:content] focus-visible:ring-0"
                onkeydown={(event) => {
                  if (event.key === "Escape") editing = null;
                  else if (event.key === "Enter" && !event.shiftKey && !event.isComposing) { event.preventDefault(); saveEdit(); }
                }} />
              <div class="flex justify-end gap-1">
                <Button type="button" variant="ghost" size="xs" onclick={() => (editing = null)}>Cancel</Button>
                <Button type="submit" size="xs" disabled={!editDraft.trim()}>Send</Button>
              </div>
            </form>
          {:else}
            <div class="assistant-turn group/message flex flex-col items-end gap-1">
              <Ai.ChatMessage from="user" class="assistant-prompt">
                <p class="whitespace-pre-wrap text-sm">{plainText(message)}</p>
              </Ai.ChatMessage>
              <div class="flex gap-0.5">
                {#if !demo}
                  <Button variant="ghost" size="xs" class="text-text-muted" onclick={() => memory = plainText(message)}>Remember…</Button>
                {/if}
                {@render copyButton(message)}
                {#if message.id === lastUserId && !streaming && canRevise}
                  <Button variant="ghost" size="icon-xs" class="text-text-muted" aria-label="Edit message" title="Edit" onclick={() => startEdit(message)}>
                    <PenLine class="size-3.5" />
                  </Button>
                {/if}
              </div>
            </div>
          {/if}
        {:else if message.role === "assistant"}
          {@const live = streaming && index === messages.length - 1}
          {@const run = runData(message)}
          <div class="assistant-turn flex gap-3">
            <span class="mt-0.5 hidden sm:block"><AssistantMark size={22} working={live} /></span>
            <div class="flex min-w-0 flex-1 flex-col gap-1.5">
              <AssistantReply {message} streaming={live} {decide} {undo} {onnavigate}
                onfollowup={message.id === lastId && canDraftRequest ? useSuggestion : undefined} />
              {#if !live}
                <div class="flex flex-wrap items-center gap-0.5">
                  {@render copyButton(message)}
                  {#if message.id === lastId && canRevise}
                    <Button variant="ghost" size="icon-xs" class="text-text-muted" aria-label="Try again" title="Try again"
                      onclick={retry}>
                      <RotateCcw class="size-3.5" />
                    </Button>
                  {/if}
                  {#if run?.model}
                    <span class="ml-1.5 truncate font-mono text-mono-sm text-text-disabled">{runSummary(run)}</span>
                  {/if}
                </div>
              {/if}
            </div>
          </div>
        {/if}
      {/each}
      {#if streaming && lastMessage?.role === "user"}
        <div class="assistant-turn flex items-center gap-3">
          <span class="hidden sm:block"><AssistantMark size={22} working /></span>
          <AssistantWorking />
        </div>
      {/if}
      {#if orphanError}
        <p class="text-sm text-error-text" role="alert">{orphanError}</p>
      {/if}
    </Ai.Conversation>
  {/if}

  <div class={cn("shrink-0 p-3", page ? "pb-5" : "border-t border-border-subtle")}>
    <div class={cn(page && "mx-auto w-full max-w-3xl")}>
      <input bind:this={picker} type="file" multiple hidden aria-label="Attach files" onchange={() => {
        if (picker.files?.length) assistant.uploads.add(picker.files);
        picker.value = "";
      }} />
      <Ai.PromptInput
        bind:value={draft}
        bind:ref={input}
        busy={streaming}
        onpaste={event => { if (!demo && !paused && !streaming) assistant.uploads.paste(event); }}
        ondropfiles={files => { if (!demo && !paused && !streaming) assistant.uploads.add(files); }}
        blockSend={!demo && !!assistant.uploads?.items.length && (assistant.uploads.blocked || !assistant.selectedModel)}
        allowEmpty={!demo && !!assistant.uploads?.items.length}
        disabled={paused}
        class="assistant-composer @container"
        placeholder={paused ? "Resume or stop this task to continue" : "Ask about your library"}
        onsubmit={send}
        onkeydown={composerKeydown}
        onstop={() => { if (!demo) void assistant.stop(); }}
      >
        {#snippet header()}
          {#if !demo && assistant.uploads}
            <AssistantAttachmentTray uploads={assistant.uploads} model={assistant.selectedModel} admin={session.isAdmin} />
          {/if}
          {#if extended}
            <p class="px-1.5 py-1 text-xs text-text-secondary">This message can use up to 20 minutes, 32 model calls and 64 tools.
              Work stops after 500K reported tokens. Longer investigations may cost more.</p>
          {/if}
          {#if contextEntity}
            <div class="flex items-center gap-1 px-1">
              <span class="inline-flex min-w-0 items-center gap-1.5 rounded-xs border border-border-subtle bg-surface-3 py-0.5 pr-0.5 pl-1.5 text-mono-sm text-text-secondary">
                <AssistantArtwork entityId={contextEntity.id} shape="square" class="size-4 rounded-[3px]" />
                <span class="min-w-0 truncate">{contextEntity.title}</span>
                {#if playhead !== null}<span class="shrink-0 tabular-nums">{clock(playhead)}</span>{/if}
                <Button variant="ghost" size="icon-xs" class="size-5" aria-label={`Don’t include ${contextEntity.title}`}
                  onclick={() => (assistant.includeContext = false)}>
                  <X class="size-3" />
                </Button>
              </span>
            </div>
          {/if}
        {/snippet}
        {#snippet toolbar()}
          {#if assistant.models?.options.length}
            <DropdownMenu.Root>
              <DropdownMenu.Trigger>
                {#snippet child({ props })}
                  <Button {...props} variant="ghost" size="icon-sm" aria-label="Add files or change task mode" title="Add files or change task mode" disabled={streaming || paused}>
                    <Plus class="size-4" />
                  </Button>
                {/snippet}
              </DropdownMenu.Trigger>
              <DropdownMenu.Content align="start" side="top" class="w-56">
                <DropdownMenu.Item disabled={!!demo} onSelect={() => picker.click()}>
                  <Paperclip class="size-4" /> Attach files
                </DropdownMenu.Item>
                <DropdownMenu.Item onSelect={() => extended = !extended}>
                  <Telescope class="size-4" /> Extended investigation
                  {#if extended}<Check class="ml-auto size-3.5" />{/if}
                </DropdownMenu.Item>
              </DropdownMenu.Content>
            </DropdownMenu.Root>
            <AssistantModelMenu disabled={streaming || paused} compact options={assistant.models.options} selected={assistant.selectedModel}
              effort={assistant.choice?.reasoningEffort} defaultEffort={assistant.models.defaultReasoningEffort}
              onchoose={(option, effort) => assistant.choose(option, effort)} onopen={() => void assistant.refreshModels()} />
            {#if extended}
              <Button variant="ghost" size="icon-xs" aria-label="Turn off extended investigation" title="Turn off extended investigation"
                disabled={streaming || paused} onclick={() => extended = false}><Telescope class="size-4" /></Button>
            {/if}
          {:else if status && !status.modelConfigured}
            <span class="px-1.5 text-mono-sm text-text-muted">
              Dialogue search only{#if session.isAdmin}
                · <a href="/settings/assistant" class="text-text-secondary underline-offset-2 hover:underline">Connect a model</a>{/if}
            </span>
          {/if}
        {/snippet}
      </Ai.PromptInput>
    </div>
  </div>
</section>
