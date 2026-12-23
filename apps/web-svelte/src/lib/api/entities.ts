import {
  getEntity,
  getEntityChildReferences,
  getEntityChildren,
  getEntityThumbnails,
  listEntityShelf,
  listEntities,
  refreshEntity as refreshEntityRequest,
} from "$lib/api/generated/prismedia";
import type {
  EntityCard as GeneratedEntityCard,
  EntityChildrenBatchGroup as GeneratedEntityChildrenBatchGroup,
  EntityChildrenBatchResponse as GeneratedEntityChildrenBatchResponse,
  EntityChildReferenceBatchGroup as GeneratedEntityChildReferenceBatchGroup,
  EntityChildReferenceBatchResponse as GeneratedEntityChildReferenceBatchResponse,
  EntityGroup as GeneratedEntityGroup,
  EntityListResponse as GeneratedEntityListResponse,
  EntityShelfResponse as GeneratedEntityShelfResponse,
  EntityRefreshResponse,
  EntityThumbnail as GeneratedEntityThumbnail,
  EntityThumbnailBatchResponse as GeneratedEntityThumbnailBatchResponse,
  ListEntitiesParams,
  ListEntityShelfParams,
} from "$lib/api/generated/model";
import { requestInit, unwrapGenerated, type RequestOptions } from "$lib/api/generated-response";
import { EntityHeadStart } from "$lib/api/entity-head-start";

export type EntityCard = GeneratedEntityThumbnail;
export type EntityDetailCard = GeneratedEntityCard;
export type EntityCardFull = GeneratedEntityCard;
export type EntityChildGroup = GeneratedEntityGroup;
export type EntityChildReferenceGroup = GeneratedEntityChildReferenceBatchGroup;
export type EntityRelationshipGroup = GeneratedEntityGroup;
export type EntityThumbnail = GeneratedEntityThumbnail;
export type EntityListResponse = GeneratedEntityListResponse;
export type EntityShelfResponse = GeneratedEntityShelfResponse;

const ENTITY_CHILDREN_BATCH_SIZE = 250;

export interface EntityVisibilityRequestOptions extends RequestOptions {
  hideNsfw?: boolean;
}

export type EntityThumbnailRequestOptions = EntityVisibilityRequestOptions;

export function fetchEntities(
  params?: ListEntitiesParams,
  options?: RequestOptions,
): Promise<EntityListResponse> {
  return listEntities(params, requestInit(options)).then((r) =>
    unwrapGenerated(r, "Failed to list entities"),
  );
}

/**
 * Loads a bounded dashboard-style shelf without the full-library count or expensive aggregate
 * thumbnail metadata used by paginated browse grids.
 */
export function fetchEntityShelf(
  params?: ListEntityShelfParams,
  options?: RequestOptions,
): Promise<EntityShelfResponse> {
  return listEntityShelf(params, requestInit(options)).then((r) =>
    unwrapGenerated(r, "Failed to list Entity shelf"),
  );
}

export async function fetchEntityThumbnails(
  ids: string[],
  options?: EntityThumbnailRequestOptions,
): Promise<EntityThumbnail[]> {
  const uniqueIds = [...new Set(ids.filter(Boolean))];
  if (uniqueIds.length === 0) return [];

  const response = await getEntityThumbnails(
    { ids: uniqueIds },
    { hideNsfw: options?.hideNsfw },
    requestInit(options),
  );
  return (response.data as GeneratedEntityThumbnailBatchResponse).items;
}

/**
 * Resolves direct child thumbnails for several Entity parents without hydrating one full detail
 * document per parent. Duplicate and empty identifiers are removed while caller order is retained.
 */
export async function fetchEntityChildren(
  parentIds: string[],
  options?: EntityThumbnailRequestOptions,
): Promise<GeneratedEntityChildrenBatchGroup[]> {
  const uniqueParentIds = [...new Set(parentIds.filter(Boolean))];
  if (uniqueParentIds.length === 0) return [];

  // Batches run concurrently: sequential awaits turned large libraries' child hydration
  // into a self-inflicted waterfall. Results are flattened in batch order either way.
  const batches: string[][] = [];
  for (let start = 0; start < uniqueParentIds.length; start += ENTITY_CHILDREN_BATCH_SIZE) {
    batches.push(uniqueParentIds.slice(start, start + ENTITY_CHILDREN_BATCH_SIZE));
  }
  options?.signal?.throwIfAborted();
  const responses = await Promise.all(batches.map((parentBatch) =>
    getEntityChildren(
      { parentIds: parentBatch },
      { hideNsfw: options?.hideNsfw },
      requestInit(options),
    )));
  return responses.flatMap((response) =>
    unwrapGenerated<GeneratedEntityChildrenBatchResponse>(
      response,
      "Failed to fetch Entity children",
    ).groups);
}

