import type { UIMessage } from "ai";
import type { AssistantActivityPage, AssistantEvidenceView, AssistantProposalView, AssistantSeriesScope, MomentCandidate, ProviderEpisodeCandidate } from "$lib/api/generated/model";
import { ASSISTANT_RUN_STATUS, ASSISTANT_TOOL_KIND, ENTITY_KIND, type AssistantRunStatusCode } from "$lib/api/generated/codes";
import { resolveEntityHref } from "$lib/entities/entity-codes";

/** Message metadata sent with the stream's first chunk. */
export interface AssistantMessageMetadata {
  conversationId?: string | null;
  runId?: string;
}

/** Progress and usage of the run behind a reply. */
export interface AssistantRunData {
  runId: string;
  status: AssistantRunStatusCode;
  message?: string | null;
  provider?: string | null;
  model?: string | null;
  modelCalls?: number | null;
  toolCalls?: number | null;
  inputTokens?: number | null;
  outputTokens?: number | null;
  egressSent?: string[] | null;
  estimatedUsd?: number | null;
  incomplete?: boolean;
  previous?: ChatSpend | null;
  usesChatGptPlan?: boolean;
}

/** Known spend for one conversation, including replies replaced by a retry. */
export interface ChatSpend {
  inputTokens: number;
  outputTokens: number;
  knownUsd: number;
  modelCalls?: number | null;
  planTokens?: number | null;
  usesChatGptPlan?: boolean;
  incomplete: boolean;
}

/** Each reply carries one cumulative snapshot, including any earlier attempts at that turn. */
export function chatSpend(messages: readonly AssistantMessage[]): ChatSpend {
  const total: ChatSpend = { inputTokens: 0, outputTokens: 0, knownUsd: 0, incomplete: false, modelCalls: 0, planTokens: 0 };
  for (const message of messages) {
    const run = runData(message);
    if (!run) continue;
    total.inputTokens += (run.inputTokens ?? 0) + (run.previous?.inputTokens ?? 0);
    total.outputTokens += (run.outputTokens ?? 0) + (run.previous?.outputTokens ?? 0);
    // Older retry receipts contain totals without a call count or a billing split.
    const prior = run.previous;
    total.modelCalls = total.modelCalls == null || (prior && prior.modelCalls == null)
      ? null : total.modelCalls + (run.modelCalls ?? 0) + (prior?.modelCalls ?? 0);
    total.planTokens = total.planTokens == null || (prior?.usesChatGptPlan && prior.planTokens == null)
      ? null : total.planTokens + (prior?.planTokens ?? 0)
        + (run.usesChatGptPlan ? (run.inputTokens ?? 0) + (run.outputTokens ?? 0) : 0);
    total.knownUsd += (run.estimatedUsd ?? 0) + (run.previous?.knownUsd ?? 0);
    if (run.usesChatGptPlan || run.previous?.usesChatGptPlan) total.usesChatGptPlan = true;
    total.incomplete ||= Boolean(run.previous?.incomplete || run.incomplete || (run.modelCalls && run.estimatedUsd == null && !run.usesChatGptPlan));
  }
  return total;
}

/** Custom data parts, keyed without their `data-` prefix. */
export type AssistantDataParts = {
  evidence: AssistantEvidenceView;
  run: AssistantRunData;
  notice: { message: string };
  proposal: AssistantProposalView;
};

export type AssistantMessage = UIMessage<AssistantMessageMetadata, AssistantDataParts>;
export type AssistantPart = AssistantMessage["parts"][number];

/** A tool step as rendered in the transcript. */
export interface AssistantToolView {
  id: string;
  tool: string;
  state: "running" | "done" | "error";
  input: unknown;
  output: unknown;
  errorText?: string;
}

const RUNNING_STATUSES: readonly string[] = [ASSISTANT_RUN_STATUS.queued, ASSISTANT_RUN_STATUS.running, ASSISTANT_RUN_STATUS.pausing];

