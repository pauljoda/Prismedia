import { ENTITY_LIST_SORT, ENTITY_SORT_DIRECTION, type EntityListSortCode } from "$lib/api/generated/codes";
import type { ListEntitiesParams } from "$lib/api/generated/model";
import type { EntityCard } from "$lib/api/entities";
import { entityCardToThumbnailCard } from "$lib/entities/entity-grid";
import { resolveShelfHrefs } from "$lib/entities/entity-route-resolver";

export const PERSONAL_VIEW = { favorites: "favorites", rated: "rated", discover: "discover" } as const;
export type PersonalView = typeof PERSONAL_VIEW[keyof typeof PERSONAL_VIEW];
export const availability = { all: "All availability", available: "In library", missing: "Without files" } as const;
export const anyRating = "All ratings";
export const noRating = "Unrated";
export const allKinds = "All media";

export interface PersonalFilters {
  term: string;
  kind: string;
  stars: string;
  files: string;
  sort: EntityListSortCode;
}

export function defaultFilters(rated: boolean): PersonalFilters {
  return {
    term: "", kind: allKinds, stars: anyRating, files: availability.all,
    sort: rated ? ENTITY_LIST_SORT.rating : ENTITY_LIST_SORT.favoritedAt,
  };
}

/** Only send active filters. The server filters and orders the entire user library before paging. */
export function personalQuery(filters: PersonalFilters, rated: boolean, hideNsfw: boolean): ListEntitiesParams {
  const { kind, term, stars, files, sort } = filters;
  const unrated = !rated && stars === noRating;
  return {
    favorite: rated ? undefined : true,
    ratingMin: Number(stars) || (rated ? 1 : undefined),
    unrated: unrated || undefined,
    hasFile: files === availability.all ? undefined : files === availability.available,
    kind: kind === allKinds ? undefined : kind,
    query: term.trim() || undefined,
    sort,
    sortDirection: sort === ENTITY_LIST_SORT.title ? ENTITY_SORT_DIRECTION.ascending : ENTITY_SORT_DIRECTION.descending,
    hideNsfw,
    limit: 36,
  };
}

/** Resolve linked volumes, chapters and seasons in a single batch across all shelves. */
export async function personalCards(items: EntityCard[], hideNsfw: boolean, uniform = false) {
  const hrefs = await resolveShelfHrefs(items, hideNsfw);
  return items.map(item => {
    const card = entityCardToThumbnailCard(item, hrefs.get(item.id));
    if (uniform) card.aspectRatio = { width: 4, height: 5 };
    return card;
  });
}
