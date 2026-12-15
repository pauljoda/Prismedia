import {
  ENTITY_KIND, ENTITY_KINDS, isMediaEntityKind, isTopLevelEntityKind, resolveEntityBrowsePath,
  type EntityKindCode,
} from "$lib/entities/entity-codes";
import type { ResolvedNavItem, ResolvedNavSection } from "./nav-catalog";

// Episodes link into Videos, but they do not populate the standalone Videos grid.
const byPath = new Map(ENTITY_KINDS
  .filter(kind => isTopLevelEntityKind(kind) && kind !== ENTITY_KIND.videoEpisode)
  .map(kind => [resolveEntityBrowsePath(kind), kind] as const));

function isPrimary(kind: EntityKindCode) {
  return isMediaEntityKind(kind) && kind !== ENTITY_KIND.bookAuthor && kind !== ENTITY_KIND.musicArtist;
}

/** Photo timelines and format-specific indexes are direct destinations, not inferred from generic images or books. */
export function isLibraryPath(href: string) {
  return byPath.has(href) || href === "/photos" || href === "/ebooks";
}

/** Use only the visible members of a library group. Mixed utility groups keep their original menu. */
export function libraryKinds(section: ResolvedNavSection): EntityKindCode[] {
  if (!section.items.every(item => isLibraryPath(item.href))) return [];
  const kinds = section.items.flatMap(item => byPath.get(item.href) ?? []);
  // A busy contributor index can otherwise fill the entire sample ahead of actual titles.
  const primary = kinds.filter(isPrimary);
  return primary.length > 0 ? primary : kinds;
}

/** Respect the last visited tab, then favor accessible media over contributor indexes in the preview. */
export function libraryLanding(
  section: ResolvedNavSection, remembered: string | undefined, populated: ReadonlySet<string>,
): ResolvedNavItem {
  const previous = section.items.find(item => item.href === remembered);
  if (previous) return previous;
  const available = section.items.filter(item => populated.has(byPath.get(item.href) ?? ""));
  const choices = available.length ? available : section.items;
  return choices.find(item => {
    const kind = byPath.get(item.href);
    return kind && isPrimary(kind);
  }) ?? choices[0];
}
