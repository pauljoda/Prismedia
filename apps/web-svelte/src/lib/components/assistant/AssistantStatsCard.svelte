<!--
  Time spent watching, listening and reading, with what it went to. Each bar is a strip of its
  kind's paper, as long as its share of the longest one.
-->
<script lang="ts">
  import { BookOpen, Eye, Headphones } from "@lucide/svelte";
  import { ENTITY_KIND } from "$lib/api/generated/codes";
  import type { AssistantStatsView } from "$lib/assistant/assistant-messages";
  import { resolveEntityHref } from "$lib/entities/entity-codes";
  import { entityPaper } from "$lib/entities/entity-paper";
  import { formatActiveDuration } from "$lib/stats/consumption-stats";
  import AssistantArtwork from "./AssistantArtwork.svelte";

  let { stats, onnavigate }: { stats: AssistantStatsView; onnavigate?: () => void } = $props();

  const SHOWN = 5;
  const totals = $derived([
    { label: "Watching", icon: Eye, paper: entityPaper(ENTITY_KIND.video), now: stats.current.viewingSeconds, before: stats.before?.viewingSeconds },
    { label: "Listening", icon: Headphones, paper: entityPaper(ENTITY_KIND.audio), now: stats.current.listeningSeconds, before: stats.before?.listeningSeconds },
    { label: "Reading", icon: BookOpen, paper: entityPaper(ENTITY_KIND.book), now: stats.current.readingSeconds, before: stats.before?.readingSeconds },
  ].filter((total) => total.now > 0));
  const top = $derived(stats.current.top.filter((item) => item.seconds > 0).slice(0, SHOWN));
  const longest = $derived(Math.max(1, ...top.map((item) => item.seconds)));

  /** Local days must not shift, so the date is read as written. */
  function day(value: string) {
    return new Date(`${value}T00:00:00`).toLocaleDateString(undefined, { day: "numeric", month: "short", year: "numeric" });
  }
</script>

{#if totals.length}
  <section class="rounded-md border border-border-subtle bg-surface-2 p-3" aria-label="Activity">
    <p class="tabular-nums text-mono-sm text-text-muted">{day(stats.from)} – {day(stats.to)}</p>
    <dl class="mt-2 flex flex-wrap gap-x-6 gap-y-3">
      {#each totals as total (total.label)}
        <div>
          <dt class="flex items-center gap-1.5 text-mono-sm text-text-secondary">
            <total.icon class="size-3.5" style={`color:${total.paper.bright}`} aria-hidden="true" />{total.label}
          </dt>
          <dd class="font-heading text-xl font-semibold tabular-nums text-text-primary">{formatActiveDuration(total.now)}</dd>
          {#if total.before}<dd class="tabular-nums text-mono-sm text-text-muted">{formatActiveDuration(total.before)} before</dd>{/if}
        </div>
      {/each}
    </dl>
    {#if top.length}
      <ol class="mt-3 flex flex-col gap-2 border-t border-border-subtle pt-3">
        {#each top as item (item.id)}
          <li class="flex min-w-0 items-center gap-2.5">
            {#if item.kind !== ENTITY_KIND.tag}<AssistantArtwork entityId={item.id} class="w-12 shrink-0" />{/if}
            <div class="min-w-0 flex-1">
              <div class="flex items-baseline justify-between gap-3 text-sm">
                <a href={resolveEntityHref(item.kind, item.id)} class="truncate text-text-primary hover:underline" onclick={() => onnavigate?.()}>{item.title}</a>
                <span class="shrink-0 tabular-nums text-mono-sm text-text-secondary">{formatActiveDuration(item.seconds)}</span>
              </div>
              <div class="mt-1 h-1.5 rounded-xs" style={`width:${Math.max(2, (item.seconds / longest) * 100)}%;background:${entityPaper(item.kind).bright}`}></div>
            </div>
          </li>
        {/each}
      </ol>
    {/if}
  </section>
{/if}
