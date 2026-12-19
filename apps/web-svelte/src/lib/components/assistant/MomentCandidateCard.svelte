<!--
  One ranked answer to "where does this happen": the episode, film or video, how strongly the
  evidence supports it, and each matching line with a button that plays from that moment.
-->
<script lang="ts">
  import { Play } from "@lucide/svelte";
  import { Badge, Button, cn } from "@prismedia/ui-svelte";
  import type { AssistantEvidenceView, MomentCandidate } from "$lib/api/generated/model";
  import { ASSISTANT_EVIDENCE_CONFIDENCE, ASSISTANT_EVIDENCE_KIND } from "$lib/api/generated/codes";
  import { resolveEntityHref } from "$lib/entities/entity-codes";
  import { episodeCode } from "$lib/entities/episode-playback";
  import { playEpisode } from "$lib/entities/play-episode";
  import { clock } from "$lib/assistant/assistant-messages";

  interface Props {
    candidate: MomentCandidate;
    rank: number;
    /** Called after navigation starts, so a full-screen chat can step aside. */
    onnavigate?: () => void;
  }

  let { candidate, rank, onnavigate }: Props = $props();

  const CONFIDENCE_LABELS: Record<string, string> = {
    [ASSISTANT_EVIDENCE_CONFIDENCE.strong]: "Strong match",
    [ASSISTANT_EVIDENCE_CONFIDENCE.likely]: "Likely",
    [ASSISTANT_EVIDENCE_CONFIDENCE.possible]: "Possible",
  };

  const href = $derived(resolveEntityHref(candidate.kind, candidate.entityId));
  const playable = $derived(candidate.owned && href?.startsWith("/videos/") === true);
  const code = $derived(episodeCode(numberOrNull(candidate.seasonNumber), numberOrNull(candidate.episodeNumber)));
  const title = $derived(stripSeriesPrefix(candidate.title, candidate.seriesTitle, code));
  const lines = $derived(candidate.evidence.filter((item) => item.kind !== ASSISTANT_EVIDENCE_KIND.title).slice(0, 3));

  function numberOrNull(value: number | string | null): number | null {
    return value === null ? null : Number(value);
  }

  /** Untidy file-derived titles repeat the series and code; show only what is new. */
  function stripSeriesPrefix(value: string, series: string | null, episode: string) {
    let result = value;
    if (series && result.toLowerCase().startsWith(series.toLowerCase())) result = result.slice(series.length);
    if (episode) result = result.replace(new RegExp(`^\\s*[-–:]?\\s*${episode}\\s*[-–:]?\\s*`, "i"), "");
    return result.replace(/^\s*[-–:]\s*/, "").trim() || value;
  }

  function play(seconds: number | string | null) {
    const at = seconds === null ? undefined : Number(seconds);
    void playEpisode(candidate.entityId, false, false, at);
    onnavigate?.();
  }

  function lineLabel(item: AssistantEvidenceView) {
    return item.kind === ASSISTANT_EVIDENCE_KIND.overview ? "Overview" : clock(item.startSeconds);
  }
</script>

<article class="rounded-md border border-border-subtle bg-surface-2 p-3" aria-label={`Result ${rank}: ${title}`}>
  <div class="flex items-start gap-3">
    <span class="font-mono text-mono-sm text-text-disabled">{rank}</span>
    <div class="min-w-0 flex-1">
      {#if candidate.seriesTitle}
        <p class="truncate text-mono-sm text-text-muted">
          {candidate.seriesTitle}{#if code}<span class="text-text-disabled"> · </span>{code}{/if}
        </p>
      {/if}
      {#if href}
        <a {href} class="line-clamp-2 font-heading text-sm font-semibold text-text-primary hover:underline" onclick={() => onnavigate?.()}>{title}</a>
      {:else}
        <p class="line-clamp-2 font-heading text-sm font-semibold text-text-primary">{title}</p>
      {/if}
    </div>
    <Badge variant={candidate.confidence === ASSISTANT_EVIDENCE_CONFIDENCE.strong ? "accent" : "default"} class="shrink-0">
      {CONFIDENCE_LABELS[candidate.confidence] ?? candidate.confidence}
    </Badge>
  </div>

  {#if lines.length}
    <ul class="mt-2.5 flex flex-col gap-1.5">
      {#each lines as line, index (`${line.kind}-${line.startSeconds}-${index}`)}
        <li class="flex items-start gap-2 text-sm">
          {#if playable && line.startSeconds !== null}
            <Button variant="ghost" size="xs" class="h-6 shrink-0 gap-1 px-1.5 font-mono text-text-muted"
              aria-label={`Play from ${clock(line.startSeconds)}`} onclick={() => play(line.startSeconds)}>
              <Play class="size-3" aria-hidden="true" />{clock(line.startSeconds)}
            </Button>
          {:else}
            <span class="h-6 shrink-0 px-1.5 font-mono text-mono-sm leading-6 text-text-disabled">{lineLabel(line)}</span>
          {/if}
          <q class={cn("min-w-0 pt-0.5 text-text-secondary", line.kind === ASSISTANT_EVIDENCE_KIND.overview && "line-clamp-2")}>{line.text}</q>
        </li>
      {/each}
    </ul>
  {/if}

  {#if !candidate.owned}
    <p class="mt-2 text-mono-sm text-text-muted">Not in your library</p>
  {:else if playable && candidate.bestMomentSeconds !== null}
    <div class="mt-2.5 flex">
      <Button size="sm" onclick={() => play(candidate.bestMomentSeconds)}>
        <Play class="size-3.5" aria-hidden="true" />Play from {clock(candidate.bestMomentSeconds)}
      </Button>
    </div>
  {/if}
</article>