/** True while a run can still produce output. */
export function isRunActive(status: string | null | undefined): boolean {
  return status != null && RUNNING_STATUSES.includes(status);
}

/** Reads a tool part into a view, or null when the part is not a tool step. */
export function toolView(part: AssistantPart): AssistantToolView | null {
  if (!part.type.startsWith("tool-")) return null;
  const tool = part as unknown as {
    type: string; toolCallId: string; state: string; input?: unknown; output?: unknown; errorText?: string;
  };
  return {
    id: tool.toolCallId,
    tool: tool.type.slice("tool-".length),
    state: tool.state === "output-available" ? "done" : tool.state === "output-error" ? "error" : "running",
    input: tool.input,
    output: tool.output,
    errorText: tool.errorText,
  };
}

/** A saved, structured receipt page. Only the history tool can supply these links. */
export function activityPage(view: AssistantToolView): AssistantActivityPage | null {
  if (view.tool !== ASSISTANT_TOOL_KIND.readActivity || view.state !== "done") return null;
  const page = view.output as AssistantActivityPage | null;
  return page && Array.isArray(page.items) && Array.isArray(page.counts) && typeof page.asOf === "string" ? page : null;
}

/** Moment candidates returned by a moment search step, best first. */
export function momentCandidates(view: AssistantToolView): MomentCandidate[] {
  if (view.tool !== ASSISTANT_TOOL_KIND.searchMoments || view.state !== "done") return [];
  const output = view.output as { candidates?: MomentCandidate[] } | null | undefined;
  return Array.isArray(output?.candidates) ? output.candidates : [];
}

/**
 * Facts about one Entity, as the catalog tools (find titles, read details, list episodes) return
 * them. Tool outputs are not part of the OpenAPI document, so this mirrors the server's
 * `AssistantEntityFacts` record; null fields are omitted on the wire.
 */
export interface AssistantEntityFacts {
  id: string;
  kind: string;
  title: string;
  parentId?: string | null;
  parentTitle?: string | null;
  seriesId?: string | null;
  seriesTitle?: string | null;
  seasonNumber?: number | null;
  episodeNumber?: number | null;
  absoluteNumber?: number | null;
  overview?: string | null;
  airDate?: string | null;
  owned: boolean;
  isWanted: boolean;
  childCount: number;
  alternativeTitles?: string[];
  details?: { year?: number | null; minutes?: number | null; pages?: number | null } | null;
}

/** Totals for one stretch of days, as the statistics step returns them. */
interface AssistantStatsPeriod {
  viewingSeconds: number;
  listeningSeconds: number;
  readingSeconds: number;
  top: { id: string; kind: string; title: string; seconds: number }[];
}

/** What the person watched, listened to and read. Mirrors the server's statistics tool output. */
export interface AssistantStatsView {
  from: string;
  to: string;
  current: AssistantStatsPeriod;
  before?: AssistantStatsPeriod | null;
}

/** Totals from a statistics step. */
export function libraryStats(view: AssistantToolView): AssistantStatsView | null {
  if (view.tool !== ASSISTANT_TOOL_KIND.readStats || view.state !== "done") return null;
  const output = view.output as AssistantStatsView | null | undefined;
  return Array.isArray(output?.current?.top) ? output : null;
}

/** Catalog steps whose output is a list of Entities. */
const ENTITY_LIST_TOOLS: ReadonlySet<string> = new Set([
  ASSISTANT_TOOL_KIND.findTitles,
  ASSISTANT_TOOL_KIND.browseLibrary,
  ASSISTANT_TOOL_KIND.listChildren,
  ASSISTANT_TOOL_KIND.continueWatching,
  ASSISTANT_TOOL_KIND.recentlyWatched,
  ASSISTANT_TOOL_KIND.recentlyAdded,
]);

/**
 * Entities a catalog step returned: titles found, one Entity read, children listed, or a shelf
 * such as what the person is watching.
 */
