<script lang="ts">
  import { Button, Select } from "@prismedia/ui-svelte";
  import type { SeriesAssessment, EpisodeAssessment } from "$lib/api/generated/model";
  import { ENTITY_KIND, resolveEntityHref } from "$lib/entities/entity-codes";
  import { numberValue } from "$lib/utils/format";
  import { episodeCode } from "$lib/entities/episode-playback";

  let { assessment, refresh, expanded = $bindable(false) }: { assessment: SeriesAssessment; refresh: () => void; expanded?: boolean } = $props();

  const categories = [
    { label: "All episodes", matches: (_: EpisodeAssessment) => true },
    { label: "Upgrade searches", matches: (row: EpisodeAssessment) => row.episode.canSearch },
    { label: "Missing", matches: (row: EpisodeAssessment) => row.episode.missing },
    { label: "Flagged", matches: (row: EpisodeAssessment) => row.needsReview },
  ];
  let filter = $state(categories[0].label);
  let limit = $state(12);
  const rows = $derived(assessment.episodes);
  const searches = $derived(rows.filter(row => row.episode.canSearch).length);
  const requests = $derived(rows.filter(row => row.episode.canRequest).length);
  const flags = $derived(rows.filter(row => row.needsReview).length);
  const priority = (row: EpisodeAssessment) => row.episode.canSearch || row.episode.canRequest ? 0 : row.needsReview ? 1 : 2;
  const shown = $derived(rows.filter(categories.find(item => item.label === filter)!.matches)
    .sort((a, b) => priority(a) - priority(b)));
</script>

<details bind:open={expanded} class="min-w-0 text-sm">
  <summary class="cursor-pointer text-text-secondary">
    <span class="font-medium text-text-primary">{rows.length} {rows.length === 1 ? "episode" : "episodes"}</span>
    <span class="mx-2 text-text-muted">·</span><span>{searches} {searches === 1 ? "search" : "searches"}</span>
    {#if requests} · {requests} {requests === 1 ? "request" : "requests"}{/if}
    {#if flags} · {flags} flagged{/if}
  </summary>
  <div class="mt-3 flex flex-wrap items-center justify-between gap-2">
    <div class="w-48">
      <Select ariaLabel="Filter assessment" options={categories.map(item => ({ label: item.label, value: item.label }))}
        value={filter} onchange={value => { filter = value; limit = 12; }} />
    </div>
    <Button size="sm" variant="ghost" onclick={refresh}>Check again</Button>
  </div>
  <p class="my-2 text-xs leading-relaxed text-text-muted">{assessment.attached} of {assessment.total} attached. Based on local records and track labels. Playback and spoken language are unverified.</p>
  {#each shown.slice(0, limit) as row (row.episode.episodeId)}
    {@const item = row.episode}
    <div class="grid min-w-0 gap-x-3 gap-y-1 border-t border-border-subtle py-3 sm:grid-cols-[5rem_minmax(0,1fr)_auto]">
      <span class="font-mono text-xs text-text-muted">{episodeCode(numberValue(item.season), numberValue(item.episode))}</span>
      <div class="min-w-0">
        <a href={resolveEntityHref(ENTITY_KIND.videoEpisode, item.episodeId)} class="break-words font-medium hover:underline">{item.title}</a>
        <p class="my-1 flex flex-wrap gap-x-2 text-xs text-text-muted">
          {#if item.source}<span>{item.source}</span>{/if}
          {#if row.measurements}<span>{row.measurements}</span>{/if}
        </p>
        <p class="text-xs leading-relaxed text-text-secondary">{item.reasons.join(" · ")}</p>
      </div>
      <span class="text-xs font-medium text-text-secondary">{item.canSearch ? "Search" : item.canRequest ? "Request" : row.needsReview ? "Review" : "No change"}</span>
    </div>
  {:else}
    <p class="py-3 text-text-secondary">No episodes in this view.</p>
  {/each}
  {#if shown.length > limit}
    <Button variant="ghost" size="sm" onclick={() => limit += 24}>Show more episodes</Button>
  {/if}
</details>
