import { Paper } from "@prismedia/ui-svelte";
import {
  ENTITY_KIND,
  ENTITY_KIND_DEFINITIONS,
  ENTITY_KIND_ICON,
  THUMBNAIL_META_ICON,
  type EntityKindCode,
} from "$lib/api/generated/codes";
import { isEntityKindCode } from "./entity-codes";
import type { EntityThumbnailMetaIcon } from "./entity-thumbnail";

const KIND_BY_META_ICON: Partial<Record<EntityThumbnailMetaIcon, EntityKindCode>> = {
  [THUMBNAIL_META_ICON.video]: ENTITY_KIND.video,
  [THUMBNAIL_META_ICON.season]: ENTITY_KIND.videoSeries,
  [THUMBNAIL_META_ICON.episode]: ENTITY_KIND.videoSeries,
  [THUMBNAIL_META_ICON.image]: ENTITY_KIND.image,
  [THUMBNAIL_META_ICON.gallery]: ENTITY_KIND.gallery,
  [THUMBNAIL_META_ICON.audio]: ENTITY_KIND.audio,
  [THUMBNAIL_META_ICON.album]: ENTITY_KIND.audio,
  [THUMBNAIL_META_ICON.track]: ENTITY_KIND.audio,
  [THUMBNAIL_META_ICON.disc]: ENTITY_KIND.audio,
  [ENTITY_KIND_ICON.artist]: ENTITY_KIND.musicArtist,
  [THUMBNAIL_META_ICON.book]: ENTITY_KIND.book,
  [THUMBNAIL_META_ICON.volume]: ENTITY_KIND.book,
  [THUMBNAIL_META_ICON.chapter]: ENTITY_KIND.book,
  [THUMBNAIL_META_ICON.page]: ENTITY_KIND.book,
  [ENTITY_KIND_ICON.author]: ENTITY_KIND.book,
  [THUMBNAIL_META_ICON.collection]: ENTITY_KIND.collection,
  [THUMBNAIL_META_ICON.person]: ENTITY_KIND.person,
  [THUMBNAIL_META_ICON.studio]: ENTITY_KIND.studio,
  [THUMBNAIL_META_ICON.tag]: ENTITY_KIND.tag,
};

/** The paper an Entity kind declares for itself. Unknown kinds borrow the collection's. */
export function entityPaper(kind: string): Paper {
  const code = isEntityKindCode(kind) ? kind : ENTITY_KIND.collection;
  return Paper.named(ENTITY_KIND_DEFINITIONS[code].presentation.paper) ?? Paper.violet;
}

/** Pages about one kind that aren't that kind's own index. */
const KIND_BY_PAGE: Record<string, EntityKindCode> = {
  "/photos": ENTITY_KIND.image,
  "/playlists": ENTITY_KIND.audioTrack,
  "/ebooks": ENTITY_KIND.book,
};

/** The paper of the kind a page lists, when the page belongs to one. */
export function paperForPath(path: string): Paper | null {
  if (KIND_BY_PAGE[path]) return entityPaper(KIND_BY_PAGE[path]);
  const definition = Object.values(ENTITY_KIND_DEFINITIONS)
    .find(({ kind, navigation }) => navigation?.browsePath === path && navigation.canonicalBrowseKind === kind);
  return definition ? entityPaper(definition.kind) : null;
}

/** Colour of a metadata icon: the kind it counts, or quiet ink for plain facts such as length. */
export function metaIconColor(icon: EntityThumbnailMetaIcon): string {
  const kind = KIND_BY_META_ICON[icon];
  return kind ? entityPaper(kind).bright : "var(--color-text-muted)";
}
