import { IDENTIFY_QUEUE_STATE } from "$lib/api/generated/codes";
import { labelForEntityKind } from "$lib/entities/entity-codes";
import type { PluginProvider } from "$lib/api/identify-types";
import type { IdentifyQueueItem } from "./identify-store.svelte";

export function canAcceptProposal(item: IdentifyQueueItem): boolean {
  return item.state === IDENTIFY_QUEUE_STATE.proposal && Boolean(item.proposal) && !item.cascadeRunning;
}

export function canReviewItem(item: IdentifyQueueItem): boolean {
  return (item.state === IDENTIFY_QUEUE_STATE.proposal && Boolean(item.proposal)) ||
    (item.state === IDENTIFY_QUEUE_STATE.search && item.candidates.length > 0);
}

export const queueScopes = {
  all: "All",
  matches: "Ready",
  decisions: "Needs a match",
  progress: "In progress",
  errors: "Errors",
} as const;

export type QueueScope = keyof typeof queueScopes;

function scopeFor(item: IdentifyQueueItem): Exclude<QueueScope, "all"> {
  if (item.state === IDENTIFY_QUEUE_STATE.error) return "errors";
  if (canAcceptProposal(item)) return "matches";
  if (item.state === IDENTIFY_QUEUE_STATE.search) return "decisions";
  return "progress";
}

/** Counts describe the text search across the active queue, before narrowing by status. */
export function filterQueue(queue: IdentifyQueueItem[], providers: PluginProvider[], search: string, scope: QueueScope) {
  const terms = search.toLocaleLowerCase().trim().split(/\s+/).filter(Boolean);
  const names = new Map(providers.map(provider => [provider.id, provider.name]));
  const counts = new Map<QueueScope, number>();
  const visible = queue.filter(item => {
    if (terms.length) {
      const values = [
        item.title, item.proposal?.patch?.title, item.provider, item.provider && names.get(item.provider),
        labelForEntityKind(item.entityKind), ...item.candidates.map(candidate => candidate.title),
      ].join(" ").toLocaleLowerCase();
      if (!terms.every(term => values.includes(term))) return false;
    }
    const status = scopeFor(item);
    counts.set(status, (counts.get(status) ?? 0) + 1);
    counts.set("all", (counts.get("all") ?? 0) + 1);
    return scope === "all" || status === scope;
  });
  const options = (Object.keys(queueScopes) as QueueScope[])
    .filter(key => key === "all" || key === scope || counts.has(key))
    .map(value => ({ value, label: queueScopes[value], count: counts.get(value) ?? 0 }));
  return { visible, options };
}