export function entityFacts(view: AssistantToolView): AssistantEntityFacts[] {
  if (view.state !== "done") return [];
  if (view.tool === ASSISTANT_TOOL_KIND.getEntity) {
    const output = view.output as AssistantEntityFacts | null | undefined;
    return output && typeof output === "object" && "id" in output ? [output] : [];
  }
  if (!ENTITY_LIST_TOOLS.has(view.tool)) return [];
  return Array.isArray(view.output) ? (view.output as AssistantEntityFacts[]) : [];
}

/**
 * Titles and pages of everything a reply's steps and cards named, by lowercase id. Only these may
 * become links, so a made-up id in the text stays plain text.
 */
export function namedEntities(message: AssistantMessage): Map<string, { title: string; href: string | undefined }> {
  const found = new Map<string, { title: string; href: string | undefined }>();
  const add = (id: string, kind: string, title: string) => found.set(id.toLowerCase(), { title, href: resolveEntityHref(kind, id) });
  for (const part of message.parts) {
    if (part.type === "data-proposal") for (const target of part.data.targets) add(target.entityId, target.kind, target.title);
    const view = toolView(part);
    if (!view) continue;
    const report = seriesReport(view);
    if (report) add(report.scope.seriesId, ENTITY_KIND.videoSeries, report.title);
    for (const item of activityPage(view)?.items ?? []) if (item.entityId && item.kind) add(item.entityId, item.kind, item.title);
    for (const item of libraryStats(view)?.current.top ?? []) add(item.id, item.kind, item.title);
    for (const item of entityFacts(view)) add(item.id, item.kind, item.title);
    for (const candidate of momentCandidates(view)) add(candidate.entityId, candidate.kind, candidate.title);
  }
  return found;
}

/** Dialogue lines a transcript read returned, in order. */
export function dialogueLines(view: AssistantToolView): AssistantEvidenceView[] {
  if (view.tool !== ASSISTANT_TOOL_KIND.readTranscript || view.state !== "done") return [];
  return Array.isArray(view.output) ? (view.output as AssistantEvidenceView[]) : [];
}

/** Missing episodes a provider cross-check returned, best first. */
export function providerCandidates(view: AssistantToolView): ProviderEpisodeCandidate[] {
  if (view.tool !== ASSISTANT_TOOL_KIND.searchProviderEpisodes || view.state !== "done") return [];
  const output = view.output as { candidates?: ProviderEpisodeCandidate[] } | null | undefined;
  return Array.isArray(output?.candidates) ? output.candidates : [];
}

/** Evidence recorded during a reply, by reference. */
export function evidenceByRef(message: AssistantMessage): Map<string, AssistantEvidenceView> {
  const evidence = new Map<string, AssistantEvidenceView>();
  for (const part of message.parts) {
    if (part.type === "data-evidence") evidence.set(part.data.ref, part.data);
  }
  return evidence;
}

/** The run part of a reply, if any. */
export function runData(message: AssistantMessage): AssistantRunData | null {
  const part = message.parts.find((candidate) => candidate.type === "data-run");
  return part?.type === "data-run" ? part.data : null;
}

/**
 * File-derived episode titles often repeat the series and code ("Show - S01E02 - Title"); this
 * keeps only the part that is new, or the whole title when nothing is left.
 */
export function episodeTitle(title: string, seriesTitle: string | null | undefined, code: string): string {
  let result = title;
  if (seriesTitle && result.toLowerCase().startsWith(seriesTitle.toLowerCase())) result = result.slice(seriesTitle.length);
  if (code) result = result.replace(new RegExp(`^\\s*[-–:]?\\s*${code}\\s*[-–:]?\\s*`, "i"), "");
  return result.replace(/^\s*[-–:]\s*/, "").trim() || title;
}

/** Whole-second clock for a timestamp, such as 1:04 or 1:02:03. */
export function clock(seconds: number | string | null | undefined): string {
  const value = Math.max(0, Math.floor(Number(seconds ?? 0)));
  const hours = Math.floor(value / 3600);
  const minutes = Math.floor((value % 3600) / 60);
  const secs = String(value % 60).padStart(2, "0");
  return hours > 0 ? `${hours}:${String(minutes).padStart(2, "0")}:${secs}` : `${minutes}:${secs}`;
}

