const PREFIX = "library:";

/** A library that a grid can be narrowed to. */
export interface EntityGridLibrary {
  id: string;
  label: string;
}

/** The grid filter that keeps only what lives in a library. */
export function libraryFilterId(libraryRootId: string): string {
  return `${PREFIX}${libraryRootId}`;
}

/** The library a grid filter asks for, or undefined for any other filter. */
export function libraryRootIdFromFilterId(id: string): string | undefined {
  return id.startsWith(PREFIX) ? id.slice(PREFIX.length) : undefined;
}
