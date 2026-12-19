<!--
  Full-page assistant for phones and narrow windows. Wide screens use the side panel instead,
  so opening this page there closes the panel to avoid showing the conversation twice.
-->
<script lang="ts">
  import { onMount } from "svelte";
  import { useAssistantSession } from "$lib/assistant/assistant-session.svelte";
  import { useAppChrome } from "$lib/stores/app-chrome.svelte";
  import AssistantChat from "$lib/components/assistant/AssistantChat.svelte";

  const assistant = useAssistantSession();
  const chrome = useAppChrome();

  onMount(() => {
    if (assistant.open) assistant.setOpen(false);
    return chrome.setBreadcrumbs([{ label: "Assistant" }]);
  });
</script>

<svelte:head><title>Assistant · Prismedia</title></svelte:head>

<div class="-m-5 h-[calc(100dvh-var(--prismedia-canvas-header-height)-var(--prismedia-mobile-nav-height))] md:h-[calc(100dvh-var(--prismedia-canvas-header-height))]">
  <AssistantChat class="bg-black" hideTitle />
</div>
