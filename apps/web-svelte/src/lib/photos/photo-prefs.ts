import { isRecord } from "$lib/list-prefs";
import { normalizeEntityGridFilterIds } from "$lib/entities/entity-grid";

/** How the Photos page arranges photos. */
export const PHOTO_VIEW = { days: "days", months: "months" } as const;
export type PhotoView = (typeof PHOTO_VIEW)[keyof typeof PHOTO_VIEW];

/** Row heights from large photos to small ones, in pixels. The first list is for wide pages, the second for phones. */
const ROW_HEIGHTS = [[340, 260, 200, 150, 105], [300, 210, 150, 105, 72]] as const;
export const PHOTO_DENSITY = { min: 1, max: ROW_HEIGHTS[0].length, initial: 3 } as const;

/** Height photo rows aim for at a density, from 1 (largest photos) up. */
export function photoRowHeight(density: number, compact: boolean): number {
  return ROW_HEIGHTS[compact ? 1 : 0][density - 1] ?? ROW_HEIGHTS[0][PHOTO_DENSITY.initial - 1];
}

/** Choices on the Photos page that are kept on this device. */
export interface PhotoPrefs {
  view: PhotoView;
  density: number;
  filterIds: string[];
  libraryRootId: string | null;
}

const STORAGE_KEY = "prismedia:photos";

/** Reads the saved choices, replacing anything missing or invalid with its default. */
export function loadPhotoPrefs(): PhotoPrefs {
  let stored: unknown = null;
  try {
    stored = JSON.parse(localStorage.getItem(STORAGE_KEY) ?? "null");
  } catch {
    // Unreadable or unavailable storage starts from the defaults.
  }
  const prefs = isRecord(stored) ? stored : {};
  const density = Number(prefs.density);
  return {
    view: prefs.view === PHOTO_VIEW.months ? PHOTO_VIEW.months : PHOTO_VIEW.days,
    density: Number.isInteger(density) && density >= PHOTO_DENSITY.min && density <= PHOTO_DENSITY.max
      ? density
      : PHOTO_DENSITY.initial,
    filterIds: Array.isArray(prefs.filterIds)
      ? normalizeEntityGridFilterIds(prefs.filterIds.filter((id): id is string => typeof id === "string"))
      : [],
    libraryRootId: typeof prefs.libraryRootId === "string" ? prefs.libraryRootId : null,
  };
}

export function savePhotoPrefs(prefs: PhotoPrefs): void {
  try {
    localStorage.setItem(STORAGE_KEY, JSON.stringify(prefs));
  } catch {
    // Private browsing can refuse storage; the page still works for this visit.
  }
}
