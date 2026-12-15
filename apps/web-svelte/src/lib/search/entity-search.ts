import { fetchEntities, type EntityCard, type EntityListResponse } from "$lib/api/entities";
import { ENTITY_LIST_SORT } from "$lib/api/generated/codes";
import type { ListEntitiesParams } from "$lib/api/generated/model";
import {
  ENTITY_ENGAGEMENT_MODE,
  ENTITY_KIND_DEFINITIONS,
  ENTITY_KINDS_EXPANDING_RELATED_SEARCH_RESULTS,
  labelForEntityKind,
} from "$lib/entities/entity-codes";
import { resolveEntityHref } from "$lib/entities/entity-routes";
import { activeSearchFilters, hasSearchCriteria, type SearchCriteria } from "./search-url";
import {
  ALL_SEARCH_KINDS,
  type SearchEntityKind,
  type SearchRelatedEntity,
  type SearchResponse,
  type SearchResultGroup,
  type SearchResultItem,
  type SearchContinuation,
  type SearchPageRequest,
} from "./models";

const DEFAULT_DIRECT_LIMIT = 80;
const DEFAULT_RELATED_SOURCE_LIMIT = 4;
const DEFAULT_RELATED_LIMIT_PER_SOURCE = 30;

const RELATIONSHIP_SOURCE_KINDS = new Set<SearchEntityKind>(
  ENTITY_KINDS_EXPANDING_RELATED_SEARCH_RESULTS,
);

export type EntitySearchFetcher = (params?: ListEntitiesParams) => Promise<EntityListResponse>;

export interface EntitySearchOptions extends SearchCriteria {
  hideNsfw?: boolean;
  /** Publish usable title matches while related results load. Only the final result is pageable. */
  onDirectResults?: (partial: SearchResponse) => void;
  directLimit?: number;
  relatedSourceLimit?: number;
  relatedLimitPerSource?: number;
  includeRelated?: boolean;
  signal?: AbortSignal;
  fetcher?: EntitySearchFetcher;
}

/** Apply the same discovery scope to title and relationship results, including later pages. */
function resultFilters(continuation: SearchContinuation, hideNsfw?: boolean): ListEntitiesParams {
  return {
    ...continuation.filters,
    kind: continuation.kinds.join(","),
    sort: ENTITY_LIST_SORT.relevance,
    hideNsfw,
    ratingMin: continuation.minRating,
  };
}

