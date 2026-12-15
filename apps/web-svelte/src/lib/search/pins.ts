import {
  createSearchPin as create, deleteSearchPin as remove, listSearchPins as list, renameSearchPin as rename,
} from "$lib/api/generated/prismedia";
import type { SearchPin as SavedPin, SearchPinCriteria } from "$lib/api/generated/model";
import { unwrapGenerated } from "$lib/api/generated-response";
import { buildHrefWithFrom } from "$lib/back-navigation";
import { labelForEntityKind } from "$lib/entities/entity-codes";
import { entityCardToThumbnailCard } from "$lib/entities/entity-grid";
import type { EntityThumbnailCard } from "$lib/entities/entity-thumbnail";
import { suggestions } from "./discovery";
import { flattenSearchResults, searchEntities } from "./entity-search";
import { ALL_SEARCH_KINDS } from "./models";
import { activeSearchFilters, type SearchCriteria } from "./search-url";

/** A private search definition. Media and account-specific activity are resolved on each visit. */
export interface SearchPin {
  id: string;
  name: string;
  criteria: SearchCriteria;
}

function toCriteria(search: SearchCriteria): SearchPinCriteria {
  const wanted = new Set(search.kinds ?? ALL_SEARCH_KINDS);
  const kinds = ALL_SEARCH_KINDS.filter(kind => wanted.has(kind));
  const { relationIds, durationMaxSeconds, ...filters } = activeSearchFilters(search.filters);
  return {
    query: search.query.trim(),
    kinds: kinds.length === ALL_SEARCH_KINDS.length ? [] : kinds,
    ratingMin: search.minRating ?? undefined,
    ...filters,
    durationMaxSeconds: durationMaxSeconds == null ? undefined : Number(durationMaxSeconds),
    relationIds: relationIds?.split(",").sort(),
  };
}

function fromPin({ id, name, criteria }: SavedPin): SearchPin {
  const kinds = criteria.kinds.length
    ? ALL_SEARCH_KINDS.filter(kind => criteria.kinds.includes(kind))
    : ALL_SEARCH_KINDS;
  if (criteria.kinds.length && kinds.length !== criteria.kinds.length) {
    throw new Error("A pinned media type isn’t supported by this version.");
  }
  return { id, name, criteria: {
    query: criteria.query,
    kinds,
    minRating: criteria.ratingMin == null ? null : Number(criteria.ratingMin),
    filters: activeSearchFilters({
      favorite: criteria.favorite ?? undefined,
      organized: criteria.organized ?? undefined,
      hasFile: criteria.hasFile ?? undefined,
      status: criteria.status ?? undefined,
      libraryRootId: criteria.libraryRootId ?? undefined,
      durationMaxSeconds: criteria.durationMaxSeconds ?? undefined,
      relationIds: criteria.relationIds?.join(","),
    }),
  } };
}

/** Compare filter values independently of the order in which they were selected. */
export function sameSearch(a: SearchCriteria, b: SearchCriteria): boolean {
  return JSON.stringify(toCriteria(a)) === JSON.stringify(toCriteria(b));
}

/** Suggest an editable label, reusing the name of any matching discovery preset. */
export function suggestedPinName(criteria: SearchCriteria): string {
  const preset = suggestions.find(item => sameSearch(item.criteria, criteria));
  if (preset) return preset.label;
  const query = criteria.query.trim();
  if (query) return query.slice(0, 60).replace(/[\uD800-\uDBFF]$/, "").trim();
  const kinds = [...(criteria.kinds ?? [])];
  return kinds.length === 1 ? labelForEntityKind(kinds[0]) : "My search";
}

export async function listSearchPins(signal?: AbortSignal): Promise<SearchPin[]> {
  return unwrapGenerated<SavedPin[]>(await list({ signal }), "Couldn’t load pinned searches.").map(fromPin);
}

export async function createSearchPin(name: string, criteria: SearchCriteria): Promise<SearchPin> {
  return fromPin(unwrapGenerated<SavedPin>(
    await create({ name: name.trim(), criteria: toCriteria(criteria) }), "Couldn’t pin this search.", [201],
  ));
}

export async function renameSearchPin(id: string, name: string): Promise<SearchPin> {
  return fromPin(unwrapGenerated<SavedPin>(await rename(id, { name: name.trim() }), "Couldn’t rename this shelf."));
}

export async function deleteSearchPin(id: string): Promise<void> {
  unwrapGenerated<void>(await remove(id), "Couldn’t remove this shelf.", [204]);
}

/** Resolve a bounded preview with Search's normal visibility, progress and related-item rules. */
export async function fetchPinCards(pin: SearchPin, hideNsfw: boolean, signal: AbortSignal): Promise<EntityThumbnailCard[]> {
  const limit = 12;
  const response = await searchEntities({
    ...pin.criteria, hideNsfw, signal, directLimit: limit, relatedLimitPerSource: limit, relatedSourceLimit: 6,
  });
  signal.throwIfAborted();
  if (!response.groups.length && (response.partialFailure || response.continuation)) {
    throw new Error("Couldn’t load a preview for this search.");
  }
  const from = "/#pin-" + pin.id;
  return flattenSearchResults(response).slice(0, limit).flatMap(item =>
    item.thumbnail ? [entityCardToThumbnailCard(item.thumbnail, buildHrefWithFrom(item.href, from))] : [],
  );
}
