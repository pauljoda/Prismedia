import { getAttentionStorage, getAttentionWork, retryAttentionStorage } from "$lib/api/generated/prismedia";
import type { AttentionStorageIssue, AttentionWork, FileOperationResponse } from "$lib/api/generated/model";
import { ENTITY_LIST_SORT } from "$lib/api/generated/codes";
import { unwrapGenerated } from "$lib/api/generated-response";
import { fetchEntities, fetchEntityThumbnails } from "$lib/api/entities";
import { entityCardToThumbnailCard } from "$lib/entities/entity-grid";
import { ALL_SEARCH_KINDS } from "$lib/search/models";
import { searchHref } from "$lib/search/search-url";

const unorganized = { query: "", filters: { organized: false, hasFile: true } } as const;
export const unorganizedHref = searchHref(unorganized);

/** The count and its Search destination must use the same kind and source filters. */
export async function fetchUnorganizedCount(hideNsfw: boolean, signal: AbortSignal) {
  const result = await fetchEntities({
    ...unorganized.filters, kind: ALL_SEARCH_KINDS.join(","), limit: 1, sort: ENTITY_LIST_SORT.relevance, hideNsfw,
  }, { signal });
  return Number(result.totalCount);
}

/** Each affected root has one warning. The server counts distinct paths across scan types. */
export async function fetchStorageIssues(hideNsfw: boolean, signal: AbortSignal) {
  return unwrapGenerated<AttentionStorageIssue[]>(
    await getAttentionStorage({ hideNsfw }, { signal }), "Couldn’t check library folders.",
  );
}

/** Queue ordinary scans for this root only. Zero means no additional scan was queued. */
export async function retryStorageScan(rootId: string, hideNsfw: boolean): Promise<number> {
  const result = unwrapGenerated<FileOperationResponse>(
    await retryAttentionStorage(rootId, { hideNsfw }), "Couldn’t queue the scan.",
  );
  return Number(result.scansQueued);
}

/** Reads local review state only. This does not call the interactive queue or download clients. */
export async function fetchAttentionWork(hideNsfw: boolean, signal: AbortSignal) {
  return unwrapGenerated<AttentionWork>(
    await getAttentionWork({ hideNsfw }, { signal }), "Couldn’t check pending work.",
  );
}

/** Preserve review order even if the thumbnail batch is returned in a different order. */
export async function fetchMatchPreviews(ids: string[], hideNsfw: boolean, signal: AbortSignal) {
  const items = await fetchEntityThumbnails(ids, { hideNsfw, signal });
  const byId = new Map(items.map(item => [item.id, item]));
  return ids.flatMap(id => {
    const item = byId.get(id);
    return item ? [entityCardToThumbnailCard(item, `/identify/${id}`)] : [];
  });
}