/** Search titles first, then expand the matching people, studios and tags within a bounded budget. */
export async function searchEntities(options: EntitySearchOptions): Promise<SearchResponse> {
  const trimmed = options.query.trim();
  const startedAt = performance.now();
  const fetcher: EntitySearchFetcher = options.fetcher ?? (params => fetchEntities(params, { signal: options.signal }));
  const filters = activeSearchFilters(options.filters);
  // A person can explain an unstarted film, but cannot be unstarted themselves.
  // An empty intersection must stop here since an empty API kind filter means all kinds.
  const kinds = [...new Set(options.kinds ?? ALL_SEARCH_KINDS)].filter(
    kind => !filters.status || ENTITY_KIND_DEFINITIONS[kind].engagementMode !== ENTITY_ENGAGEMENT_MODE.none,
  );
  if (!hasSearchCriteria({ query: trimmed, kinds, minRating: options.minRating, filters })) {
    return toSearchResponse(trimmed, startedAt, [], kinds);
  }

  const continuation: SearchContinuation = {
    requests: [], expandedSourceIds: [], kinds, minRating: options.minRating ?? undefined, filters,
    includeRelated: !!trimmed && options.includeRelated !== false && options.relatedSourceLimit !== 0,
    relatedLimit: options.relatedLimitPerSource ?? DEFAULT_RELATED_LIMIT_PER_SOURCE,
    batchSize: Math.max(1, options.relatedSourceLimit ?? DEFAULT_RELATED_SOURCE_LIMIT),
  };
  const params = {
    ...resultFilters(continuation, options.hideNsfw),
    // Relevance with no term uses newest-first discovery and includes nested galleries.
    query: trimmed || undefined,
    limit: options.directLimit ?? DEFAULT_DIRECT_LIMIT,
  };
  const directResponse = await fetcher(params);
  options.signal?.throwIfAborted();
  const directItems = directResponse.items
    .map((entity) => entityToSearchItem(entity, "direct"))
    .filter((item): item is SearchResultItem => Boolean(item));
  if (directResponse.nextCursor) {
    continuation.requests.push({ params: { ...params, cursor: directResponse.nextCursor } });
  }
  queueRelatedSources(directItems, options.hideNsfw, continuation);

  // Searching for a person in highly rated films must not require the person to be
  // highly rated, or to be a film. Search missing source kinds separately and never
  // expose those source rows as results. Library visibility still applies to both.
  const constrained = continuation.minRating != null || Object.keys(filters).length > 0;
  const missingSources = ENTITY_KINDS_EXPANDING_RELATED_SEARCH_RESULTS.filter(
    kind => constrained || !kinds.includes(kind),
  );
  const sourceLookup: SearchPageRequest | undefined = continuation.includeRelated && missingSources.length
    ? {
      sourcesOnly: true,
      params: {
        query: trimmed, hideNsfw: options.hideNsfw, sort: ENTITY_LIST_SORT.relevance,
        kind: missingSources.join(","), limit: params.limit,
      },
    }
    : undefined;

  const direct = toSearchResponse(trimmed, startedAt, directItems, kinds);
  if (!continuation.includeRelated) direct.totalCount = Number(directResponse.totalCount);
  if (direct.groups.length && (sourceLookup || continuation.requests.some(request => request.relatedTo))) {
    options.onDirectResults?.(direct);
  }
  let response: SearchResponse = { ...direct, continuation };
  if (sourceLookup) response = await executeSearchRequests(response, [sourceLookup], fetcher);
  options.signal?.throwIfAborted();
  return expandSources(response.continuation?.requests.length ? response : direct, continuation.batchSize, fetcher);
}

/** Fetches one bounded batch of pending direct and related pages, retaining retryable failures. */
export async function loadMoreSearchResults(previous: SearchResponse, fetcher: EntitySearchFetcher = fetchEntities): Promise<SearchResponse> {
  if (!previous.continuation) return previous;
  const { requests, batchSize } = previous.continuation;
  const selected = requests.slice(0, batchSize);
  const response = await executeSearchRequests(previous, selected, fetcher);
  // Avoid a second click just to see results from a successful source retry.
  return selected.some(request => request.sourcesOnly)
    ? expandSources(response, batchSize - selected.length, fetcher)
    : response;
}

/** Use the remaining budget for newly discovered relationships. Defer failures to the next retry. */
function expandSources(response: SearchResponse, budget: number, fetcher: EntitySearchFetcher) {
  const pending = response.continuation?.requests.filter(request => request.relatedTo && !request.failed).slice(0, budget);
  return pending?.length ? executeSearchRequests(response, pending, fetcher) : response;
}

/** Adds each relationship source once, including sources beyond the initial request budget. */
function queueRelatedSources(items: SearchResultItem[], hideNsfw: boolean | undefined, continuation: SearchContinuation): void {
  if (!continuation.includeRelated) return;
  const seen = new Set(continuation.expandedSourceIds);
  for (const source of items) {
    if (!RELATIONSHIP_SOURCE_KINDS.has(source.kind) || seen.has(source.id)) continue;
    seen.add(source.id);
    continuation.expandedSourceIds.push(source.id);
    continuation.requests.push({
      params: { ...resultFilters(continuation, hideNsfw), referencedBy: source.id, limit: continuation.relatedLimit },
      relatedTo: { id: source.id, kind: source.kind, title: source.title },
    });
  }
}

