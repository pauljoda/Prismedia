import {
  addCollectionItems as addCollectionItemsRequest,
  createCollection as createCollectionRequest,
  deleteCollection as deleteCollectionRequest,
  listEntities,
  listCollectionMembershipOptions,
  listCollectionItems,
  previewCollectionRules as previewCollectionRulesRequest,
  refreshCollection as refreshCollectionRequest,
  removeCollectionItems as removeCollectionItemsRequest,
  reorderCollectionItems as reorderCollectionItemsRequest,
  updateCollection as updateCollectionRequest,
} from "$lib/api/generated/prismedia";
import type {
  CollectionAddItemsRequest as GeneratedCollectionAddItemsRequest,
  CollectionItemsResponse,
  CollectionMembershipOption,
  CollectionMembershipOptionsResponse,
  CollectionReorderItemsRequest,
  CollectionRulePreviewRequest,
  CollectionRulePreviewResponse as GeneratedCollectionRulePreviewResponse,
  CollectionWriteRequest as GeneratedCollectionWriteRequest,
  EntityCard,
  EntityListResponse,
} from "$lib/api/generated/model";
import { requestInit, unwrapGenerated, type RequestOptions } from "$lib/api/generated-response";
import type { EntityVisibilityRequestOptions } from "$lib/api/entities";
import { ENTITY_KIND } from "$lib/entities/entity-codes";
import type {
  CollectionAddItemsRequest,
  CollectionItem,
  CollectionRulePreviewResponse,
  CollectionWriteRequest,
} from "$lib/collections/models";

interface CollectionItemMutationResponse {
  count: number;
}

interface CollectionRefreshResponse {
  refreshed: boolean;
  itemCount: number;
  /** Whether any item was added or removed. */
  changed: boolean;
}

export async function fetchCollections(
  options?: RequestOptions,
): Promise<EntityListResponse> {
  return unwrapGenerated<EntityListResponse>(
    await listEntities({ kind: ENTITY_KIND.collection }, requestInit(options)),
    "Failed to fetch collections",
  );
}

/** Lists manual or hybrid collections the current user may contribute items to. */
export async function fetchAddableCollections(
  options?: RequestOptions,
): Promise<CollectionMembershipOption[]> {
  const response = await listCollectionMembershipOptions(
    undefined,
    requestInit(options),
  );
  return unwrapGenerated<CollectionMembershipOptionsResponse>(
    response,
    "Failed to fetch editable collections",
  ).items;
}

export async function fetchCollectionItems(
  collectionId: string,
  options?: EntityVisibilityRequestOptions,
): Promise<CollectionItem[]> {
  const response = await listCollectionItems(collectionId, { hideNsfw: options?.hideNsfw }, requestInit(options));
  return unwrapGenerated<CollectionItemsResponse>(
    response,
    "Failed to fetch collection items",
  ).items as CollectionItem[];
}

export function createCollection(
  request: CollectionWriteRequest,
  options?: RequestOptions,
): Promise<EntityCard> {
  return createCollectionRequest(
    request as GeneratedCollectionWriteRequest,
    requestInit(options),
  ).then((response) => unwrapGenerated(response, "Failed to create collection", [201]));
}

export function updateCollection(
  collectionId: string,
  request: CollectionWriteRequest,
  options?: RequestOptions,
): Promise<EntityCard> {
  return updateCollectionRequest(
    collectionId,
    request as GeneratedCollectionWriteRequest,
    requestInit(options),
  ).then((response) => unwrapGenerated(response, "Failed to update collection"));
}

export function deleteCollection(
  collectionId: string,
  options?: RequestOptions,
): Promise<{ id: string }> {
  return deleteCollectionRequest(collectionId, requestInit(options)).then((response) =>
    unwrapGenerated(response, "Failed to delete collection"),
  );
}

export function addCollectionItems(
  collectionId: string,
  request: CollectionAddItemsRequest,
  options?: RequestOptions,
): Promise<CollectionItemMutationResponse> {
  return addCollectionItemsRequest(
    collectionId,
    request as GeneratedCollectionAddItemsRequest,
    requestInit(options),
  ).then((response) => unwrapGenerated(response, "Failed to add collection items"));
}

export function removeCollectionItems(
  collectionId: string,
  itemIds: string[],
  options?: RequestOptions,
): Promise<CollectionItemMutationResponse> {
  return removeCollectionItemsRequest(
    collectionId,
    { itemIds },
    requestInit(options),
  ).then((response) => unwrapGenerated(response, "Failed to remove collection items"));
}

/** Takes entities out of a collection, without knowing which rows hold them. */
export function removeCollectionEntities(
  collectionId: string,
  entityIds: string[],
  options?: RequestOptions,
): Promise<CollectionItemMutationResponse> {
  return removeCollectionItemsRequest(collectionId, { entityIds }, requestInit(options)).then((response) =>
    unwrapGenerated(response, "Failed to remove collection items"),
  );
}

export function reorderCollectionItems(
  collectionId: string,
  itemIds: string[],
  options?: RequestOptions,
): Promise<CollectionItemMutationResponse> {
  return reorderCollectionItemsRequest(
    collectionId,
    { itemIds } as CollectionReorderItemsRequest,
    requestInit(options),
  ).then((response) => unwrapGenerated(response, "Failed to reorder collection items"));
}

export function refreshCollection(
  collectionId: string,
  options?: RequestOptions,
): Promise<CollectionRefreshResponse> {
  return refreshCollectionRequest(collectionId, requestInit(options)).then((response) =>
    unwrapGenerated(response, "Failed to refresh collection") as CollectionRefreshResponse,
  );
}

export function previewCollectionRules(
  ruleTreeJson: string,
  options?: RequestOptions,
): Promise<CollectionRulePreviewResponse> {
  return previewCollectionRulesRequest(
    { ruleTreeJson } as CollectionRulePreviewRequest,
    undefined,
    requestInit(options),
  ).then((response) => {
    const preview = unwrapGenerated<GeneratedCollectionRulePreviewResponse>(
      response,
      "Failed to preview collection rules",
    );
    return {
      ...preview,
      total: Number(preview.total ?? 0),
    } as CollectionRulePreviewResponse;
  });
}
