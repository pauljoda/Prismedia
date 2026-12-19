<!--
  Renders one assistant reply from its UIMessage parts: the steps taken, ranked moments, the
  answer with citations, and the cited sources. Every quote and timestamp shown here was
  recorded by Prismedia's own tools; the model can only point at it.
-->
<script lang="ts">
  import { Play } from "@lucide/svelte";
  import { Ai, Button } from "@prismedia/ui-svelte";
  import type { AssistantEvidenceView } from "$lib/api/generated/model";
  import { ASSISTANT_EVIDENCE_KIND, ASSISTANT_RUN_STATUS, ASSISTANT_TOOL_KIND } from "$lib/api/generated/codes";
  import {
    clock,
    evidenceByRef,
    isRunActive,
    momentCandidates,
    providerCandidates,
    runData,
    splitCitations,
    toolView,
    type AssistantMessage,
    type AssistantToolView,
  } from "$lib/assistant/assistant-messages";
  import { playEpisode } from "$lib/entities/play-episode";
  import { resolveEntityHref } from "$lib/entities/entity-codes";
  import AssistantAnswer from "./AssistantAnswer.svelte";
  import MissingEpisodeCard from "./MissingEpisodeCard.svelte";
  import MomentCandidateCard from "./MomentCandidateCard.svelte";

  interface Props {
    message: AssistantMessage;
    streaming: boolean;
    onnavigate?: () => void;
  }

  let { message, streaming, onnavigate }: Props = $props();

  const evidence = $derived(evidenceByRef(message));
  const run = $derived(runData(message));
  const cited = $derived.by(() => {
    const refs: string[] = [];
    for (const part of message.parts) {
      if (part.type !== "text") continue;
      for (const piece of splitCitations(part.text)) {
        if ("refs" in piece) for (const ref of piece.refs) if (evidence.has(ref) && !refs.includes(ref)) refs.push(ref);
      }
    }
    return refs;
  });
  const hasText = $derived(message.parts.some((part) => part.type === "text" && part.text.trim().length > 0));
  const working = $derived(streaming && !hasText && (run === null || isRunActive(run.status)));
  /** Titles and routes of Entities found by search, for labelling cited sources. */
  const entities = $derived.by(() => {
    const found = new Map<string, { title: string; href: string | undefined }>();
    for (const part of message.parts) {
      const view = toolView(part);
      if (!view) continue;
      for (const candidate of momentCandidates(view)) {
        found.set(candidate.entityId, { title: candidate.title, href: resolveEntityHref(candidate.kind, candidate.entityId) });
      }
    }
    return found;
  });

  const TOOL_LABELS: Record<string, string> = {
    [ASSISTANT_TOOL_KIND.searchMoments]: "Searched dialogue, overviews and titles",
    [ASSISTANT_TOOL_KIND.findTitles]: "Looked up titles",
    [ASSISTANT_TOOL_KIND.getEntity]: "Read details",
    [ASSISTANT_TOOL_KIND.listChildren]: "Listed episodes",
    [ASSISTANT_TOOL_KIND.readTranscript]: "Read dialogue",
    [ASSISTANT_TOOL_KIND.searchProviderEpisodes]: "Checked the provider for missing episodes",
  };

  function toolLabel(view: AssistantToolView) {
    const base = TOOL_LABELS[view.tool] ?? view.tool.replaceAll("_", " ");
    const input = view.input as { terms?: string[]; question?: string; query?: string } | null | undefined;
    const subject = input?.terms?.join(", ") ?? input?.query;
    return subject ? `${base}: ${subject}` : base;
  }

  function toolDetail(view: AssistantToolView) {
    if (view.state === "error") return view.errorText ?? undefined;
    if (view.state !== "done") return undefined;
    if (view.tool === ASSISTANT_TOOL_KIND.searchMoments) return `${momentCandidates(view).length} found`;
    if (view.tool === ASSISTANT_TOOL_KIND.searchProviderEpisodes) return `${providerCandidates(view).length} missing`;
    return undefined;
  }

  function citationNumber(ref: string) {
    const index = cited.indexOf(ref);
    return index === -1 ? null : index + 1;
  }

  function focusSource(ref: string) {
    const element = document.getElementById(sourceId(ref));
    element?.scrollIntoView({ block: "nearest", behavior: "smooth" });
    element?.focus({ preventScroll: true });
  }

  function sourceId(ref: string) {
    return `assistant-source-${message.id}-${ref}`;
  }

  /** Dialogue sources play from their line when the Entity opens in the video player. */
  function sourceTime(item: AssistantEvidenceView) {
    if (item.kind !== ASSISTANT_EVIDENCE_KIND.subtitleCue || item.startSeconds === null || !item.entityId) return null;
    const href = entities.get(item.entityId)?.href;
    return href === undefined || href.startsWith("/videos/") ? Number(item.startSeconds) : null;
  }
