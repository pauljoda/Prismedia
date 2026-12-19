<!--
  Desktop side panel. It stays mounted beside the page while open, so conversations continue
  across navigation; the main canvas reserves its width instead of being covered.
-->
<script lang="ts">
  import { useAssistantSession } from "$lib/assistant/assistant-session.svelte";
  import AssistantChat from "./AssistantChat.svelte";

  const assistant = useAssistantSession();
</script>

<aside
  class="fixed top-0 right-0 bottom-0 z-30 hidden w-[var(--prismedia-assistant-width)] border-l border-border-subtle md:block"
  aria-label="Assistant panel"
>
  <AssistantChat onclose={() => assistant.setOpen(false)} />
</aside>
