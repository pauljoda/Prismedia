<script lang="ts">
  import { page } from "$app/state";
  import AssistantWorkspace from "$lib/components/assistant/AssistantWorkspace.svelte";
  import { useAssistantSession } from "$lib/assistant/assistant-session.svelte";
  const assistant = useAssistantSession();
</script>

{#key assistant.privacyRevision}
  <AssistantWorkspace conversationId={page.params.conversationId ?? null} />
{/key}
