<!--
  The assistant conversation, shared by the desktop side panel and the mobile page. The session
  lives in the root layout, so a reply keeps streaming while this view is closed or re-mounted.
-->
<script lang="ts">
  import { History, Plus, Trash2, X } from "@lucide/svelte";
  import { onMount } from "svelte";
  import { Ai, Button, DropdownMenu, cn } from "@prismedia/ui-svelte";
  import { useAssistantSession } from "$lib/assistant/assistant-session.svelte";
  import { useSession } from "$lib/stores/session.svelte";
  import AssistantReply from "./AssistantReply.svelte";

  interface Props {
    /** Shows a close button for the side panel. */
    onclose?: () => void;
    /** Hides the visible title where the page header already names the assistant. */
    hideTitle?: boolean;
    /** Called when a result navigates away, so the mobile page can step aside. */
    onnavigate?: () => void;
    class?: string;
  }

  let { onclose, onnavigate, hideTitle = false, class: className }: Props = $props();

  const assistant = useAssistantSession();
  const session = useSession();
  let draft = $state("");
  let input: HTMLTextAreaElement | null = $state(null);

  const chat = $derived(assistant.chat);
  const messages = $derived(chat.messages);
  const streaming = $derived(assistant.busy);
  const contextEntity = $derived(assistant.pendingContext);
  const status = $derived(assistant.status);
  /** A failed reply already shows its own error; this covers failures before any reply exists. */
  const orphanError = $derived.by(() => {
    if (!assistant.loadError || streaming) return null;
    const last = chat.lastMessage;
    return last?.role === "assistant" && last.parts.some((part) => part.type === "data-run") ? null : assistant.loadError;
  });
  const announcement = $derived.by(() => {
    const last = chat.lastMessage;
    if (streaming || last?.role !== "assistant") return "";
    return last.parts.flatMap((part) => (part.type === "text" ? [part.text] : [])).join(" ").replace(/\[e\d+(?:,\s*e\d+)*\]/g, "");
  });

  const suggestions = $derived(
    assistant.context.entity
      ? [`Find a moment in ${assistant.context.entity.title}`, "Which episode is this scene from?"]
      : ["Find the episode where…", "Which film has the line…"],
  );

  // A newly opened page offers its own context again.
  $effect(() => {
    void assistant.context.entity?.id;
    assistant.includeContext = true;
  });

  onMount(() => {
    void assistant.restore();
    void assistant.refreshStatus();
    void assistant.refreshConversations();
    input?.focus();
  });

  function useSuggestion(text: string) {
    draft = text.endsWith("…") ? text.slice(0, -1) : text;
    input?.focus();
  }
</script>

<section class={cn("flex h-full min-h-0 flex-col bg-surface-1", className)} aria-label="Assistant">
  <header class="flex h-12 shrink-0 items-center gap-1 border-b border-border-subtle px-3">
    <h2 class={cn("min-w-0 flex-1 truncate font-heading text-sm font-semibold text-text-primary", hideTitle && "sr-only")}>Assistant</h2>
    {#if hideTitle}<span class="flex-1"></span>{/if}
    <DropdownMenu.Root onOpenChange={(open) => open && void assistant.refreshConversations()}>
      <DropdownMenu.Trigger>
        {#snippet child({ props })}
          <Button {...props} variant="ghost" size="icon-sm" aria-label="Conversations" title="Conversations">
            <History class="size-4" />
          </Button>
        {/snippet}
      </DropdownMenu.Trigger>
      <DropdownMenu.Content align="end" class="w-72">
        {#if assistant.conversations.length === 0}
          <DropdownMenu.Item disabled>No conversations</DropdownMenu.Item>
        {:else}
          {#each assistant.conversations as conversation (conversation.id)}
            <DropdownMenu.Item class="flex items-center gap-2" onSelect={() => void assistant.openConversation(conversation.id)}>
              <span class="min-w-0 flex-1 truncate">{conversation.title}</span>
              <Button variant="ghost" size="icon-xs" aria-label={`Delete ${conversation.title}`}
                onclick={(event: MouseEvent) => { event.stopPropagation(); void assistant.deleteConversation(conversation.id); }}>
                <Trash2 class="size-3.5" />
              </Button>
            </DropdownMenu.Item>
          {/each}
        {/if}
      </DropdownMenu.Content>
    </DropdownMenu.Root>
    <Button variant="ghost" size="icon-sm" aria-label="New conversation" title="New conversation"
      disabled={messages.length === 0} onclick={() => { assistant.startNew(); input?.focus(); }}>
      <Plus class="size-4" />
    </Button>
    {#if onclose}
      <Button variant="ghost" size="icon-sm" aria-label="Close assistant" title="Close" onclick={onclose}>
        <X class="size-4" />
      </Button>
    {/if}
  </header>

  <Ai.Conversation label="Conversation" {announcement}>
    {#if messages.length === 0}
      <div class="flex flex-col gap-2 pt-2">
        {#each suggestions as suggestion (suggestion)}
          <Button variant="outline" size="sm" class="justify-start text-left text-text-secondary" onclick={() => useSuggestion(suggestion)}>
            {suggestion}
          </Button>
        {/each}
      </div>
    {/if}
    {#each messages as message, index (message.id)}
      {#if message.role === "user"}
        <Ai.ChatMessage from="user">
          <p class="whitespace-pre-wrap text-sm">{message.parts.flatMap((part) => (part.type === "text" ? [part.text] : [])).join("\n")}</p>
        </Ai.ChatMessage>
      {:else if message.role === "assistant"}
        <AssistantReply {message} streaming={streaming && index === messages.length - 1} {onnavigate} />
      {/if}
    {/each}
    {#if streaming && chat.lastMessage?.role === "user"}
      <Ai.ToolStep label="Working" status="running" />
    {/if}
    {#if orphanError}
      <p class="text-sm text-error-text" role="alert">{orphanError}</p>
    {/if}
  </Ai.Conversation>

  <div class="shrink-0 border-t border-border-subtle p-3">
    <Ai.PromptInput
      bind:value={draft}
      bind:ref={input}
      busy={streaming}
      placeholder="Ask about your library"
      onsubmit={(text) => void assistant.send(text)}
      onstop={() => void assistant.stop()}
    >
      {#snippet header()}
        {#if contextEntity}
          <div class="flex items-center gap-1 px-1">
            <span class="inline-flex min-w-0 items-center gap-1 rounded-xs border border-border-subtle bg-surface-3 py-0.5 pr-0.5 pl-2 text-mono-sm text-text-secondary">
              <span class="min-w-0 truncate">{contextEntity.title}</span>
              <Button variant="ghost" size="icon-xs" class="size-5" aria-label={`Don’t include ${contextEntity.title}`}
                onclick={() => (assistant.includeContext = false)}>
                <X class="size-3" />
              </Button>
            </span>
          </div>
        {/if}
      {/snippet}
    </Ai.PromptInput>
    {#if status && !status.modelConfigured}
      <p class="mt-2 px-1 text-mono-sm text-text-muted">
        Dialogue search only.
        {#if session.isAdmin}<a href="/settings/assistant" class="text-text-secondary underline-offset-2 hover:underline">Connect a model</a>{/if}
      </p>
    {/if}
  </div>
</section>
