<script lang="ts">
  import LogoMark from "./LogoMark.svelte";

  interface Props {
    label?: string;
    compact?: boolean;
    showLabel?: boolean;
    markSize?: number;
    class?: string;
  }

  let { label = "Loading", compact = false, showLabel = false, markSize, class: className }: Props = $props();
  const size = $derived(markSize ?? (compact ? 44 : 64));
</script>

<div class={["loading-mark", className]} role="status" aria-label={label} aria-live="polite" aria-atomic="true" aria-busy="true">
  <LogoMark {size} alt="" stacking />
  {#if showLabel}
    <span class="label">{label}</span>
  {/if}
</div>

<style>
  .loading-mark {
    display: grid;
    width: 100%;
    min-width: 0;
    place-items: center;
    gap: 0.9rem;
    padding-block: 1rem;
    /* Quick loads finish before the mark is needed. */
    animation: fade-in var(--duration-normal) linear 180ms backwards;
  }

  .label {
    color: var(--color-text-muted);
    font-size: 0.875rem;
    font-weight: 500;
  }
</style>