/**
 * Resolves only direct child identities and kinds for structural counts/order. This avoids hydrating
 * artwork, capabilities, progress, and acquisition badges when the caller will not render cards.
 */
export async function fetchEntityChildReferences(
  parentIds: string[],
  options?: EntityThumbnailRequestOptions,
): Promise<GeneratedEntityChildReferenceBatchGroup[]> {
  const uniqueParentIds = [...new Set(parentIds.filter(Boolean))];
  if (uniqueParentIds.length === 0) return [];

  const batches: string[][] = [];
  for (let start = 0; start < uniqueParentIds.length; start += ENTITY_CHILDREN_BATCH_SIZE) {
    batches.push(uniqueParentIds.slice(start, start + ENTITY_CHILDREN_BATCH_SIZE));
  }
  options?.signal?.throwIfAborted();
  const responses = await Promise.all(batches.map((parentBatch) =>
    getEntityChildReferences(
      { parentIds: parentBatch },
      { hideNsfw: options?.hideNsfw },
      requestInit(options),
    )));
  return responses.flatMap((response) =>
    unwrapGenerated<GeneratedEntityChildReferenceBatchResponse>(
      response,
      "Failed to fetch Entity child references",
    ).groups);
}

/**
 * Loads an Entity detail document. Large containers arrive with only the first page of each child
 * kind; callers that list, count, or sequence children use {@link fetchEntityWithChildren}.
 */
export async function fetchEntity(id: string, options?: EntityVisibilityRequestOptions): Promise<EntityCardFull> {
  const started = options?.hideNsfw === undefined ? headStart.claim(id) : null;
  if (started) {
    const entity = await started.catch(() => null);
    options?.signal?.throwIfAborted();
    if (entity) return entity;
  }
  return requestEntity(id, options);
}

const headStart = new EntityHeadStart<EntityCardFull>();

/** Starts loading a detail document as its card is pressed; the page it opens then reads it with {@link fetchEntity}. */
export function beginFetchingEntity(id: string): void {
  headStart.begin(id, () => requestEntity(id));
}

function requestEntity(id: string, options?: EntityVisibilityRequestOptions): Promise<EntityCardFull> {
  return getEntity(id, { hideNsfw: options?.hideNsfw }, requestInit(options)).then((r) =>
    unwrapGenerated(r, `Failed to fetch entity ${id}`),
  );
}

/** Loads an Entity detail document whose child groups hold every child, not just the first page. */
export async function fetchEntityWithChildren(
  id: string,
  options?: EntityVisibilityRequestOptions,
): Promise<EntityCardFull> {
  return completeEntityChildren(await fetchEntity(id, options), options);
}

/**
 * Completes the child groups an Entity detail read paged. Detail reads project at most one page of
 * children per kind and report a larger group's full size in `totalCount`; this loads every child
 * through the children batch read and replaces those groups in the same structural order. A
 * detail whose groups are already complete is returned unchanged without a request.
 */
export async function completeEntityChildren<T extends Pick<EntityCardFull, "id" | "childrenByKind">>(
  entity: T,
  options?: EntityVisibilityRequestOptions,
): Promise<T> {
  if (!entity.childrenByKind.some(isPagedChildGroup)) return entity;

  const [batch] = await fetchEntityChildren([entity.id], options);
  const childrenByKind = new Map<string, EntityThumbnail[]>();
  for (const child of batch?.items ?? []) {
    const siblings = childrenByKind.get(child.kind);
    if (siblings) siblings.push(child);
    else childrenByKind.set(child.kind, [child]);
  }
  return {
    ...entity,
    childrenByKind: entity.childrenByKind.map((group) =>
      isPagedChildGroup(group)
        ? { ...group, entities: childrenByKind.get(group.kind) ?? group.entities, totalCount: null }
        : group,
    ),
  };
}

function isPagedChildGroup(group: EntityChildGroup): boolean {
  return group.totalCount != null && Number(group.totalCount) > group.entities.length;
}

export function refreshEntity(
  entityId: string,
  options?: RequestOptions,
): Promise<EntityRefreshResponse> {
  return refreshEntityRequest(entityId, requestInit(options)).then((r) =>
    unwrapGenerated(r, "Failed to refresh entity"),
  );
}
