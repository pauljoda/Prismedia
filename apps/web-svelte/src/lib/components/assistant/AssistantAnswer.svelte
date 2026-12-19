<!--
  A reply's prose with numbered citations. Pressing a citation moves focus to its source below.
-->
<script lang="ts">
  import { renderAssistantMarkdown } from "$lib/assistant/assistant-markdown";

  interface Props {
    text: string;
    citationNumber: (ref: string) => number | null;
    oncite: (ref: string) => void;
  }

  let { text, citationNumber, oncite }: Props = $props();

  const html = $derived(renderAssistantMarkdown(text, citationNumber));

  function handleClick(event: MouseEvent) {
    const target = (event.target as HTMLElement | null)?.closest<HTMLElement>("[data-citation]");
    if (target?.dataset.citation) oncite(target.dataset.citation);
  }
</script>

<!-- svelte-ignore a11y_click_events_have_key_events, a11y_no_static_element_interactions -- citations are real buttons; this only delegates their clicks -->
<div class="assistant-answer text-sm leading-relaxed text-text-primary" onclick={handleClick}>
  {@html html}
</div>

<style>
  .assistant-answer :global(p) { margin: 0 0 0.6em; }
  .assistant-answer :global(p:last-child) { margin-bottom: 0; }
  .assistant-answer :global(ul), .assistant-answer :global(ol) { margin: 0 0 0.6em; padding-left: 1.25em; }
  .assistant-answer :global(ul) { list-style: disc; }
  .assistant-answer :global(ol) { list-style: decimal; }
  .assistant-answer :global(li) { margin: 0.15em 0; }
  .assistant-answer :global(strong) { color: var(--color-text-primary); font-weight: 600; }
  .assistant-answer :global(code) { font-family: var(--font-mono); font-size: 0.9em; }
  .assistant-answer :global(.assistant-citation) {
    display: inline-flex;
    min-width: 1.15rem;
    height: 1.15rem;
    margin: 0 0.1rem;
    padding: 0 0.25rem;
    align-items: center;
    justify-content: center;
    vertical-align: 0.15em;
    border: 1px solid var(--color-border-default);
    border-radius: var(--radius-xs);
    background: var(--color-surface-3);
    color: var(--color-text-secondary);
    font-family: var(--font-mono);
    font-size: 0.68rem;
    line-height: 1;
    cursor: pointer;
  }
  .assistant-answer :global(button.assistant-citation:hover) { color: var(--color-text-primary); }
  .assistant-answer :global(button.assistant-citation:focus-visible) { outline: none; box-shadow: var(--shadow-focus-accent); }
  .assistant-answer :global(.assistant-citation-unverified) {
    border-style: dashed;
    color: var(--color-text-muted);
    cursor: default;
  }
</style>