</script>

<Ai.ChatMessage from="assistant">
  {#each message.parts as part, index (`${message.id}-${index}`)}
    {@const view = toolView(part)}
    {#if view}
      <Ai.ToolStep label={toolLabel(view)} status={view.state} detail={toolDetail(view)} />
      {@const candidates = momentCandidates(view)}
      {#if candidates.length}
        <div class="flex flex-col gap-2">
          {#each candidates as candidate, rank (candidate.entityId)}
            <MomentCandidateCard {candidate} rank={rank + 1} {onnavigate} />
          {/each}
        </div>
      {/if}
      {@const missing = providerCandidates(view)}
      {#if missing.length}
        <div class="flex flex-col gap-2">
          {#each missing as candidate, rank (`${candidate.seasonNumber}-${candidate.episodeNumber}`)}
            <MissingEpisodeCard {candidate} rank={rank + 1} {onnavigate} />
          {/each}
        </div>
      {/if}
    {:else if part.type === "text" && part.text.trim()}
      <AssistantAnswer text={part.text} {citationNumber} oncite={focusSource} />
    {:else if part.type === "data-notice"}
      <p class="text-mono-sm text-text-muted">{part.data.message}</p>
    {/if}
  {/each}

  {#if working}
    <Ai.ToolStep label="Working" status="running" />
  {/if}

  {#if run?.status === ASSISTANT_RUN_STATUS.failed}
    <p class="rounded-sm border border-error-muted px-3 py-2 text-sm text-error-text" role="alert">{run.message ?? "The assistant stopped."}</p>
  {:else if run?.status === ASSISTANT_RUN_STATUS.cancelled}
    <p class="text-mono-sm text-text-muted">Stopped</p>
  {/if}

  {#if cited.length}
    <section aria-label="Sources" class="flex flex-col gap-1 border-t border-border-subtle pt-2.5">
      {#each cited as ref, index (ref)}
        {@const item = evidence.get(ref)!}
        {@const at = sourceTime(item)}
        <div id={sourceId(ref)} tabindex="-1" class="flex items-start gap-2 rounded-xs text-sm focus:outline-none focus-visible:shadow-focus-accent">
          <span class="w-5 shrink-0 pt-0.5 text-right font-mono text-mono-sm text-text-disabled">{index + 1}</span>
          <div class="min-w-0 flex-1">
            <q class="text-text-secondary">{item.text}</q>
            {#if item.entityId && entities.get(item.entityId)}
              <span class="block truncate text-mono-sm text-text-muted">{entities.get(item.entityId)?.title}</span>
            {/if}
          </div>
          {#if at !== null && item.entityId}
            <Button variant="ghost" size="xs" class="h-6 shrink-0 gap-1 px-1.5 font-mono text-text-muted"
              aria-label={`Play from ${clock(at)}`}
              onclick={() => { void playEpisode(item.entityId!, false, false, at); onnavigate?.(); }}>
              <Play class="size-3" aria-hidden="true" />{clock(at)}
            </Button>
          {/if}
        </div>
      {/each}
    </section>
  {/if}
</Ai.ChatMessage>
