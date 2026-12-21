<!--
  Desktop side panel. It stays mounted beside the page while open, so conversations continue
  across navigation; the main canvas reserves its width instead of being covered. Its inner edge
  is a resize handle, and the expand button moves the conversation to the full-page view.
-->
<script lang="ts">
  import { goto } from "$app/navigation";
  import { page } from "$app/state";
  import { ResizeHandle } from "@prismedia/ui-svelte";
  import { innerWidth } from "svelte/reactivity/window";
  import { PANEL_WIDTH, useAssistantSession } from "$lib/assistant/assistant-session.svelte";
  import AssistantChat from "./AssistantChat.svelte";

  const assistant = useAssistantSession();
  /** Leaves the page at least a usable canvas beside the panel. */
  const max = $derived(Math.max(PANEL_WIDTH.min, Math.min(PANEL_WIDTH.max, (innerWidth.current ?? 1440) - 560)));

  function expand() {
    assistant.context.carry(page.url.pathname, assistant.includeContext);
    assistant.returnTo = page.url.pathname + page.url.search;
    const id = assistant.conversationId;
    void goto(id ? `/assistant/${id}` : "/assistant");
  }
</script>

<aside
  class="fixed top-0 right-0 bottom-0 z-30 hidden w-[var(--prismedia-assistant-width)] md:block"
  aria-label="Assistant panel"
>
  <span class="assistant-edge pointer-events-none absolute top-0 bottom-0 left-0 w-px" aria-hidden="true"></span>
  <ResizeHandle
    value={Math.min(assistant.width, max)}
    min={PANEL_WIDTH.min}
    {max}
    defaultValue={PANEL_WIDTH.default}
    label="Resize assistant panel"
    onresize={(width) => assistant.setWidth(width)}
  />
  <AssistantChat class="pl-px" onclose={() => assistant.setOpen(false)} onexpand={expand} />
</aside>
