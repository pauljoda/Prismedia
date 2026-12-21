<script lang="ts">
  import { X } from "@lucide/svelte";
  import { Button } from "@prismedia/ui-svelte";
  import type { AssistantContextStore } from "$lib/assistant/assistant-context.svelte";
  import { clock } from "$lib/assistant/assistant-messages";
  import { displayNameForEntityKind } from "$lib/entities/entity-codes";
  import AssistantArtwork from "./AssistantArtwork.svelte";

  let { context }: { context: AssistantContextStore } = $props();
</script>

{#if context.pending.length}
  <ul aria-label="Message context" class="flex max-h-24 flex-wrap gap-1.5 overflow-y-auto px-1 py-0.5">
    {#each context.pending as item, index (item.id)}
      {@const label = displayNameForEntityKind(item.kind)}
      <li class="inline-flex min-w-0 max-w-full items-center gap-1.5 rounded-xs border border-border-subtle bg-surface-3 py-0.5 pr-0.5 pl-1.5 text-xs text-text-secondary">
        <AssistantArtwork entityId={item.id} shape="square" class="size-5 rounded-xs" />
        <span class="min-w-0 truncate" title={item.title}>{item.title}</span>
        {#if index === 0 && context.playhead !== null}
          <span class="shrink-0 text-mono-sm tabular-nums">{clock(context.playhead)}</span>
        {:else}
          <span class="shrink-0 text-text-muted">{label}</span>
        {/if}
        <Button variant="ghost" size="icon-xs" aria-label={`Remove ${item.title} (${label}) from context`} onclick={() => context.remove(item.id)}>
          <X class="size-3.5" />
        </Button>
      </li>
    {/each}
  </ul>
{/if}
