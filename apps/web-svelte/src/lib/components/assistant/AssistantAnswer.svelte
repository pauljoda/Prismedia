<!--
  A reply's prose with numbered citations. Pressing a citation moves focus to its source below.
-->
<script lang="ts">
  import { renderAssistantMarkdown, type AssistantLink } from "$lib/assistant/assistant-markdown";

  interface Props {
    text: string;
    citationNumber: (ref: string) => number | null;
    oncite: (ref: string) => void;
    /** Shows a caret after the text while it is still arriving. */
    entities?: ReadonlyMap<string, AssistantLink>;
    onnavigate?: () => void;
    streaming?: boolean;
  }

  let { text, citationNumber, oncite, entities, onnavigate, streaming = false }: Props = $props();

  const html = $derived(renderAssistantMarkdown(text, citationNumber, entities));

  function handleClick(event: MouseEvent) {
    if ((event.target as HTMLElement | null)?.closest("a[data-entity]") && !event.metaKey && !event.ctrlKey) onnavigate?.();
    const target = (event.target as HTMLElement | null)?.closest<HTMLElement>("[data-citation]");
    if (target?.dataset.citation) oncite(target.dataset.citation);
  }
</script>

<!-- svelte-ignore a11y_click_events_have_key_events, a11y_no_static_element_interactions -- citations are real buttons; this only delegates their clicks -->
<div class="assistant-answer text-sm leading-relaxed text-text-primary" data-streaming={streaming || undefined} onclick={handleClick}>
  {@html html}
</div>

<style>
  .assistant-answer { min-width: 0; max-width: 100%; overflow-wrap: anywhere; }
  .assistant-answer :global(a[data-entity]) {
    font-weight: 600;
    text-decoration: underline;
    text-underline-offset: 0.2em;
    text-decoration-color: var(--color-text-muted);
  }
  .assistant-answer :global(a[data-entity]:hover) { text-decoration-color: currentColor; }
  .assistant-answer :global(p) { margin: 0 0 0.6em; }
  .assistant-answer :global(p:last-child) { margin-bottom: 0; }
  .assistant-answer :global(ul), .assistant-answer :global(ol) { margin: 0 0 0.6em; padding-left: 1.25em; }
  .assistant-answer :global(ul) { list-style: disc; }
  .assistant-answer :global(ol) { list-style: decimal; }
  .assistant-answer :global(li) { margin: 0.15em 0; }
  .assistant-answer :global(strong) { color: var(--color-text-primary); font-weight: 600; }
  .assistant-answer :global(h1), .assistant-answer :global(h2), .assistant-answer :global(h3), .assistant-answer :global(h4) {
    margin: 1em 0 0.4em;
    font-family: var(--font-heading);
    font-weight: 600;
    color: var(--color-text-primary);
    line-height: 1.3;
  }
  .assistant-answer :global(h1) { font-size: 1.2em; }
  .assistant-answer :global(h2) { font-size: 1.1em; }
  .assistant-answer :global(h3), .assistant-answer :global(h4) { font-size: 1em; }
  .assistant-answer :global(:first-child) { margin-top: 0; }
  .assistant-answer :global(em) { color: var(--color-text-secondary); }
  .assistant-answer :global(code) {
    padding: 0.05em 0.3em;
    border-radius: var(--radius-xs);
    background: var(--color-surface-3);
    font-family: var(--font-mono);
    font-size: 0.88em;
  }
  .assistant-answer :global(pre) {
    margin: 0 0 0.8em;
    padding: 0.7em 0.85em;
    white-space: pre-wrap;
    overflow-wrap: anywhere;
    border: 1px solid var(--color-border-subtle);
    border-radius: var(--radius-sm);
    background: var(--color-surface-2);
  }
  .assistant-answer :global(pre code) { padding: 0; background: none; font-size: 0.82em; line-height: 1.55; }
  .assistant-answer :global(blockquote) {
    margin: 0 0 0.8em;
    padding: 0.1em 0 0.1em 0.85em;
    border-left: 2px solid var(--color-material-spectrum-cyan);
    color: var(--color-text-secondary);
  }
  .assistant-answer :global(hr) { margin: 1em 0; border: 0; border-top: 1px solid var(--color-border-subtle); }
  .assistant-answer :global(table) {
    width: 100%;
    margin: 0 0 0.8em;
    border-collapse: collapse;
    font-size: 0.92em;
    display: block;
    overflow-x: auto;
  }
  .assistant-answer :global(th), .assistant-answer :global(td) {
    padding: 0.35em 0.7em;
    border-bottom: 1px solid var(--color-border-subtle);
    text-align: left;
    white-space: nowrap;
  }
  .assistant-answer :global(th) {
    color: var(--color-text-muted);
    font-family: var(--font-mono);
    font-size: 0.85em;
    font-weight: 500;
  }
  .assistant-answer[data-streaming] > :global(:last-child::after) {
    content: "";
    display: inline-block;
    width: 0.5em;
    height: 1em;
    margin-left: 0.15em;
    vertical-align: -0.15em;
    border-radius: 1px;
    background: linear-gradient(180deg, var(--color-spectrum-cyan), var(--color-spectrum-violet), var(--color-spectrum-magenta));
    animation: assistant-caret 1.1s ease-in-out infinite alternate;
  }
  @keyframes assistant-caret { from { opacity: 1; } to { opacity: 0.25; } }
  @media (prefers-reduced-motion: reduce) {
    .assistant-answer[data-streaming] > :global(:last-child::after) { animation: none; }
  }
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