async function executeSearchRequests(previous: SearchResponse, selected: SearchPageRequest[], fetcher: EntitySearchFetcher): Promise<SearchResponse> {
  const startedAt = performance.now();
  const current = previous.continuation!;
  const continuation: SearchContinuation = {
    ...current,
    requests: current.requests.filter(request => !selected.includes(request)),
    expandedSourceIds: [...current.expandedSourceIds],
  };
  const batches = await Promise.allSettled(selected.map(async request => {
    const response = await fetcher(request.params);
    if (response.nextCursor && response.nextCursor === request.params.cursor) throw new Error("Search cursor did not advance");
    return response;
  }));
  const merged = new Map(flattenSearchResults(previous).map(item => [item.id, item]));
  let totalCount = previous.totalCount;
  for (const [index, batch] of batches.entries()) {
    const request = selected[index];
    if (batch.status === "rejected") {
      continuation.requests.push({ ...request, failed: true });
      continue;
    }
    if (!continuation.includeRelated) totalCount = Number(batch.value.totalCount);
    const items = batch.value.items.map(entity => entityToSearchItem(entity, request.relatedTo ? "related" : "direct", request.relatedTo))
      .filter((item): item is SearchResultItem => Boolean(item));
    if (!request.sourcesOnly) {
      for (const item of items) {
        const existing = merged.get(item.id);
        if (existing?.matchType === "related" && item.matchType === "direct") merged.delete(item.id);
        if (!merged.has(item.id)) merged.set(item.id, item);
      }
    }
    if (batch.value.nextCursor) {
      const next = {
        params: { ...request.params, cursor: batch.value.nextCursor },
        relatedTo: request.relatedTo,
        sourcesOnly: request.sourcesOnly,
      };
      if (request.relatedTo || request.sourcesOnly) continuation.requests.push(next);
      else continuation.requests.unshift(next);
    }
    if (!request.relatedTo) queueRelatedSources(items, request.params.hideNsfw, continuation);
  }
  const items = [...merged.values()].sort((a, b) => b.score - a.score);
  const response = toSearchResponse(previous.query, startedAt, items, current.kinds);
  return {
    ...response,
    totalCount,
    durationMs: previous.durationMs + response.durationMs,
    continuation: continuation.requests.length ? continuation : undefined,
    partialFailure: continuation.requests.some(request => request.failed),
  };
}

export function firstSearchResult(response: SearchResponse | null | undefined): SearchResultItem | null {
  return response?.groups.flatMap((group) => group.items)[0] ?? null;
}

export function flattenSearchResults(response: SearchResponse | null | undefined): SearchResultItem[] {
  return response?.groups.flatMap((group) => group.items) ?? [];
}

export function entityToSearchItem(
  entity: EntityCard,
  matchType: SearchResultItem["matchType"] = "direct",
  relatedTo?: SearchRelatedEntity,
): SearchResultItem | null {
  const kind = toSearchKind(entity.kind);
  const href = resolveEntityHref(entity.kind, entity.id);
  if (!kind || !href) return null;

  return {
    href,
    thumbnail: entity,
    id: entity.id,
    imagePath: entity.coverUrl ?? null,
    kind,
    matchType,
    meta: {},
    rating: typeof entity.rating === "number" ? entity.rating : null,
    relatedTo,
    score: matchType === "direct" ? 2 : 1,
    subtitle: relatedTo
      ? `${labelForEntityKind(entity.kind)} · Related to ${relatedTo.title}`
      : labelForEntityKind(entity.kind),
    title: entity.title,
  };
}

function toSearchResponse(
  term: string,
  startedAt: number,
  items: SearchResultItem[],
  kinds?: Iterable<SearchEntityKind>,
): SearchResponse {
  const allowedKinds = new Set(kinds ?? ALL_SEARCH_KINDS);
  const groups = new Map<SearchEntityKind, SearchResultItem[]>();

  for (const item of items) {
    if (!allowedKinds.has(item.kind)) continue;
    const group = groups.get(item.kind);
    if (group) group.push(item);
    else groups.set(item.kind, [item]);
  }

  return {
    durationMs: Math.max(0, Math.round(performance.now() - startedAt)),
    groups: [...groups.entries()].map(([kind, groupItems]) => toResultGroup(kind, groupItems)),
    query: term,
  };
}

function toResultGroup(kind: SearchEntityKind, items: SearchResultItem[]): SearchResultGroup {
  return {
    hasMore: false,
    items,
    kind,
    label: labelForEntityKind(kind),
    total: items.length,
  };
}


function toSearchKind(kind: string): SearchEntityKind | null {
  return (ALL_SEARCH_KINDS as readonly string[]).includes(kind) ? (kind as SearchEntityKind) : null;
}
