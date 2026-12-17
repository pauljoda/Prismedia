<script lang="ts">
  import { Badge } from "@prismedia/ui-svelte";
  import type { AttentionStorageIssue } from "$lib/api/generated/model";

  let { issue }: { issue: AttentionStorageIssue } = $props();
  const paused = $derived(issue.partial && !issue.empty);
</script>

<Badge variant={paused ? "warning" : "error"}>
  {paused ? "Scan paused" : issue.empty ? "Appears empty" : "Unavailable"}
</Badge>
