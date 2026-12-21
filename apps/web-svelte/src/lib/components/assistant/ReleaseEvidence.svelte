<script lang="ts">
  import { ChevronDown, Search } from "@lucide/svelte";
  import type { SeriesOptimizationReport } from "$lib/api/generated/model";
  import { episodeCode } from "$lib/entities/episode-playback";
  import { formatBytes, numberValue } from "$lib/utils/format";

  let { report }: { report: SeriesOptimizationReport } = $props();
  const episode = $derived(report.findings.find(item => item.episodeId === report.searchedEpisodeId));
</script>

{#if report.searchNote}
  <details class="group min-w-0 text-sm text-text-secondary">
    <summary class="flex min-h-10 cursor-pointer list-none flex-wrap items-center gap-2 hover:text-text-primary [&::-webkit-details-marker]:hidden">
      <Search class="size-4" />
      {#if episode}{episodeCode(numberValue(episode.season), numberValue(episode.episode))} ·{/if}
      {report.searchNote.split(" · ")[0]} · {report.leads.length} shortlisted
      <ChevronDown class="size-4 transition-transform group-open:rotate-180" />
    </summary>
    <div class="grid min-w-0 gap-2 pb-2 text-xs leading-relaxed">
      <p>{report.searchNote}{report.model ? " · " + report.model : ""}</p>
      {#if report.summary}<p>{report.summary}</p>
      {:else if report.model}<p>No selection. The model reviewed release details only. Audio and video were not verified.</p>
      {:else if !report.leads.length}<p>No release passed the search and quality filters.</p>{/if}
      <ol class="list-inside list-decimal divide-y divide-border-subtle">
        {#each report.leads as lead}
          <li class="py-2 [overflow-wrap:anywhere]">
            <span class="text-sm text-text-primary">{lead.title}</span>
            <div>{lead.indexer} · {formatBytes(Number(lead.bytes))}{lead.seeders != null ? " · " + lead.seeders + " seeders" : ""}</div>
          </li>
        {/each}
      </ol>
    </div>
  </details>
{/if}
