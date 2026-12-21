<script lang="ts">
  import { onDestroy } from "svelte";
  import { Button } from "@prismedia/ui-svelte";

  let { schedule, disabled = false, failure }: {
    schedule: () => Promise<string>;
    disabled?: boolean;
    failure: string;
  } = $props();
  let busy = $state(false);
  let message = $state("");
  let failed = $state(false);
  let reset: ReturnType<typeof setTimeout> | undefined;
  let disposed = false;
  onDestroy(() => { disposed = true; clearTimeout(reset); });

  async function run() {
    if (busy || disabled) return;
    busy = true;
    failed = false;
    message = "";
    try {
      message = await schedule();
      if (!disposed) reset = setTimeout(() => { message = ""; }, 20000);
    } catch {
      failed = true;
      message = failure;
    } finally {
      busy = false;
    }
  }
</script>

<Button size="sm" variant="secondary" disabled={disabled || busy || (!!message && !failed)} onclick={run}>
  {busy ? "Queuing…" : "Check Now"}
</Button>
{#if message}
  <span class="basis-full text-xs text-text-secondary" role={failed ? "alert" : "status"}>{message}</span>
{/if}
