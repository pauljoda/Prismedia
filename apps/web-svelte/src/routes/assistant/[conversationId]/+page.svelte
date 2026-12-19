<script lang="ts">
  import { page } from "$app/state";
  import AssistantWorkspace from "$lib/components/assistant/AssistantWorkspace.svelte";
</script>

<AssistantWorkspace conversationId={page.params.conversationId ?? null} />
