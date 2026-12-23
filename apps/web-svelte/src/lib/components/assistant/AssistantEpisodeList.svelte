<!--
  Episodes (or other children) a step listed, in numbering order. Owned episodes play directly;
  long lists start folded.
-->
<script lang="ts">
  import { Play } from "@lucide/svelte";
  import { Button, cn } from "@prismedia/ui-svelte";
  import { episodeTitle, type AssistantEntityFacts } from "$lib/assistant/assistant-messages";
  import { resolveEntityHref } from "$lib/entities/entity-codes";
  import { episodeCode } from "$lib/entities/episode-playback";
  import { playEpisode } from "$lib/entities/play-episode";

  interface Props {
    items: AssistantEntityFacts[];
    onnavigate?: () => void;
  }

  let { items, onnavigate }: Props = $props();

  const FOLDED = 6;
  let expanded = $state(false);
  const shown = $derived(expanded ? items : items.slice(0, FOLDED));
  const owned = $derived(items.filter((item) => item.owned).length);
</script>

<div class="overflow-hidden rounded-md border border-border-subtle bg-surface-2">
  <div class="flex items-center justify-between gap-2 border-b border-border-subtle px-3 py-1.5 tabular-nums text-mono-sm text-text-muted">
    <span class="truncate">{items[0]?.parentTitle ?? items[0]?.seriesTitle ?? ""}</span>
    <span class="shrink-0">{owned} / {items.length} in library</span>
  </div>
  <ul class="divide-y divide-border-subtle">
    {#each shown as item (item.id)}
      {@const href = resolveEntityHref(item.kind, item.id)}
      {@const code = episodeCode(item.seasonNumber ?? null, item.episodeNumber ?? null)}
      <li class="flex min-w-0 items-center gap-2.5 px-3 py-1.5">
        <span class={cn("size-1.5 shrink-0 rounded-full", item.owned ? "bg-text-secondary" : "border border-text-disabled")}
          aria-label={item.owned ? "In library" : "Missing"} role="img"></span>
        {#if code}<span class="w-14 shrink-0 tabular-nums text-mono-sm text-text-muted">{code}</span>{/if}
        <a {href} class={cn("min-w-0 flex-1 truncate text-sm hover:underline", item.owned ? "text-text-primary" : "text-text-muted")}
          onclick={() => onnavigate?.()}>{episodeTitle(item.title, item.seriesTitle, code)}</a>
        {#if item.owned && href?.startsWith("/videos/")}
          <Button variant="ghost" size="icon-xs" class="text-text-muted" aria-label={`Play ${item.title}`}
            onclick={() => { void playEpisode(item.id); onnavigate?.(); }}>
            <Play class="size-3" />
          </Button>
        {/if}
      </li>
    {/each}
  </ul>
  {#if items.length > FOLDED}
    <Button variant="ghost" size="xs" class="w-full rounded-none border-t border-border-subtle text-text-muted" onclick={() => (expanded = !expanded)}>
      {expanded ? "Show fewer" : `Show all ${items.length}`}
    </Button>
  {/if}
</div>
