import type { AssistantProposalView, AssistantProviderTitle, ProviderRequestTarget } from "$lib/api/generated/model";
import { ASSISTANT_TOOL_KIND, REQUEST_MEDIA_KIND } from "$lib/api/generated/codes";
import { REQUEST_KIND_LABELS } from "$lib/requests/request-helpers";
import type { AssistantToolView } from "./assistant-messages";

/** The plugin behind a card, for its logo. */
export interface CardProvider {
  id: string;
  name: string;
}

const PLUGIN_ROUTE = /^\/api\/plugins\/([^/?#]+)/;

/**
 * The provider a proposed change goes to, or null when it only touches Prismedia. App commands carry it
 * in their body or route, so cards saved before provider requests existed get their logo too.
 */
export function proposalProvider(proposal: AssistantProposalView): CardProvider | null {
  const title = proposal.values.provider?.title;
  if (title) return { id: title.request.pluginId, name: title.providerName };
  const command = proposal.values.command;
  if (!command) return null;
  const body = command.body as { pluginId?: unknown } | null | undefined;
  const id = typeof body?.pluginId === "string" && body.pluginId ? body.pluginId : PLUGIN_ROUTE.exec(command.path)?.[1];
  return id ? { id, name: id } : null;
}

/** Titles a provider lookup returned, in order. */
export function providerTitles(view: AssistantToolView): AssistantProviderTitle[] {
  if (view.tool !== ASSISTANT_TOOL_KIND.findProviderTitles || view.state !== "done") return [];
  const output = view.output as { titles?: AssistantProviderTitle[] } | null | undefined;
  return Array.isArray(output?.titles) ? output.titles : [];
}

/** The request page for one exact provider record, where seasons, editions and options can be chosen. */
export function requestReviewHref(target: ProviderRequestTarget): string {
  const query = new URLSearchParams({ plugin: target.pluginId, namespace: target.namespace });
  return `/request/${encodeURIComponent(target.kind)}/${encodeURIComponent(target.value)}?${query.toString()}`;
}

/** What identifies a provider title besides its name. */
export function providerTitleFacts(title: AssistantProviderTitle): string[] {
  const count = Number(title.itemCount ?? 0);
  return [
    REQUEST_KIND_LABELS[title.request.kind] ?? title.request.kind,
    title.creator ?? "",
    title.year == null ? "" : String(title.year),
    count > 0 && title.itemNoun ? `${count} ${count === 1 || title.itemNoun.endsWith("s") ? title.itemNoun : `${title.itemNoun}s`}` : "",
  ].filter(Boolean);
}

const SQUARE_KINDS: ReadonlySet<string> = new Set([REQUEST_MEDIA_KIND.album, REQUEST_MEDIA_KIND.artist, REQUEST_MEDIA_KIND.track]);

/** Cover shape for a kind: music covers are square, everything else is a poster. */
export function providerArtworkShape(title: AssistantProviderTitle): "square" | "poster" {
  return SQUARE_KINDS.has(title.request.kind) ? "square" : "poster";
}
