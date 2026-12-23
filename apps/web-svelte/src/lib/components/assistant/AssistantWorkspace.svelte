<!--
  Full-page assistant, behind /assistant and /assistant/{id}. The app sidebar stays; the canvas
  becomes a conversation list beside a centred chat column. Phones reach the list from a sheet. The URL follows the open
  conversation, so a conversation can be linked, reloaded and stepped through with Back.
-->
<script lang="ts">
  import { onMount, untrack } from "svelte";
  import { goto } from "$app/navigation";
  import { Check, MessagesSquare, PanelLeft, PanelRight, PenLine, Radar, Settings2 } from "@lucide/svelte";
  import { Button, Sheet, TextInput, buttonVariants, cn } from "@prismedia/ui-svelte";
  import { useAssistantSession } from "$lib/assistant/assistant-session.svelte";
  import { useAppChrome } from "$lib/stores/app-chrome.svelte";
  import { useSession } from "$lib/stores/session.svelte";
  import AssistantChat from "$lib/components/assistant/AssistantChat.svelte";
  import AssistantConversationList from "$lib/components/assistant/AssistantConversationList.svelte";
  import AssistantHistory from "./AssistantHistory.svelte";
  import AssistantMark from "$lib/components/assistant/AssistantMark.svelte";

  interface Props {
    /** The conversation named in the address, or null for /assistant. */
    conversationId: string | null;
  }

  let { conversationId }: Props = $props();

  const assistant = useAssistantSession();
  const chrome = useAppChrome();
  const session = useSession();
  const LIST_KEY = "prismedia-assistant-list";

  let listOpen = $state(true);
  let sheetOpen = $state(false);
  let renaming = $state<string | null>(null);

  const routeId = $derived(conversationId);
  const heading = $derived(assistant.heading ?? "New chat");

  // Opening a link or stepping with Back opens that conversation.
  $effect(() => {
    const id = routeId;
    untrack(() => {
      if (id && id !== assistant.conversationId) void assistant.openConversation(id);
    });
  });

  // A new conversation gets its address once the server names it.
  $effect(() => {
    const id = assistant.conversationId;
    untrack(() => {
      if (id && id !== routeId) void goto(`/assistant/${id}`, { replaceState: true });
    });
  });

  onMount(() => {
    if (assistant.open) assistant.setOpen(false);
    listOpen = window.localStorage.getItem(LIST_KEY) !== "hidden";
    return chrome.setBreadcrumbs([{ label: "Assistant" }]);
  });

  function toggleList() {
    listOpen = !listOpen;
    window.localStorage.setItem(LIST_KEY, listOpen ? "shown" : "hidden");
  }

  async function select(id: string) {
    sheetOpen = false;
    await assistant.openConversation(id);
    await goto(`/assistant/${id}`);
  }

  function startNew() {
    sheetOpen = false;
    assistant.startNew();
    void goto("/assistant");
  }

  function dock() {
    const back = assistant.returnTo ?? "/";
    assistant.returnTo = null;
    assistant.setOpen(true);
    void goto(back);
  }

  async function saveTitle() {
    const id = assistant.conversationId;
    const title = renaming?.trim();
    renaming = null;
    if (id && title && title !== assistant.heading) await assistant.rename(id, title).catch(() => undefined);
  }
</script>

<svelte:head><title>{assistant.heading ? `${assistant.heading} · Assistant` : "Assistant"} · Prismedia</title></svelte:head>

{#snippet header()}
  <header class="flex h-12 shrink-0 items-center gap-1 border-b border-border-subtle px-2 md:px-3">
    <Button variant="ghost" size="icon-sm" class="md:hidden" aria-label="Conversations" onclick={() => (sheetOpen = true)}>
      <MessagesSquare class="size-4" />
    </Button>
    <Button variant="ghost" size="icon-sm" class="hidden md:inline-flex" aria-label={listOpen ? "Hide conversations" : "Show conversations"}
      aria-pressed={listOpen} title="Conversations" onclick={toggleList}>
      <PanelLeft class="size-4" />
    </Button>
    <AssistantMark size={20} working={assistant.busy} class="ml-1" />
    {#if renaming !== null}
      <form class="ml-1.5 flex min-w-0 flex-1 items-center gap-1" onsubmit={(event) => { event.preventDefault(); void saveTitle(); }}>
        <TextInput value={renaming} size="sm" class="max-w-md" aria-label="Conversation title" maxlength={120}
          oninput={(event: Event) => (renaming = (event.currentTarget as HTMLInputElement).value)}
          onkeydown={(event: KeyboardEvent) => event.key === "Escape" && (renaming = null)} />
        <Button type="submit" variant="ghost" size="icon-sm" aria-label="Save title"><Check class="size-4" /></Button>
      </form>
    {:else}
      <h1 class="ml-1.5 min-w-0 truncate font-heading text-sm font-semibold text-text-primary">{heading}</h1>
      {#if assistant.conversationId}
        <Button variant="ghost" size="icon-xs" class="text-text-muted" aria-label="Rename conversation" title="Rename"
          onclick={() => (renaming = assistant.heading ?? "")}>
          <PenLine class="size-3.5" />
        </Button>
      {/if}
      <span class="flex-1"></span>
    {/if}
    <AssistantHistory />
    {#if session.isAdmin}
      <a href="/assistant/monitoring" class={buttonVariants({ variant: "ghost", size: "sm" })} aria-label="Review AI monitoring" title="Review AI monitoring">
        <Radar class="size-4" /><span class="hidden sm:inline">Monitoring</span>
      </a>
      <a href="/settings/assistant" class={buttonVariants({ variant: "ghost", size: "icon-sm" })} aria-label="Assistant settings"
        title="Assistant settings">
        <Settings2 class="size-4" />
      </a>
    {/if}
    <Button variant="ghost" size="icon-sm" class="hidden md:inline-flex" aria-label="Open in side panel" title="Side panel" onclick={dock}>
      <PanelRight class="size-4" />
    </Button>
  </header>
  <div class="assistant-beam shrink-0" data-active={assistant.busy || undefined} aria-hidden="true"></div>
{/snippet}

<div class="-m-gutter flex h-[calc(100dvh-var(--prismedia-canvas-header-height)-var(--prismedia-mobile-nav-height))] min-h-0 md:h-[calc(100dvh-var(--prismedia-canvas-header-height))]">
  {#if listOpen}
    <aside class="relative hidden w-64 shrink-0 border-r border-border-subtle bg-surface-1 md:flex lg:w-72">
      <AssistantConversationList class="w-full" activeId={assistant.conversationId} onselect={(id) => void select(id)} onnew={startNew} />
    </aside>
  {/if}
  <AssistantChat layout="page" class={cn("min-w-0 flex-1")} {header} />
</div>

<Sheet.Root open={sheetOpen} onOpenChange={(next) => (sheetOpen = next)}>
  <Sheet.Content side="left" class="w-[min(20rem,86vw)] gap-0 p-0 sm:max-w-[20rem]">
    <Sheet.Header class="border-b border-border-subtle px-4 pt-[max(0.75rem,env(safe-area-inset-top))] pb-3">
      <Sheet.Title>Conversations</Sheet.Title>
    </Sheet.Header>
    <AssistantConversationList class="min-h-0 flex-1" activeId={assistant.conversationId} onselect={(id) => void select(id)} onnew={startNew} />
  </Sheet.Content>
</Sheet.Root>