/** Splits answer text into plain runs and citation groups like `[e1, e2]`. */
export function splitCitations(text: string): ({ text: string } | { refs: string[] })[] {
  const pieces: ({ text: string } | { refs: string[] })[] = [];
  const pattern = /\[(e\d+(?:\s*,\s*e\d+)*)\]/g;
  let last = 0;
  for (const match of text.matchAll(pattern)) {
    if (match.index > last) pieces.push({ text: text.slice(last, match.index) });
    pieces.push({ refs: match[1].split(",").map((ref) => ref.trim()) });
    last = match.index + match[0].length;
  }
  if (last < text.length) pieces.push({ text: text.slice(last) });
  return pieces;
}

/** A series check comes through the tool stream. Optional numbers are omitted when unknown. */
export interface AssistantSeriesReport {
  scope: Pick<AssistantSeriesScope, "seriesId"> & Partial<Pick<AssistantSeriesScope, "seasonNumber">>;
  title: string;
  total: number;
  attached: number;
  checkedActivity: boolean;
  findings: {
    id: string;
    title: string;
    season?: number;
    episode?: number;
    attached: boolean;
    eligible: boolean;
    notes: string[];
  }[];
}

/** Only a completed investigation can display a report. */
export function seriesReport(view: AssistantToolView): AssistantSeriesReport | null {
  if (view.tool !== ASSISTANT_TOOL_KIND.investigateSeries || view.state !== "done") return null;
  const report = view.output as AssistantSeriesReport | null;
  return report?.scope?.seriesId && Array.isArray(report.findings) ? report : null;
}

/** Human-readable activity in chat and in the task history. */
export const TOOL_LABELS: Record<string, string> = {
  [ASSISTANT_TOOL_KIND.searchMoments]: "Searched dialogue, overviews and titles",
  [ASSISTANT_TOOL_KIND.readActivity]: "Checked AI activity",
  [ASSISTANT_TOOL_KIND.recallTitles]: "Checked titles from an earlier reply",
  [ASSISTANT_TOOL_KIND.findTitles]: "Looked up titles",
  [ASSISTANT_TOOL_KIND.browseLibrary]: "Browsed your library",
  [ASSISTANT_TOOL_KIND.readStats]: "Added up your activity",
  [ASSISTANT_TOOL_KIND.getEntity]: "Read details",
  [ASSISTANT_TOOL_KIND.listChildren]: "Listed contents",
  [ASSISTANT_TOOL_KIND.readTranscript]: "Read dialogue",
  [ASSISTANT_TOOL_KIND.searchProviderEpisodes]: "Checked the provider for missing episodes",
  [ASSISTANT_TOOL_KIND.listCollections]: "Listed your collections",
  [ASSISTANT_TOOL_KIND.markWatched]: "Prepared a watched change",
  [ASSISTANT_TOOL_KIND.setFavorite]: "Prepared a favorites change",
  [ASSISTANT_TOOL_KIND.rateTitles]: "Prepared a rating",
  [ASSISTANT_TOOL_KIND.addToCollection]: "Prepared a collection change",
  [ASSISTANT_TOOL_KIND.removeFromCollection]: "Prepared a collection change",
  [ASSISTANT_TOOL_KIND.editDetails]: "Prepared a correction",
  [ASSISTANT_TOOL_KIND.investigateSeries]: "Checked series coverage",
  [ASSISTANT_TOOL_KIND.requestMissingEpisodes]: "Prepared episode requests",
  [ASSISTANT_TOOL_KIND.requestTitles]: "Prepared a request",
  [ASSISTANT_TOOL_KIND.findProviderTitles]: "Looked up provider titles",
  [ASSISTANT_TOOL_KIND.requestProviderTitle]: "Prepared a request",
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
