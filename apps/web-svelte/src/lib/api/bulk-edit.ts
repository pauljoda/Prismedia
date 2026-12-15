import { applyBulkEdit, previewBulkEdit, undoBulkEdit } from "$lib/api/generated/prismedia";
import type {
  ApplyBulkEditRequest, BulkEditPreview, BulkEditResult, PreviewBulkEditRequest, UndoBulkEditRequest,
} from "$lib/api/generated/model";
import { unwrapGenerated } from "$lib/api/generated-response";

/** Timeouts leave the operation ID intact so a lost response can safely be retried. */
export async function checkBulkEdit(body: PreviewBulkEditRequest, hideNsfw: boolean) {
  return unwrapGenerated<BulkEditPreview>(
    await previewBulkEdit(body, { hideNsfw }, { signal: AbortSignal.timeout(30_000) }),
    "Couldn’t preview these changes.",
  );
}

export async function applyItem(body: ApplyBulkEditRequest, hideNsfw: boolean) {
  return unwrapGenerated<BulkEditResult>(
    await applyBulkEdit(body, { hideNsfw }, { signal: AbortSignal.timeout(30_000) }),
    "Couldn’t confirm this edit.",
  );
}

export async function undoItem(body: UndoBulkEditRequest, hideNsfw: boolean) {
  return unwrapGenerated<BulkEditResult>(
    await undoBulkEdit(body, { hideNsfw }, { signal: AbortSignal.timeout(30_000) }),
    "Couldn’t confirm this undo.",
  );
}
