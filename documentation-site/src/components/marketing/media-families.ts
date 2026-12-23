import type {CSSProperties} from 'react';
import {
  ENTITY_KIND,
  ENTITY_KIND_DEFINITIONS,
  type EntityKindCode,
} from '../../../../apps/web-svelte/src/lib/api/generated/codes';
import {Paper} from '../../../../packages/ui-svelte/src/tokens/papers';

// Editorial labels choose what to show; identity and colour come from the app.
const families = [
  {kind: ENTITY_KIND.video, label: 'Videos', detail: 'Your own footage', href: '/docs/library/videos'},
  {kind: ENTITY_KIND.movie, label: 'Movies', detail: 'A place for every film', href: '/docs/library/videos'},
  {kind: ENTITY_KIND.videoSeries, label: 'TV & series', detail: 'Seasons and episodes', href: '/docs/library/videos'},
  {kind: ENTITY_KIND.gallery, label: 'Galleries', detail: 'Images, collected', href: '/docs/library/images-galleries'},
  {kind: ENTITY_KIND.book, label: 'Books & comics', detail: 'Read or listen', href: '/docs/library/books'},
  {kind: ENTITY_KIND.image, label: 'Images', detail: 'Room for the details', href: '/docs/library/images-galleries'},
  {kind: ENTITY_KIND.audio, label: 'Music', detail: 'Artists, albums, tracks', href: '/docs/library/audio'},
  {kind: ENTITY_KIND.collection, label: 'Collections', detail: 'Connections across types', href: '/docs/using/collections'},
] as const;

/** Resolves an Entity family's paper from canonical definitions. */
export function familyStyle(kind: EntityKindCode): CSSProperties {
  const paper = Paper.named(ENTITY_KIND_DEFINITIONS[kind].presentation.paper)!;
  return {
    '--family-color': paper.bright,
    '--family-secondary': paper.mid,
    '--beam-color': paper.bright,
    '--beam-secondary': paper.mid,
  } as CSSProperties;
}

export const MEDIA_FAMILIES = families.map((family) => ({
  ...family,
  style: familyStyle(family.kind),
}));

export {ENTITY_KIND};
