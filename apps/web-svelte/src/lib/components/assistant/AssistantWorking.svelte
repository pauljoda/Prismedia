<!--
  Shown while the assistant thinks with nothing to show yet: a label lit by passing spectrum
  light, and the seconds elapsed.
-->
<script lang="ts">
  import { onMount } from "svelte";
  import { LoaderCircle } from "@lucide/svelte";

  let seconds = $state(0);

  onMount(() => {
    const started = Date.now();
    const timer = setInterval(() => (seconds = Math.floor((Date.now() - started) / 1000)), 1000);
    return () => clearInterval(timer);
  });
</script>

<div class="flex items-center gap-2 py-1 tabular-nums text-mono-sm" role="status">
  <LoaderCircle class="size-3.5 shrink-0 animate-spin text-text-secondary motion-reduce:animate-none" aria-hidden="true" />
  <span class="assistant-working-text">Working</span>
  {#if seconds >= 2}<span class="text-text-disabled">{seconds}s</span>{/if}
</div>
