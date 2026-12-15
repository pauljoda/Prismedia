import { ENTITY_LIST_STATUS } from "$lib/api/generated/codes";
import { ALL_SEARCH_KINDS, type SearchEntityKind, type SearchFilters } from "./models";

/** User-visible search inputs. Request limits, cursors and visibility policy stay out of links. */
export interface SearchCriteria {
  query: string;
  kinds?: Iterable<SearchEntityKind>;
  minRating?: number | null;
  filters?: SearchFilters;
}

const nonEmptyGuid = /^(?![0-]+$)[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

function positiveInteger(value: unknown, max: number): number | undefined {
  if (!/^[1-9]\d*$/.test(String(value))) return undefined;
  const number = Number(value);
  return number <= max ? number : undefined;
}

function booleanParam(value: string | null): boolean | undefined {
  if (value === "true") return true;
  if (value === "false") return false;
  return undefined;
}

/** Keep only active filters that the API can apply, including explicit negative choices. */
export function activeSearchFilters(input: SearchFilters = {}): SearchFilters {
  const filters: SearchFilters = {};
  if (input.favorite === true) filters.favorite = true;
  if (input.organized != null) filters.organized = input.organized;
  if (input.hasFile != null) filters.hasFile = input.hasFile;
  if (input.status && Object.values(ENTITY_LIST_STATUS).some(code => code === input.status)) {
    filters.status = input.status;
  }
  if (input.libraryRootId && nonEmptyGuid.test(input.libraryRootId)) filters.libraryRootId = input.libraryRootId.toLowerCase();
  const duration = positiveInteger(input.durationMaxSeconds, 2_147_483_647);
  if (duration) filters.durationMaxSeconds = duration;
  const ids = input.relationIds?.split(",").map(id => id.trim().toLowerCase()).filter(id => nonEmptyGuid.test(id));
  if (ids?.length) filters.relationIds = [...new Set(ids)].join(",");
  return filters;
}

/** Decode an address into the same state as choosing the filters in the search controls. */
export function parseSearchParams(params: URLSearchParams) {
  const requested = params.get("kinds")?.split(",");
  const kinds = ALL_SEARCH_KINDS.filter(kind => requested?.includes(kind));
  return {
    query: params.get("q") ?? "",
    kinds: kinds.length ? kinds : [...ALL_SEARCH_KINDS],
    minRating: positiveInteger(params.get("ratingMin"), 5) ?? null,
    filters: activeSearchFilters({
      favorite: booleanParam(params.get("favorite")),
      organized: booleanParam(params.get("organized")),
      hasFile: booleanParam(params.get("hasFile")),
      status: params.get("status") ?? undefined,
      libraryRootId: params.get("libraryRootId") ?? undefined,
      durationMaxSeconds: params.get("durationMaxSeconds") ?? undefined,
      relationIds: params.get("relationIds") ?? undefined,
    }),
  };
}

/** A blank term may browse a constrained set. A single typed character still waits for more text. */
export function hasSearchCriteria({ query, kinds, minRating, filters }: SearchCriteria): boolean {
  const selected = new Set(kinds ?? ALL_SEARCH_KINDS);
  if (!selected.size) return false;
  const term = query.trim();
  if (term) return term.length >= 2;
  return selected.size < ALL_SEARCH_KINDS.length ||
    positiveInteger(minRating, 5) != null ||
    Object.keys(activeSearchFilters(filters)).length > 0;
}

/** Stable local link for returning from detail pages and reopening a search. */
export function searchHref({ query, kinds, minRating, filters }: SearchCriteria): string {
  const params = new URLSearchParams();
  const selected = new Set(kinds ?? ALL_SEARCH_KINDS);
  const restricted = ALL_SEARCH_KINDS.filter(kind => selected.has(kind));
  if (query.trim()) params.set("q", query.trim());
  if (restricted.length && restricted.length !== ALL_SEARCH_KINDS.length) params.set("kinds", restricted.join(","));
  const rating = positiveInteger(minRating, 5);
  if (rating) params.set("ratingMin", String(rating));
  for (const [key, value] of Object.entries(activeSearchFilters(filters))) {
    params.set(key, String(value));
  }
  return params.size ? `/search?${params}` : "/search";
}
