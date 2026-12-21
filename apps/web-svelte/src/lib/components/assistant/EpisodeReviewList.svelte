<script lang="ts">
  import { Check, ChevronDown, CircleAlert, Download, Search } from "@lucide/svelte";
  import { Button } from "@prismedia/ui-svelte";
  import type { EpisodeOptimizationFinding } from "$lib/api/generated/model";
  import { ENTITY_KIND, resolveEntityHref } from "$lib/entities/entity-codes";
  import { episodeCode } from "$lib/entities/episode-playback";
  import { numberValue } from "$lib/utils/format";
  import { monitorArtwork } from "./monitor-artwork.svelte";
  import MonitorThumbnail from "./MonitorThumbnail.svelte";

  let { rows, searchedId, expanded = true }: {
    rows: { episode: EpisodeOptimizationFinding; measurements?: string | null; needsReview?: boolean }[];
    searchedId?: string | null;
    expanded?: boolean;
  } = $props();
  let limit = $state(12);
  let open = $state<string | null>(null);
  const shown = $derived(rows.slice(0, limit));
  const artwork = monitorArtwork(() => expanded ? shown.map(row => row.episode.episodeId) : []);
</script>

<ul class="min-w-0 divide-y divide-border-subtle">
  {#each shown as row (row.episode.episodeId)}
    {@const item = row.episode}
    {@const searched = item.episodeId === searchedId}
    {@const review = row.needsReview ?? !(item.canSearch || item.canRequest)}
    {@const Icon = item.canRequest ? Download : item.canSearch ? Search : review ? CircleAlert : Check}
    {@const status = searched ? "Last search" : item.canRequest ? "Request" : item.canSearch ? "Search" : review ? "Review" : "No change"}
    {@const active = open === item.episodeId}
    <li class="grid min-w-0 grid-cols-[minmax(0,1fr)_auto] items-center gap-x-2 py-2.5">
      <a class="group flex min-w-0 items-center gap-3" href={resolveEntityHref(ENTITY_KIND.videoEpisode, item.episodeId)}>
        <MonitorThumbnail card={artwork(item.episodeId)} />
        <div class="min-w-0">
          <div class="line-clamp-2 break-words text-sm text-text-primary group-hover:underline">{item.title}</div>
          <div class="mt-0.5 truncate text-xs tabular-nums text-text-secondary">
            {episodeCode(numberValue(item.season), numberValue(item.episode))}
            {#if item.missing} · Missing{:else if item.source} · {item.source}{/if}
          </div>
        </div>
      </a>
      <Button variant="ghost" size="sm" class="min-h-11 gap-2 px-2 text-xs font-normal text-text-secondary"
        aria-label={status + " details for " + item.title} title={status} aria-expanded={active}
        onclick={() => open = active ? null : item.episodeId}>
        <Icon class="size-4" />
        <span class="hidden w-20 text-left sm:block">{status}</span>
        <ChevronDown class={`size-4 transition-transform ${active ? "rotate-180" : ""}`} />
      </Button>
      {#if active}
        <div class="col-span-full grid gap-1 pt-2 text-sm text-text-secondary sm:pl-[6.75rem]">
          {#if row.measurements}<p>{row.measurements}</p>{/if}
          {#each item.reasons as reason}<p>{reason}</p>{:else}<p>{status}</p>{/each}
        </div>
      {/if}
    </li>
  {:else}
    <li class="py-3 text-text-secondary">No episodes in this view.</li>
  {/each}
</ul>
{#if rows.length > limit}
  <Button variant="ghost" size="sm" onclick={() => limit += 24}>Show more episodes</Button>
{/if}
