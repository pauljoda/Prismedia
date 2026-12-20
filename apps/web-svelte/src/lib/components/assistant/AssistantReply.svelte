<!--
  Renders one assistant reply from its UIMessage parts: the steps taken, ranked moments, the
  answer with citations, and the cited sources. Every quote and timestamp shown here was
  recorded by Prismedia's own tools; the model can only point at it.
-->
<script lang="ts">
  import { Play } from "@lucide/svelte";
  import { Ai, Button } from "@prismedia/ui-svelte";
  import type { AssistantEvidenceView, AssistantProposalView } from "$lib/api/generated/model";
  import { ASSISTANT_EVIDENCE_KIND, ASSISTANT_RUN_STATUS, ASSISTANT_TOOL_KIND } from "$lib/api/generated/codes";
  import {
    clock,
    dialogueLines,
    entityFacts,
    evidenceByRef,
    isRunActive,
    momentCandidates,
    providerCandidates,
    runData,
    seriesReport,
    splitCitations,
    toolView,
    type AssistantMessage,
    type AssistantPart,
    type AssistantToolView,
  } from "$lib/assistant/assistant-messages";
  import { playEpisode } from "$lib/entities/play-episode";
  import { resolveEntityHref } from "$lib/entities/entity-codes";
  import AssistantAnswer from "./AssistantAnswer.svelte";
  import AssistantArtwork from "./AssistantArtwork.svelte";
  import AssistantDialogue from "./AssistantDialogue.svelte";
  import AssistantEpisodeList from "./AssistantEpisodeList.svelte";
  import AssistantProposalCard from "./AssistantProposalCard.svelte";
  import AssistantSeriesCheck from "./AssistantSeriesCheck.svelte";
  import AssistantSteps, { type AssistantStepView } from "./AssistantSteps.svelte";
  import AssistantTitleResults from "./AssistantTitleResults.svelte";
  import AssistantWorking from "./AssistantWorking.svelte";
  import MissingEpisodeCard from "./MissingEpisodeCard.svelte";
  import MomentCandidateCard from "./MomentCandidateCard.svelte";

  interface Props {
    message: AssistantMessage;
    streaming: boolean;
    /** Approves or declines a proposal card. */
    decide: (id: string, approve: boolean) => Promise<AssistantProposalView>;
    /** Reverses an applied proposal. */
    undo?: (id: string) => Promise<AssistantProposalView>;
    onnavigate?: () => void;
    onfollowup?: (draft: string) => void;
  }

  let { message, streaming, decide, undo, onnavigate, onfollowup }: Props = $props();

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
  const toolRunning = $derived(message.parts.some((part) => toolView(part)?.state === "running"));
  const working = $derived(streaming && !hasText && !toolRunning && (run === null || isRunActive(run.status)));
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

  type Segment =
    | { type: "steps"; key: string; steps: AssistantStepView[] }
    | { type: "part"; key: string; part: AssistantPart };

  /** Consecutive steps fold into one line; their results follow it in order. */
  const segments = $derived.by(() => {
    const result: Segment[] = [];
    message.parts.forEach((part, index) => {
      const view = toolView(part);
      if (!view) {
        result.push({ type: "part", key: `${message.id}-${index}`, part });
        return;
      }
      // A proposal's own card says what was prepared; its step only shows while running or failed.
      if (PROPOSING_TOOLS.has(view.tool) && view.state === "done") return;
      const step: AssistantStepView = { view, label: toolLabel(view), detail: toolDetail(view), terms: toolTerms(view) };
      const last = result.at(-1);
      if (last?.type === "steps") last.steps.push(step);
      else result.push({ type: "steps", key: `${message.id}-steps-${index}`, steps: [step] });
    });
    return result;
  });
  /** The newest text part, which carries the streaming caret. */
  const lastTextIndex = $derived(message.parts.findLastIndex((part) => part.type === "text"));

  const PROPOSING_TOOLS: ReadonlySet<string> = new Set([
    ASSISTANT_TOOL_KIND.markWatched,
    ASSISTANT_TOOL_KIND.setFavorite,
    ASSISTANT_TOOL_KIND.rateTitles,
    ASSISTANT_TOOL_KIND.addToCollection,
    ASSISTANT_TOOL_KIND.requestTitles,
    ASSISTANT_TOOL_KIND.requestMissingEpisodes,
    ASSISTANT_TOOL_KIND.proposeAppAction,
    ASSISTANT_TOOL_KIND.proposeSetting,
  ]);

  const TOOL_LABELS: Record<string, string> = {
    [ASSISTANT_TOOL_KIND.searchMoments]: "Searched dialogue, overviews and titles",
    [ASSISTANT_TOOL_KIND.recallTitles]: "Checked titles from an earlier reply",
    [ASSISTANT_TOOL_KIND.findTitles]: "Looked up titles",
    [ASSISTANT_TOOL_KIND.getEntity]: "Read details",
    [ASSISTANT_TOOL_KIND.listChildren]: "Listed episodes",
    [ASSISTANT_TOOL_KIND.readTranscript]: "Read dialogue",
    [ASSISTANT_TOOL_KIND.searchProviderEpisodes]: "Checked the provider for missing episodes",
    [ASSISTANT_TOOL_KIND.listCollections]: "Listed your collections",
    [ASSISTANT_TOOL_KIND.markWatched]: "Prepared a watched change",
    [ASSISTANT_TOOL_KIND.setFavorite]: "Prepared a favorites change",
    [ASSISTANT_TOOL_KIND.rateTitles]: "Prepared a rating",
    [ASSISTANT_TOOL_KIND.addToCollection]: "Prepared a collection change",
    [ASSISTANT_TOOL_KIND.investigateSeries]: "Checked series coverage",
    [ASSISTANT_TOOL_KIND.requestMissingEpisodes]: "Prepared episode requests",
    [ASSISTANT_TOOL_KIND.requestTitles]: "Prepared a request",
    [ASSISTANT_TOOL_KIND.continueWatching]: "Checked what you’re watching",
    [ASSISTANT_TOOL_KIND.recentlyWatched]: "Checked what you watched recently",
    [ASSISTANT_TOOL_KIND.recentlyAdded]: "Checked what’s new",
    [ASSISTANT_TOOL_KIND.findSettings]: "Searched settings",
    [ASSISTANT_TOOL_KIND.proposeSetting]: "Prepared a setting change",
    [ASSISTANT_TOOL_KIND.findAppActions]: "Searched app actions",
    [ASSISTANT_TOOL_KIND.describeAppAction]: "Read how an action works",
    [ASSISTANT_TOOL_KIND.readApp]: "Read from the app",
    [ASSISTANT_TOOL_KIND.proposeAppAction]: "Prepared an app change",
  };

  /** Shelf reads that return titles. */
  const SHELF_TOOLS: ReadonlySet<string> = new Set([
    ASSISTANT_TOOL_KIND.continueWatching,
    ASSISTANT_TOOL_KIND.recentlyWatched,
    ASSISTANT_TOOL_KIND.recentlyAdded,
  ]);

  function count(value: number, noun: string) {
    return `${value} ${noun}${value === 1 ? "" : "s"}`;
  }

  /** App-action steps name the action they used. */
  function actionSummary(view: AssistantToolView) {
    const output = view.output as { summary?: unknown } | null | undefined;
    return typeof output?.summary === "string" ? output.summary : undefined;
  }

  function toolLabel(view: AssistantToolView) {
    const base = TOOL_LABELS[view.tool] ?? view.tool.replaceAll("_", " ");
    const input = view.input as { query?: string } | null | undefined;
    return input?.query ? `${base}: ${input.query}` : base;
  }

  function toolTerms(view: AssistantToolView) {
    const input = view.input as { terms?: unknown; query?: unknown } | null | undefined;
    if (Array.isArray(input?.terms)) return input.terms.filter((term): term is string => typeof term === "string");
    return [];
  }

  function toolDetail(view: AssistantToolView) {
    if (view.state === "error") return view.errorText ?? undefined;
    if (view.state !== "done") return undefined;
    if (view.tool === ASSISTANT_TOOL_KIND.searchMoments) return `${momentCandidates(view).length} found`;
    if (view.tool === ASSISTANT_TOOL_KIND.searchProviderEpisodes) return `${providerCandidates(view).length} missing`;
    if (view.tool === ASSISTANT_TOOL_KIND.findTitles) return `${entityFacts(view).length} found`;
    if (view.tool === ASSISTANT_TOOL_KIND.listChildren) return `${entityFacts(view).length} items`;
    if (view.tool === ASSISTANT_TOOL_KIND.readTranscript) return `${dialogueLines(view).length} lines`;
    if (SHELF_TOOLS.has(view.tool)) return count(entityFacts(view).length, "title");
    if (view.tool === ASSISTANT_TOOL_KIND.findSettings || view.tool === ASSISTANT_TOOL_KIND.findAppActions) return `${Array.isArray(view.output) ? view.output.length : 0} found`;
    if (view.tool === ASSISTANT_TOOL_KIND.describeAppAction || view.tool === ASSISTANT_TOOL_KIND.readApp) return actionSummary(view);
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
  {#each segments as segment (segment.key)}
    {#if segment.type === "steps"}
      <AssistantSteps steps={segment.steps} />
      {#each segment.steps as { view } (view.id)}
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
        {@const report = seriesReport(view)}
        {#if report}
          <AssistantSeriesCheck {report} {onnavigate} {onfollowup} />
        {/if}
        {@const facts = entityFacts(view)}
        {#if facts.length && view.tool === ASSISTANT_TOOL_KIND.listChildren}
          <AssistantEpisodeList items={facts} {onnavigate} />
        {:else if facts.length}
          <AssistantTitleResults items={facts} {onnavigate} />
        {/if}
        {@const lines = dialogueLines(view)}
        {#if lines.length}
          <AssistantDialogue {lines} {onnavigate} />
        {/if}
      {/each}
    {:else if segment.part.type === "text" && segment.part.text.trim()}
      <AssistantAnswer text={segment.part.text} {citationNumber} oncite={focusSource}
        streaming={streaming && message.parts.indexOf(segment.part) === lastTextIndex} />
    {:else if segment.part.type === "data-proposal"}
      <AssistantProposalCard proposal={segment.part.data} {decide} {undo} {onnavigate} />
    {:else if segment.part.type === "data-notice"}
      <p class="text-mono-sm text-text-muted">{segment.part.data.message}</p>
    {/if}
  {/each}

  {#if working}
    <AssistantWorking />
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
          {#if item.entityId}<AssistantArtwork entityId={item.entityId} src={item.imageUrl} class="mt-0.5 w-12" />{/if}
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
