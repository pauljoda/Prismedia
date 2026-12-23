<script lang="ts">
  import { Button, Meter } from "@prismedia/ui-svelte";
  import { ENTITY_KIND } from "$lib/api/generated/codes";
  import { episodeTitle, type AssistantSeriesReport } from "$lib/assistant/assistant-messages";
  import { resolveEntityHref } from "$lib/entities/entity-codes";
  import { episodeCode } from "$lib/entities/episode-playback";

  interface Props {
    report: AssistantSeriesReport;
    onnavigate?: () => void;
    onfollowup?: (draft: string) => void;
  }

  let { report, onnavigate, onfollowup }: Props = $props();
  const page = 6;
  let limit = $state(page);
  const season = $derived(report.scope.seasonNumber);
  const eligible = $derived(report.findings.filter((item) => item.eligible));
  const remaining = $derived(report.findings.length - limit);
  const scope = $derived(season == null ? "All seasons" : Number(season) === 0 ? "Specials" : `Season ${season}`);

  function prepare() {
    const codes = eligible.map((item) => episodeCode(item.season ?? null, item.episode ?? null));
    onfollowup?.(`Recheck the series in your last report (${scope}). Prepare a request for only these episodes if still eligible: ${codes.join(", ")}.`);
  }
</script>

<section class="overflow-hidden rounded-md border border-border-subtle bg-surface-2" aria-label="Series check">
  <header class="space-y-2 px-3 py-2.5">
    <div class="flex items-baseline justify-between gap-2">
      <a href={resolveEntityHref(ENTITY_KIND.videoSeries, report.scope.seriesId)} onclick={() => onnavigate?.()}
        class="min-w-0 truncate font-heading text-sm font-semibold text-text-primary hover:underline">{report.title}</a>
      <span class="shrink-0 text-mono-sm text-text-muted">{scope}</span>
    </div>
    {#if report.total}
      <Meter value={100 * report.attached / report.total} label="Episodes with a source attached" />
      <p class="text-sm text-text-secondary">{report.attached} of {report.total} with a source · {report.total - report.attached} missing</p>
      <p class="text-mono-sm text-text-muted">
        {report.checkedActivity ? `${eligible.length} ready to request after activity checks` : "Download activity not checked"}
      </p>
      <p class="text-mono-sm text-text-muted">Catalog records only. Files and playback haven’t been verified.</p>
    {:else}
      <p class="text-sm text-text-secondary">No visible episodes in this part of the catalog.</p>
    {/if}
  </header>
  {#if report.findings.length}
    <ol class="max-h-80 divide-y divide-border-subtle overflow-y-auto border-t border-border-subtle">
      {#each report.findings.slice(0, limit) as item (item.id)}
        {@const code = episodeCode(item.season ?? null, item.episode ?? null)}
        <li class="flex items-baseline gap-2.5 px-3 py-2">
          <span class="w-14 shrink-0 tabular-nums text-mono-sm text-text-muted">{code || "?"}</span>
          <div class="min-w-0">
            <a href={resolveEntityHref(ENTITY_KIND.videoEpisode, item.id)} class="block truncate text-sm text-text-primary hover:underline"
              onclick={() => onnavigate?.()}>{episodeTitle(item.title, report.title, code)}</a>
            <p class="text-mono-sm text-text-muted">{item.attached ? "Attached" : "Missing"} · {item.notes.join(" · ")}</p>
          </div>
        </li>
      {/each}
    </ol>
    {#if report.findings.length > page}
      <Button variant="ghost" size="xs" class="w-full rounded-none border-t border-border-subtle" aria-expanded={limit > page}
        onclick={() => (limit = remaining > 0 ? limit + 25 : page)}>
        {remaining > 0 ? `Show ${Math.min(remaining, 25)} more of ${report.findings.length}` : "Show fewer"}
      </Button>
    {/if}
  {/if}
  {#if onfollowup && report.checkedActivity && eligible.length}
    <footer class="border-t border-border-subtle px-3 py-2">
      {#if eligible.length <= 50}
        <Button size="sm" variant="secondary" onclick={prepare}>Draft a request for {eligible.length} {eligible.length === 1 ? "episode" : "episodes"}</Button>
      {:else}
        <p class="text-sm text-text-secondary">Choose a season or up to 50 episodes for a request.</p>
      {/if}
    </footer>
  {/if}
</section>
