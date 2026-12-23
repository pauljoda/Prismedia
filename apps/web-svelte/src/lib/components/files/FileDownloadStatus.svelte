<script lang="ts">
  import { Archive } from "@lucide/svelte";
  import { Meter } from "@prismedia/ui-svelte";
  import PrismediaLoadingMark from "$lib/components/PrismediaLoadingMark.svelte";

  interface Props {
    fileName: string;
    message: string;
    detail: string;
    progressPercent: number | null;
  }

  let { fileName, message, detail, progressPercent }: Props = $props();
</script>

<aside class="download-status floating-surface" aria-live="polite" aria-atomic="true">
  <div class="status-heading">
    <span class="status-icon"><Archive class="h-4 w-4" /></span>
    <div>
      <p class="status-kicker">Folder download</p>
      <h2>{fileName}</h2>
    </div>
  </div>

  <p class="status-message">{message}</p>
  {#if progressPercent === null}
    <PrismediaLoadingMark
      compact
      label={message}
      markSize={30}
      class="preparation-mark"
    />
  {:else}
    <Meter value={progressPercent} showValue label="Archive progress" />
  {/if}
  <p class="status-detail">{detail}</p>
</aside>

<style>
  .download-status {
    position: fixed;
    z-index: 80;
    right: max(1rem, env(safe-area-inset-right));
    bottom: max(1rem, env(safe-area-inset-bottom));
    display: grid;
    width: min(22rem, calc(100vw - 2rem));
    gap: 0.7rem;
    padding: 0.9rem 1rem;
    animation: sheet-land var(--duration-slow) var(--ease-enter);
  }

  .status-heading {
    display: flex;
    align-items: center;
    gap: 0.65rem;
    min-width: 0;
  }

  .status-icon {
    display: grid;
    width: 2rem;
    height: 2rem;
    flex: 0 0 auto;
    place-items: center;
    border: 1px solid var(--color-border-default);
    border-radius: var(--radius-sm);
    color: var(--color-text-secondary);
    background: var(--color-surface-3);
  }

  .status-kicker,
  .status-message,
  .status-detail,
  h2 {
    margin: 0;
  }

  .status-kicker {
    color: var(--color-text-muted);
    font: 600 var(--text-caption)/1.2 var(--font-body);
  }

  h2 {
    overflow: hidden;
    color: var(--color-text-primary);
    font: 600 0.875rem/1.35 var(--font-heading);
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  .status-message {
    color: var(--color-text-secondary);
    font: 500 0.75rem/1.4 var(--font-body);
  }

  .status-detail {
    color: var(--color-text-muted);
    font: 500 var(--text-caption)/1.35 var(--font-body);
  }

  .download-status :global(.preparation-mark) {
    width: 100%;
    min-width: 0;
  }
</style>
