<!--
  Dialogue the assistant read from a subtitle track, set like a script: each line keeps its
  timestamp and plays from there.
-->
<script lang="ts">
  import { Play } from "@lucide/svelte";
  import { Button } from "@prismedia/ui-svelte";
  import type { AssistantEvidenceView } from "$lib/api/generated/model";
  import { clock } from "$lib/assistant/assistant-messages";
  import { playEpisode } from "$lib/entities/play-episode";

  interface Props {
    lines: AssistantEvidenceView[];
    onnavigate?: () => void;
  }

  let { lines, onnavigate }: Props = $props();

  const FOLDED = 8;
  let expanded = $state(false);
  const shown = $derived(expanded ? lines : lines.slice(0, FOLDED));
</script>

<figure class="assistant-dialogue relative rounded-md bg-surface-2 py-2 pr-2 pl-4">
  {#if lines[0]?.source}<figcaption class="text-mono-sm text-text-muted">{lines[0].source}</figcaption>{/if}
  <ol class="flex flex-col">
    {#each shown as line (line.ref)}
      <li class="flex items-start gap-2">
        {#if line.entityId && line.startSeconds !== null}
          <Button variant="ghost" size="xs" class="h-6 w-16 shrink-0 justify-start gap-1 px-1.5 tabular-nums text-text-muted"
            aria-label={`Play from ${clock(line.startSeconds)}`}
            onclick={() => { void playEpisode(line.entityId!, false, false, Number(line.startSeconds)); onnavigate?.(); }}>
            <Play class="size-3" aria-hidden="true" />{clock(line.startSeconds)}
          </Button>
        {/if}
        <q class="py-0.5 text-sm text-text-secondary [quotes:none]">{line.text}</q>
      </li>
    {/each}
  </ol>
  {#if lines.length > FOLDED}
    <Button variant="ghost" size="xs" class="mt-1 text-text-muted" onclick={() => (expanded = !expanded)}>
      {expanded ? "Show fewer" : `${lines.length - FOLDED} more lines`}
    </Button>
  {/if}
</figure>
