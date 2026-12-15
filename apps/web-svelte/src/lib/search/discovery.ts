import { BookOpen, Clapperboard, Heart } from "@lucide/svelte";
import { ENTITY_KIND, ENTITY_LIST_STATUS } from "$lib/api/generated/codes";
import { ALL_SEARCH_KINDS } from "./models";

/** A discovery preset also supplies the initial shelf name when pinned without changes. */
export const suggestions = [
  { label: "Movie night", icon: Clapperboard, description: "Unwatched · Up to 2 hr", criteria: { query: "", kinds: [ENTITY_KIND.movie],
    filters: { status: ENTITY_LIST_STATUS.unwatched, hasFile: true, durationMaxSeconds: 7200 } } },
  { label: "Unread books", icon: BookOpen, description: "On disk and ready to read", criteria: { query: "", kinds: [ENTITY_KIND.book],
    filters: { status: ENTITY_LIST_STATUS.unwatched, hasFile: true } } },
  { label: "Favorites", icon: Heart, description: "Across your library", criteria: { query: "", kinds: ALL_SEARCH_KINDS, filters: { favorite: true } } },
] as const;
