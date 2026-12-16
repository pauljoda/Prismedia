import {
  CAPABILITY_KIND,
  type EntityKindCode,
} from "$lib/entities/entity-codes";
import { ENTITY_SEQUENCE_ROLE } from "$lib/api/generated/codes";
import { getCapability } from "$lib/api/capabilities";
import {
  completeEntityChildren,
  fetchEntity,
  fetchEntityChildren,
  type EntityCardFull,
} from "$lib/api/entities";
import type { EntityThumbnail } from "$lib/api/generated/model";

export interface OrderedEntitySequence {
  root: EntityCardFull;
  items: EntityThumbnail[];
}

/**
 * Resolves a capability-declared item through its allowed container ancestors, then flattens the
 * root's direct and one-level grouped items into semantic order. This is shared sequence behavior;
 * it does not know about series, seasons, volumes, episodes, or chapters.
 */
export async function resolveOrderedEntitySequence(
  selected: EntityCardFull,
  options?: { signal?: AbortSignal },
): Promise<OrderedEntitySequence | null> {
  const sequence = getCapability(selected.capabilities, CAPABILITY_KIND.orderedSequence);
  if (!sequence || sequence.role !== ENTITY_SEQUENCE_ROLE.item) return null;

  const containerKinds = new Set<EntityKindCode>(sequence.containerKinds);
  let root = selected;
  let parentId = selected.parentEntityId;
  while (parentId) {
    const parent = await fetchEntity(parentId, options);
    if (!containerKinds.has(parent.kind)) break;
    root = parent;
    parentId = parent.parentEntityId;
  }
  root = await completeEntityChildren(root, options);

  if (selected.parentEntityId === root.id) {
    const direct = root.childrenByKind.find(group => group.kind === sequence.itemKind);
    return { root, items: [...(direct?.entities ?? [])].sort(compareSequenceItems) };
  }

  // Details already include the ordered container thumbnails. Batch the next level so opening
  // a chapter in a long series does not fetch progress and artwork for each volume separately.
  const ids = root.childrenByKind
    .filter(group => group.kind !== root.kind && containerKinds.has(group.kind))
    .flatMap(group => group.entities)
    .sort(compareSequenceItems)
    .map(container => container.id);
  const groups = await fetchEntityChildren(ids, options);
  const items = groups.flatMap(group =>
    group.items.filter(item => item.kind === sequence.itemKind).sort(compareSequenceItems),
  );
  return { root, items };
}

/** The same semantic order drives parent reading actions and the reader's Next Chapter. */
export function compareSequenceItems(
  left: Pick<EntityThumbnail, "id" | "sortOrder" | "title">,
  right: Pick<EntityThumbnail, "id" | "sortOrder" | "title">,
): number {
  const leftOrder = left.sortOrder == null ? Number.MAX_SAFE_INTEGER : Number(left.sortOrder);
  const rightOrder = right.sortOrder == null ? Number.MAX_SAFE_INTEGER : Number(right.sortOrder);
  if (leftOrder !== rightOrder) return leftOrder - rightOrder;
  const title = left.title.localeCompare(right.title, undefined, { numeric: true, sensitivity: "base" });
  return title || left.id.localeCompare(right.id);
}
