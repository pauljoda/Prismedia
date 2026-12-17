import { ENTITY_KIND } from "$lib/api/generated/codes";
import type { AcquisitionManualImportFile, AcquisitionManualImportReview, AcquisitionSummary } from "$lib/api/generated/model";

/** Only selectable media can be suggested, retained or submitted. */
export function selectableFile(file: AcquisitionManualImportFile): boolean {
  return file.canMap && !file.isDangerous;
}

/** Suggest a single unambiguous file on first sight. Cleared or vanished choices stay empty. */
export function reconcileAssignments(review: AcquisitionManualImportReview, current: Record<string, string>) {
  const paths = new Set<string>();
  const suggestions = new Map<string, string>();
  for (const file of review.files.filter(selectableFile)) {
    paths.add(file.sourceRelativePath);
    const target = file.suggestedTargetEntityId;
    if (target) suggestions.set(target, suggestions.has(target) ? "" : file.sourceRelativePath);
  }
  return Object.fromEntries(review.targets.map(({ entityId }) => {
    const path = current[entityId] ?? suggestions.get(entityId);
    return [entityId, path && paths.has(path) ? path : ""];
  }));
}

/** A double episode may share a video. Track mappings require a separate file per track. */
export function importPlan(review: AcquisitionManualImportReview | null, assignments: Record<string, string>, kind: AcquisitionSummary["kind"]) {
  const paths = new Set(review?.files.filter(selectableFile).map(file => file.sourceRelativePath));
  const used = new Set<string>();
  const conflicts = new Set<string>();
  const audio = kind === ENTITY_KIND.audio || kind === ENTITY_KIND.audioTrack || kind === ENTITY_KIND.audioLibrary;
  const selections = (review?.targets ?? []).flatMap(({ entityId }) => {
    const sourceRelativePath = assignments[entityId];
    if (!sourceRelativePath || !paths.has(sourceRelativePath)) return [];
    if (audio && used.has(sourceRelativePath)) conflicts.add(sourceRelativePath);
    used.add(sourceRelativePath);
    return [{ targetEntityId: entityId, sourceRelativePath }];
  });
  return { selections, used, conflicts, ready: Boolean(review?.available && selections.length && !conflicts.size) };
}
