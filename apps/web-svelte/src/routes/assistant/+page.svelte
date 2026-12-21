<script lang="ts">
  import AssistantWorkspace from "$lib/components/assistant/AssistantWorkspace.svelte";
  import { useAssistantSession } from "$lib/assistant/assistant-session.svelte";
  const assistant = useAssistantSession();
</script>

{#key assistant.privacyRevision}
  <AssistantWorkspace conversationId={null} />
{/key}
