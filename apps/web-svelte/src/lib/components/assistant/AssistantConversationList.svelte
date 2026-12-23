<!--
  The person's conversations for the full-page assistant: new chat, search, and the list grouped
  by when each was last used. Rename and delete live in each row's menu, which is always visible.
-->
<script lang="ts">
  import { Ellipsis, PenLine, Plus, Trash2 } from "@lucide/svelte";
  import { Button, DropdownMenu, SearchInput, TextInput, cn } from "@prismedia/ui-svelte";
  import type { AssistantConversationSummary } from "$lib/api/generated/model";
  import { useAssistantSession } from "$lib/assistant/assistant-session.svelte";
  import ConfirmDialog from "$lib/components/entities/ConfirmDialog.svelte";
  import { groupConversations } from "./assistant-conversations";

  interface Props {
    activeId: string | null;
    onselect: (id: string) => void;
    onnew: () => void;
    class?: string;
  }

  let { activeId, onselect, onnew, class: className }: Props = $props();

  const assistant = useAssistantSession();
  let query = $state("");
  let renaming = $state<{ id: string; title: string } | null>(null);
  let deleting = $state<AssistantConversationSummary | null>(null);
  let error = $state<string | null>(null);

  const groups = $derived(groupConversations(
    assistant.conversations.filter((item) => item.title.toLowerCase().includes(query.trim().toLowerCase())),
    new Date(),
  ));

  async function saveRename() {
    if (!renaming) return;
    const { id, title } = renaming;
    renaming = null;
    if (!title.trim()) return;
    try {
      await assistant.rename(id, title.trim());
      error = null;
    } catch (err) {
      error = err instanceof Error ? err.message : "Couldn’t rename the conversation.";
    }
  }
</script>

<nav class={cn("flex min-h-0 flex-col gap-3", className)} aria-label="Conversations">
  <div class="flex flex-col gap-2 px-3 pt-3">
    <Button variant="outline" size="sm" class="justify-start gap-2" onclick={onnew}>
      <Plus class="size-4" />New chat
    </Button>
    <SearchInput bind:value={query} ariaLabel="Search conversations" placeholder="Search" class="h-8" />
  </div>

  {#if error}<p class="px-3 text-mono-sm text-error-text" role="alert">{error}</p>{/if}

  <div class="min-h-0 flex-1 overflow-y-auto px-2 pb-3">
    {#each groups as group (group.label)}
      <h3 class="px-2 pt-3 pb-1 tabular-nums text-mono-sm text-text-disabled">{group.label}</h3>
      <ul class="flex flex-col gap-0.5">
        {#each group.items as conversation (conversation.id)}
          {@const active = conversation.id === activeId}
          <li class={cn("group relative flex items-center rounded-sm", active ? "bg-surface-3" : "hover:bg-surface-2")}>
            {#if active}<span class="assistant-edge absolute top-1.5 bottom-1.5 left-0 w-0.5 rounded-full opacity-90" aria-hidden="true"></span>{/if}
            {#if renaming?.id === conversation.id}
              <form class="flex-1 p-1" onsubmit={(event) => { event.preventDefault(); void saveRename(); }}>
                <TextInput value={renaming.title} size="sm" aria-label="Conversation title" maxlength={120}
                  oninput={(event: Event) => renaming && (renaming.title = (event.currentTarget as HTMLInputElement).value)}
                  onblur={() => void saveRename()}
                  onkeydown={(event: KeyboardEvent) => event.key === "Escape" && (renaming = null)} />
              </form>
            {:else}
              <Button variant="ghost" size="sm" class={cn("h-auto min-w-0 flex-1 justify-start px-2.5 py-1.5 text-left text-sm font-normal hover:bg-transparent",
                active ? "text-text-primary" : "text-text-secondary")}
                aria-current={active ? "page" : undefined}
                onclick={() => onselect(conversation.id)}>
                <span class="truncate">{conversation.title}</span>
              </Button>
              <DropdownMenu.Root>
                <DropdownMenu.Trigger>
                  {#snippet child({ props })}
                    <Button {...props} variant="ghost" size="icon-xs" class="mr-1 shrink-0 text-text-muted"
                      aria-label={`Options for ${conversation.title}`}>
                      <Ellipsis class="size-3.5" />
                    </Button>
                  {/snippet}
                </DropdownMenu.Trigger>
                <DropdownMenu.Content align="end" class="w-40">
                  <DropdownMenu.Item onSelect={() => (renaming = { id: conversation.id, title: conversation.title })}>
                    <PenLine class="size-3.5" />Rename
                  </DropdownMenu.Item>
                  <DropdownMenu.Item class="text-error-text" onSelect={() => (deleting = conversation)}>
                    <Trash2 class="size-3.5" />Delete
                  </DropdownMenu.Item>
                </DropdownMenu.Content>
              </DropdownMenu.Root>
            {/if}
          </li>
        {/each}
      </ul>
    {:else}
      <p class="px-2 pt-4 text-mono-sm text-text-muted">{query ? "No matches" : "No conversations"}</p>
    {/each}
  </div>
</nav>

{#if deleting}
  <ConfirmDialog
    open
    title="Delete conversation"
    message={`Delete “${deleting.title}”?`}
    confirmLabel="Delete"
    danger
    onConfirm={async () => { if (deleting) await assistant.deleteConversation(deleting.id); }}
    onClose={() => (deleting = null)}
  />
{/if}
